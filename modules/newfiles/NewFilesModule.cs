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

  // 「新增」栏：项目文件夹里新出现的文件（AI 生成后移进来的、复制进来的、下载完的），按时间分组；还没看过的算进悬浮球的数字。
  //  文件变化来自全局搜索的文件监视（SearchModule.FileEvent），所以挂在全局搜索下面。
  //  只算「新出现」：改了内容、Word 保存（先改名再换回来）、自己改名都不算。
  public class NewFilesModule : ModuleBase, ITabModule, IRowActionModule, ISelfTestModule {
    public override string Id { get { return "newfiles"; } }
    public override string Name { get { return "新增（页签）"; } }
    public override string Description { get { return "面板上多一个「新增」栏：项目文件夹里新出现的文件（AI 生成后移进来的、复制或下载进来的）都列在这里，悬浮球上显示还没看过的个数。只是改了内容的不算。点开这一栏或打开过文件就算看过"; } }
    public override string Parent { get { return "search"; } }
    public override int Order { get { return 465; } }

    public class Item { public string Path; public long T; }   // T：出现的时刻（UTC 刻度）
    internal readonly List<Item> Items = new List<Item>();
    readonly Dictionary<string, DateTime> removed = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);   // 刚被删掉/改走的路径：紧接着又出现的是「保存」不是新文件
    long seen; int badge;
    readonly object qLock = new object(); List<object[]> queue = new List<object[]>();
    Timer pumpTm, countTm;
    const int MaxItems = 300, MaxDays = 30;

    public override void Start(App app) {
      base.Start(app);
      IsExcluded = App.Excluded;
      Load();
      SearchModule.FileEvent += OnEvent;
      pumpTm = new Timer { Interval = 1500 }; pumpTm.Tick += (o, e) => Pump(); pumpTm.Start();
      countTm = new Timer { Interval = 20000 }; countTm.Tick += (o, e) => Recount(); countTm.Start();   // 在资源管理器里打开过的，过一会儿数字也会消
      Recount();
    }
    public override void Stop() {
      SearchModule.FileEvent -= OnEvent;
      if (pumpTm != null) { pumpTm.Dispose(); pumpTm = null; }
      if (countTm != null) { countTm.Dispose(); countTm = null; }
      lock (qLock) queue.Clear();
      badge = 0; if (App != null) App.RecountUnread();
    }

    // 监视线程上调用：先排队，界面线程每 1.5 秒处理一批
    void OnEvent(int kind, string path, string old) { lock (qLock) if (queue.Count < 5000) queue.Add(new object[] { kind, path, old }); }
    void Pump() {
      List<object[]> q;
      lock (qLock) { if (queue.Count == 0) return; q = queue; queue = new List<object[]>(); }
      bool changed = false; var now = DateTime.UtcNow; var roots = App.Cfg.Roots;
      foreach (var e in q) { try { if (Feed((int)e[0], (string)e[1], (string)e[2], now, roots)) changed = true; } catch (Exception ex) { Program.Log(ex); } }
      if (!changed) return;
      Save(); Recount();
      if (App.Panel.Visible) App.Panel.Rebuild();
    }

    // ---- 判断一个变化算不算新文件。kind：0 新建 2 删除 3 改名（old 是原来的路径）；返回列表有没有变
    internal bool Feed(int kind, string path, string old, DateTime now, List<string> roots) {
      if (string.IsNullOrEmpty(path)) return false;
      var stale = new List<string>();
      foreach (var kv in removed) if ((now - kv.Value).TotalSeconds > 30) stale.Add(kv.Key);
      foreach (var k in stale) removed.Remove(k);
      if (kind == 2) {
        removed[path] = now;
        return Items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)) > 0;
      }
      if (kind == 3) {
        if (!string.IsNullOrEmpty(old)) {
          removed[old] = now;
          var mine = Items.Find(i => string.Equals(i.Path, old, StringComparison.OrdinalIgnoreCase));
          if (mine != null) {   // 列表里的文件被改了名：跟着改，时间不变
            if (Under(path, roots) && !Tempish(path)) { mine.Path = path; return true; }
            Items.Remove(mine); return true;
          }
          // 自己改名（扩展名不变）不算；临时名改成正式名（下载完、程序写完）算
          if (!Tempish(old) && string.Equals(Path.GetExtension(old), Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)) return false;
        }
      } else if (kind != 0) return false;
      if (!Under(path, roots) || Tempish(path)) return false;
      DateTime rt; if (removed.TryGetValue(path, out rt) && (now - rt).TotalSeconds <= 30) return false;   // 删掉又出现 = 保存
      if (Directory.Exists(path)) {   // 整个文件夹移进来：里面的文件都算（最多 50 个）
        bool any = false; int n = 0;
        foreach (var f in Files(path, 50)) { if (Add(f, now)) any = true; if (++n >= 50) break; }
        return any;
      }
      return Add(path, now);
    }
    internal Func<string, bool> IsExcluded;   // 不看的文件夹（App.Excluded）；自检时为空
    bool Add(string path, DateTime now) {
      if (IsExcluded != null && IsExcluded(path)) return false;
      FileAttributes a;
      try { if (!File.Exists(path)) return false; a = File.GetAttributes(path); } catch { return false; }
      if ((a & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary)) != 0) return false;
      if (Items.Exists(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) return false;
      Items.Insert(0, new Item { Path = path, T = now.Ticks });
      if (Items.Count > MaxItems) Items.RemoveRange(MaxItems, Items.Count - MaxItems);
      return true;
    }
    static IEnumerable<string> Files(string dir, int max) {
      var st = new Stack<string>(); st.Push(dir); int n = 0;
      while (st.Count > 0 && n < max) {
        string d = st.Pop(); string[] fs, ds;
        try { fs = Directory.GetFiles(d); ds = Directory.GetDirectories(d); } catch { continue; }
        foreach (var f in fs) { if (Tempish(f)) continue; n++; yield return f; if (n >= max) yield break; }
        foreach (var s in ds) { string nm = Path.GetFileName(s); if (!nm.StartsWith(".") && !FileIndex.SkipDirs.Contains(nm)) st.Push(s); }
      }
    }
    // 在某个项目文件夹下面，且不在 .git、node_modules 这类文件夹里
    static bool Under(string path, List<string> roots) {
      foreach (var r in roots) {
        if (string.IsNullOrEmpty(r)) continue;
        string root = r.TrimEnd('\\') + "\\";
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
        var parts = path.Substring(root.Length).Split('\\');
        for (int i = 0; i < parts.Length - 1; i++) if (parts[i].StartsWith(".") || FileIndex.SkipDirs.Contains(parts[i])) return false;
        return true;
      }
      return false;
    }
    static readonly HashSet<string> TempExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      ".tmp", ".temp", ".part", ".partial", ".crdownload", ".download", ".downloading", ".!ut", ".swp", ".lock", ".lck", ".td", ".xltd", ".bdtmp"
    };
    internal static bool Tempish(string path) {
      string n = Path.GetFileName(path ?? "");
      if (n.Length == 0 || n.StartsWith("~") || n.StartsWith(".")) return true;
      if (string.Equals(n, "Thumbs.db", StringComparison.OrdinalIgnoreCase) || string.Equals(n, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return true;
      return TempExt.Contains(Path.GetExtension(n)) || n.IndexOf(".tmp", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // ---- 看过没有：点开过这一栏（seen 之前的），或者打开过这个文件
    void Recount() {
      if (App == null) return;
      var opened = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
      foreach (var h in App.Hist.Copy()) opened[h.Path] = h.T;
      string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
      int n = 0;
      foreach (var it in Items) {
        if (it.T <= seen) break;   // 列表按时间从新到旧
        long t; if (opened.TryGetValue(it.Path, out t) && t >= it.T) continue;
        try { var lnk = Path.Combine(recentDir, Path.GetFileName(it.Path) + ".lnk"); if (File.Exists(lnk) && File.GetLastWriteTimeUtc(lnk).Ticks >= it.T) continue; } catch { }
        if (!Util.IsFile(it.Path) || App.Excluded(it.Path)) continue;
        n++;
      }
      if (n != badge) { badge = n; App.RecountUnread(); }
    }

    void Load() {
      Items.Clear();
      seen = Util.L(GetSetting("seen", "0"));
      if (seen == 0) { seen = DateTime.UtcNow.Ticks; SetSetting("seen", seen.ToString()); }
      long cut = DateTime.UtcNow.AddDays(-MaxDays).Ticks;
      foreach (var line in (GetSetting("items", "") ?? "").Split('\n')) {
        int k = line.IndexOf('|'); if (k <= 0) continue;
        long t; if (!long.TryParse(line.Substring(0, k), out t) || t < cut) continue;
        Items.Add(new Item { T = t, Path = line.Substring(k + 1) });
      }
      Items.Sort((x, y) => y.T.CompareTo(x.T));
    }
    void Save() {
      var sb = new StringBuilder(); long cut = DateTime.UtcNow.AddDays(-MaxDays).Ticks;
      foreach (var it in Items) if (it.T >= cut) sb.Append(it.T).Append('|').Append(it.Path).Append('\n');
      SetSetting("items", sb.ToString()); App.Cfg.Save();
    }

    // ---- 栏
    public string TabId { get { return "newfiles"; } }
    public string TabTitle { get { return "新增"; } }
    public string[][] Filters { get { return null; } }
    public string DefaultFilter { get { return "all"; } }
    public string Footer { get { return "项目文件夹里新出现的文件 · 改了内容的不算 · 右键可移除"; } }
    public string EmptyText(string filter, bool searching) {
      if (searching) return "没有匹配的新增文件";
      if (App.Cfg.Roots.Count == 0) return "还没有设项目文件夹（设置 → 项目文件夹）";
      return "最近 " + MaxDays + " 天项目文件夹里没有新文件";
    }
    public int Badge { get { return badge; } }
    public void OnShow() {
      seen = DateTime.UtcNow.Ticks; SetSetting("seen", seen.ToString()); App.Cfg.Save();
      if (badge != 0) { badge = 0; App.RecountUnread(); }
    }
    public void OnEmptyClick() { }

    public void BuildRows(TabBuilder b) {
      int n = 0; long cut = DateTime.UtcNow.AddDays(-MaxDays).Ticks;
      foreach (var it in Items) {
        if (it.T < cut || !Util.IsFile(it.Path) || App.Excluded(it.Path)) continue;
        var c = Cases.Of(it.Path);
        if (!b.Match(it.Path, c == null ? null : c.Label)) continue;
        var t = new DateTime(it.T, DateTimeKind.Utc).ToLocalTime();
        b.Group(t);
        b.Add(b.Item(it.Path, Util.Rel(t)));
        if (++n >= MaxItems) break;
      }
    }

    public void AddActions(Row row, string tab, List<RowAction> actions) {
      if (tab != "newfiles" || row.Path == null) return;
      string path = row.Path;
      actions.Add(new RowAction { Id = "newfiles-hide", Button = false, MenuText = "从新增列表移除", Run = () => {
        Items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)); Save(); Recount(); App.Panel.Rebuild(); } });
      actions.Add(new RowAction { Id = "newfiles-exclude", Button = false, MenuText = "不再提示这个文件夹…", Run = () => App.AskExclude(path, App.Cfg.Roots) });
      actions.Add(new RowAction { Id = "newfiles-clear", Button = false, MenuText = "清空新增列表", Run = () => {
        Items.Clear(); Save(); Recount(); App.Panel.Rebuild(); } });
    }

    // ---- 自检：模拟各种文件变化，看判断对不对
    public void SelfTest(string tempDir, Action<string, Func<string>> check) {
      string root = Path.Combine(tempDir, "nf_proj"), cs = Path.Combine(root, "001 测试案件"), outside = Path.Combine(tempDir, "nf_other");
      Directory.CreateDirectory(cs); Directory.CreateDirectory(outside);
      var roots = new List<string> { root };
      Func<string, string> mk = n => { string p = Path.Combine(cs, n); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, "x"); return p; };
      check("新增：新建、移进来的文件算，改内容不算", () => {
        var m = new NewFilesModule(); var now = DateTime.UtcNow;
        string a = mk("标注.pdf");
        if (!m.Feed(0, a, null, now, roots) || m.Items.Count != 1) throw new Exception("新建的没算");
        if (m.Feed(1, a, null, now, roots)) throw new Exception("改内容算成了新增");
        if (m.Feed(0, mk("x.pdf").Replace(cs, outside), null, now, roots)) throw new Exception("项目文件夹外面的算了");
        return null;
      });
      check("新增：Word 保存、自己改名、临时文件都不算", () => {
        var m = new NewFilesModule(); var now = DateTime.UtcNow;
        string doc = mk("意见书.docx");
        m.Feed(3, Path.Combine(cs, "~WRL0001.tmp"), doc, now, roots);
        if (m.Feed(3, doc, Path.Combine(cs, "~WRD0000.tmp"), now, roots)) throw new Exception("Word 保存算成了新增");
        string b = mk("旧名.docx"), c = mk("新名.docx");
        if (m.Feed(3, c, b, now, roots)) throw new Exception("改名算成了新增");
        if (m.Feed(0, mk("~$意见书.docx"), null, now, roots)) throw new Exception("~$ 临时文件算了");
        if (m.Feed(0, mk("node_modules\\a.js"), null, now, roots)) throw new Exception("node_modules 里的算了");
        string d = mk("删了又建.pdf"); m.Feed(2, d, null, now, roots);
        if (m.Feed(0, d, null, now.AddSeconds(2), roots)) throw new Exception("删掉马上又出现（保存）算了");
        if (m.Items.Count != 0) throw new Exception("列表里多了 " + m.Items.Count + " 个");
        return null;
      });
      check("新增：下载完改名、整个文件夹移进来、改名跟着走、删除", () => {
        var m = new NewFilesModule(); var now = DateTime.UtcNow;
        string x = mk("说明书.pdf");
        if (!m.Feed(3, x, x + ".crdownload", now, roots)) throw new Exception("下载完成没算");
        string y = Path.Combine(cs, "x2.pdf"); File.Move(x, y);
        if (!m.Feed(3, y, x, now, roots) || m.Items[0].Path != y) throw new Exception("改名后没跟着走");
        string dir = Path.Combine(cs, "AI 输出"); Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "1.md"), "x"); File.WriteAllText(Path.Combine(dir, "2.docx"), "x");
        if (!m.Feed(0, dir, null, now, roots) || m.Items.Count != 3) throw new Exception("文件夹移进来后应有 3 个，实际 " + m.Items.Count);
        m.Feed(2, y, null, now, roots);
        if (m.Items.Count != 2) throw new Exception("删除后没去掉");
        return m.Items.Count + " 个";
      });
    }
  }

}
