using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Reflection;
using System.IO.Compression;

namespace QuickAccess {

  // 全局搜索：搜索框里打字时，在当前栏结果的下面列出电脑里（索引范围内）名字匹配的文件和文件夹
  //  支持多个词（空格分开）、拼音首字母、按上级文件夹缩小范围；最近打开过的、最近改过的排前面。
  public partial class SearchModule : ModuleBase, ISearchModule, ISettingsModule {
    public override string Id { get { return "search"; } }
    public override string Name { get { return "全局搜索"; } }
    public override string Description { get { return "搜索框里打字时，下面同时列出电脑里名字匹配的文件和文件夹（范围在设置里选）。支持拼音首字母，比如 wxxg 能搜到「无效宣告」。第一次要花一两分钟在后台建索引"; } }
    public override int Order { get { return 460; } }
    public override bool DefaultOn { get { return false; } }

    FileIndex index; volatile bool stopping; string status = "";
    List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
    System.Windows.Forms.Timer saveTm, rebuildTm, applyTm, startTm;
    // 文件变化先攒起来，每 1.5 秒一批写进索引；后台重建期间的变化另记一份，新索引换上后再补一遍
    readonly object evLock = new object();
    HashSet<string> evAdd = NewSet(), evChg = NewSet(), evDel = NewSet();
    HashSet<string> rpAdd = NewSet(), rpChg = NewSet(), rpDel = NewSet();
    bool applying;
    static HashSet<string> NewSet() { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
    // 搜索：后台做，结果回来再刷新面板
    string doneQuery, runningQuery; List<FileIndex.Hit> doneHits; int searchGen;

    public static string CacheFile {
      get {
        string dir = Plugins.CacheOverride != null ? Path.GetDirectoryName(Plugins.CacheOverride)
                   : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickAccess");
        Directory.CreateDirectory(dir); return Path.Combine(dir, "search-index.bin");
      }
    }

    // ---- 索引范围：设置里没改过就用默认（项目文件夹、桌面、文档、下载，以及 D:\Work 这类工作目录）
    public List<string> Roots() {
      string saved = GetSetting("roots", null);
      if (saved == null) return DefaultRoots();
      var list = new List<string>();
      foreach (var s in saved.Split('|')) if (s.Trim().Length > 0) list.Add(s.Trim());
      return Normalize(list);
    }
    public List<string> DefaultRoots() {
      var list = new List<string>();
      {
        list.AddRange(App.Cfg.Roots);
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        list.Add(Util.Downloads());
        foreach (var r in App.Cfg.Roots) { string up = Path.GetDirectoryName(r.TrimEnd('\\')); if (up != null && Path.GetPathRoot(up) != up.TrimEnd('\\') + "\\") list.Add(up); }   // 项目文件夹的上一级（如 D:\Work）
      }
      return Normalize(list);
    }
    // 去重、去掉不存在的、去掉包含在别的范围里的
    public static List<string> Normalize(List<string> list) {
      var r = new List<string>();
      foreach (var x in list) {
        if (string.IsNullOrEmpty(x)) continue;
        string p; try { p = Path.GetFullPath(x).TrimEnd('\\'); } catch { continue; }
        if (p.Length == 2 && p[1] == ':') p += "\\";
        if (!Directory.Exists(p) || r.Exists(y => string.Equals(y, p, StringComparison.OrdinalIgnoreCase))) continue;
        r.Add(p);
      }
      r.RemoveAll(a => r.Exists(b => !ReferenceEquals(a, b) && a.StartsWith(b.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));
      r.Sort(StringComparer.OrdinalIgnoreCase);
      return r;
    }

    public override void Start(App app) {
      base.Start(app); stopping = false;
      saveTm = new System.Windows.Forms.Timer { Interval = 60000 }; saveTm.Tick += (o, e) => { saveTm.Stop(); SaveAsync(); };
      rebuildTm = new System.Windows.Forms.Timer { Interval = 12 * 3600 * 1000 }; rebuildTm.Tick += (o, e) => Rebuild();
      rebuildTm.Start();
      applyTm = new System.Windows.Forms.Timer { Interval = 1500 }; applyTm.Tick += (o, e) => ApplyPending(); applyTm.Start();
      if (Program.SelfTesting) return;   // 自检不碰真实目录，自己的检查里另建索引
      var roots = Roots();
      System.Threading.ThreadPool.QueueUserWorkItem(_ => {
        FileIndex loaded = null;
        try { if (File.Exists(CacheFile)) loaded = FileIndex.Load(CacheFile, roots); } catch (Exception ex) { Program.Log(ex); }
        App.Ui(() => {
          if (stopping) return;
          if (loaded != null) { index = loaded; status = "已索引 " + loaded.Count.ToString("N0") + " 项（" + Util.Rel(loaded.Built) + "建的）"; Watch(roots); }
          if (loaded == null || (DateTime.Now - loaded.Built).TotalHours > 12) Rebuild();
          else {   // 缓存能先用着；程序没开的那段时间的变化，30 秒后在后台重扫一遍补上（不跟开机抢磁盘）
            startTm = new System.Windows.Forms.Timer { Interval = 30000 };
            startTm.Tick += (o, e) => { startTm.Stop(); startTm.Dispose(); startTm = null; if (!stopping) Rebuild(); };
            startTm.Start();
          }
        });
      });
    }
    public override void Stop() {
      stopping = true; searchGen++;
      foreach (var w in watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
      watchers.Clear();
      if (saveTm != null) { if (saveTm.Enabled) SaveAsync(); saveTm.Dispose(); saveTm = null; }
      if (rebuildTm != null) { rebuildTm.Dispose(); rebuildTm = null; }
      if (applyTm != null) { applyTm.Dispose(); applyTm = null; }
      if (startTm != null) { startTm.Dispose(); startTm = null; }
      lock (evLock) { evAdd.Clear(); evChg.Clear(); evDel.Clear(); rpAdd.Clear(); rpChg.Clear(); rpDel.Clear(); }
      index = null; doneHits = null; doneQuery = null;
    }

    // ---- 后台重建索引（低优先级）；第一次建时边建边能搜
    bool building;
    public void Rebuild() {
      if (building || stopping) return;
      building = true;
      var roots = Roots(); var fresh = new FileIndex(roots);
      bool first = index == null;
      if (first) index = fresh;   // 第一次：边建边搜
      status = first ? "正在建索引…" : "已索引 " + index.Count.ToString("N0") + " 项，正在后台更新…";
      lock (evLock) { rpAdd.Clear(); rpChg.Clear(); rpDel.Clear(); }
      var t = new System.Threading.Thread(() => {
        var sw = Stopwatch.StartNew();
        try { fresh.Scan(() => stopping); } catch (Exception ex) { Program.Log(ex); }
        if (stopping) { building = false; return; }
        try { fresh.Save(CacheFile); } catch (Exception ex) { Program.Log(ex); }
        App.Ui(() => {
          building = false; if (stopping) return;
          index = fresh; doneQuery = null;
          HashSet<string> a, c, d;
          lock (evLock) { a = rpAdd; c = rpChg; d = rpDel; rpAdd = NewSet(); rpChg = NewSet(); rpDel = NewSet(); }
          if (a.Count + c.Count + d.Count > 0) System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { fresh.Apply(a, c, d); } catch (Exception ex) { Program.Log(ex); } });   // 重扫期间的变化补到新索引上
          status = "已索引 " + fresh.Count.ToString("N0") + " 项（刚刚建的，用了 " + (sw.ElapsedMilliseconds / 1000) + " 秒）";
          Watch(roots);
        });
      });
      t.IsBackground = true; t.Priority = System.Threading.ThreadPriority.BelowNormal; t.Start();
    }

    // ---- 运行中监视新文件
    void Watch(List<string> roots) {
      foreach (var w in watchers) { try { w.Dispose(); } catch { } }
      watchers.Clear();
      foreach (var r in roots) {
        try {
          var w = new FileSystemWatcher(r) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite, InternalBufferSize = 64 * 1024 };
          w.Created += (o, e) => { Ev(0, e.FullPath); Raise(0, e.FullPath, null); };
          w.Changed += (o, e) => Ev(1, e.FullPath);
          w.Deleted += (o, e) => { Ev(2, e.FullPath); Raise(2, e.FullPath, null); };
          w.Renamed += (o, e) => { Ev(2, e.OldFullPath); Ev(0, e.FullPath); Raise(3, e.FullPath, e.OldFullPath); };
          w.Error += (o, e) => App.Ui(() => { if (!stopping) Rebuild(); });   // 变化太多缓冲区满了：重扫一遍
          w.EnableRaisingEvents = true; watchers.Add(w);
        } catch (Exception ex) { Program.Log(ex); }
      }
    }
    // 给别的模块用的文件变化通知（如「新增」栏）：kind 0 新建 2 删除 3 改名（old 是原路径）。在监视线程上调用，处理要快
    public static event Action<int, string, string> FileEvent;
    void Raise(int kind, string path, string old) {
      var h = FileEvent; if (h == null || stopping) return;
      try { h(kind, path, old); } catch (Exception ex) { Program.Log(ex); }
    }
    void Ev(int kind, string full) {   // 监视线程上调用；kind 0 新建 1 修改 2 删除
      if (stopping || string.IsNullOrEmpty(full)) return;
      lock (evLock) {
        (kind == 0 ? evAdd : kind == 1 ? evChg : evDel).Add(full);
        if (building) (kind == 0 ? rpAdd : kind == 1 ? rpChg : rpDel).Add(full);
      }
    }
    // 界面线程每 1.5 秒：把攒下的变化交给后台写进索引
    void ApplyPending() {
      var ix = index; if (ix == null || applying || stopping) return;
      HashSet<string> a, c, d;
      lock (evLock) {
        if (evAdd.Count + evChg.Count + evDel.Count == 0) return;
        a = evAdd; c = evChg; d = evDel; evAdd = NewSet(); evChg = NewSet(); evDel = NewSet();
      }
      applying = true;
      System.Threading.ThreadPool.QueueUserWorkItem(_ => {
        try { ix.Apply(a, c, d); } catch (Exception ex) { Program.Log(ex); }
        App.Ui(() => {
          applying = false; if (stopping) return;
          doneQuery = null;   // 下次面板刷新时重新搜
          if (saveTm != null && !saveTm.Enabled) saveTm.Start();   // 一分钟后存一次缓存
        });
      });
    }
    void SaveAsync() { var ix = index; if (ix == null || building) return; System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { ix.Save(CacheFile); } catch (Exception ex) { Program.Log(ex); } }); }

    // ---- ISearchModule：面板重建时调用（界面线程，要快）
    const int MaxShow = 60;
    public void AppendResults(TabBuilder b, HashSet<string> shown) {
      string q = (b.Query ?? "").Trim();
      if (q.Length == 0 || index == null) return;
      if (q != doneQuery && q != runningQuery) Kick(q);
      bool fresh = q == doneQuery;
      var hits = doneHits;
      var rows = new List<Row>();
      if (hits != null) foreach (var h in hits) {
        if (shown.Contains(h.Path)) continue;
        var r = b.Item(h.Path, Util.Rel(new DateTime(h.MTime, DateTimeKind.Utc).ToLocalTime()));
        r.Source = "search"; r.Reason = r.Line2; rows.Add(r);   // 第二行显示所在位置
      }
      string head = !fresh ? "在电脑里搜索中…" : rows.Count == 0 ? "电脑里没有找到名字匹配的" : "在电脑里找到" + (hits.Count >= MaxShow ? "（前 " + MaxShow + " 个）" : " " + rows.Count + " 个");
      if (building && index.Count < 1000) head += " · 正在建索引";
      b.Header(head);
      foreach (var r in rows) { b.Add(r); r.Tab = "search"; }   // 别的栏的行操作（如「从最近列表隐藏」）不出现在搜索结果上
    }
    // 后台搜；打字时只搜最后一次输入（前面的作废）
    void Kick(string q) {
      runningQuery = q; int g = ++searchGen; var ix = index;
      var recent = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
      foreach (var h in App.Hist.Copy()) if (!h.Hidden) recent[h.Path] = h.T;   // 已经是 UTC 刻度
      System.Threading.ThreadPool.QueueUserWorkItem(_ => {
        System.Threading.Thread.Sleep(120);   // 等打字停一下
        if (g != searchGen) return;
        List<FileIndex.Hit> hits = null;
        try { hits = ix.Search(q, MaxShow, recent, () => g != searchGen); } catch (Exception ex) { Program.Log(ex); }
        if (hits == null) { App.Ui(() => { if (g == searchGen) runningQuery = null; }); return; }
        App.Ui(() => {
          if (g != searchGen || stopping) return;
          doneQuery = q; doneHits = hits; runningQuery = null;
          if (App.Panel.Visible) App.Panel.Rebuild();
        });
      });
    }
    public string Status { get { return status; } }
  }

}
