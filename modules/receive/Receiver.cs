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

  public class RecvItem {
    public string Path, Source, Name; public DateTime Time, MTime; public bool Hit;
    public List<string> Reasons = new List<string>();   // 命中的理由（关键词、文献号…）：有一条就算关注
    public List<string> Tags = new List<string>();      // 只做说明、不单独算关注（如「都满足」模式下的类型 PDF）
    public bool Veto;                                   // 被规则排除（如「都满足」模式下类型不对）：有理由也不算关注
    public CaseInfo Case; public string CaseWhy; public bool IsZip;
    public string Person;                               // 「按人关注」认出来的人（如「张三」），没认出是 null
  }

  public class Receiver {
    App app;
    public List<RecvItem> Items = new List<RecvItem>();
    List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
    Dictionary<string, KeyValuePair<DateTime, long>> pending = new Dictionary<string, KeyValuePair<DateTime, long>>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, SourceDef> pendingSrc = new Dictionary<string, SourceDef>(StringComparer.OrdinalIgnoreCase);
    readonly object sync = new object();
    Timer tick = new Timer();
    int generation;
    static readonly string[] TempExt = { ".download", ".tmp", ".part", ".crdownload", ".partial", ".td", ".!ut", ".temp" };
    List<IRuleModule> rules = new List<IRuleModule>(); bool peekZip;   // Start 时取一次，后台线程也用这份

    public Receiver(App a) { app = a; tick.Interval = 1500; tick.Tick += (s, e) => Flush(); }

    public void Stop() {
      foreach (var w in watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
      watchers.Clear();
      tick.Stop(); ++generation;
      lock (sync) { pending.Clear(); pendingSrc.Clear(); }
      Items = new List<RecvItem>();
    }

    public void Start(List<SourceDef> sources) {
      Stop();
      rules = app.Modules.Active<IRuleModule>(); peekZip = app.Modules.IsOn("zip");
      int gen = generation;
      foreach (var src in sources) {
        try {
          var w = new FileSystemWatcher(src.Path);
          w.IncludeSubdirectories = src.Recursive; w.NotifyFilter = NotifyFilters.FileName; w.InternalBufferSize = 64 * 1024;
          var s = src;
          w.Created += (o, e) => Queue(e.FullPath, s);
          w.Renamed += (o, e) => Queue(e.FullPath, s);
          w.EnableRaisingEvents = true;
          watchers.Add(w);
        } catch { }
      }
      tick.Start();
      // 启动时补扫最近 30 天收到的文件（后台线程，不卡界面）
      var srcCopy = new List<SourceDef>(sources);
      System.Threading.ThreadPool.QueueUserWorkItem(_ => {
        var found = new List<RecvItem>();
        DateTime cutoff = DateTime.Now.AddDays(-30);
        foreach (var src in srcCopy) {
          IEnumerable<string> files;
          try { files = Directory.EnumerateFiles(src.Path, "*", src.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly); } catch { continue; }
          int n = 0;
          try {
            foreach (var f in files) {
              if (++n > 20000) break;
              DateTime ct; try { ct = File.GetCreationTime(f); } catch { continue; }
              if (ct < cutoff || Skip(f) || app.Excluded(f)) continue;
              var it = Classify(f, src, ct); if (it != null) found.Add(it);
            }
          } catch { }
        }
        app.Ui(() => { if (gen != generation) return; Merge(found, false); });
      });
    }

    void Queue(string path, SourceDef src) {
      if (Skip(path) || app.Excluded(path)) return;
      lock (sync) { pending[path] = new KeyValuePair<DateTime, long>(DateTime.Now, -1); pendingSrc[path] = src; }
    }
    static bool Skip(string path) {
      string name = System.IO.Path.GetFileName(path);
      if (name.StartsWith("~$") || name.StartsWith(".")) return true;
      string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
      return Array.IndexOf(TempExt, ext) >= 0 || ext.Length == 0 && !Util.IsFile(path);
    }

    // 文件写完（大小两次不变）才算收到
    void Flush() {
      var ready = new List<KeyValuePair<string, SourceDef>>();
      lock (sync) {
        var keys = new List<string>(pending.Keys);
        foreach (var p in keys) {
          var st = pending[p];
          if ((DateTime.Now - st.Key).TotalSeconds < 1.5) continue;
          if (!Util.IsFile(p)) { if (!Util.IsDir(p)) { pending.Remove(p); pendingSrc.Remove(p); } else { pending.Remove(p); pendingSrc.Remove(p); } continue; }
          long size; try { size = new FileInfo(p).Length; } catch { continue; }
          if (size != st.Value || size == 0) { pending[p] = new KeyValuePair<DateTime, long>(DateTime.Now, size); continue; }
          ready.Add(new KeyValuePair<string, SourceDef>(p, pendingSrc[p]));
          pending.Remove(p); pendingSrc.Remove(p);
        }
      }
      if (ready.Count == 0) return;
      var found = new List<RecvItem>();
      foreach (var r in ready) { var it = Classify(r.Key, r.Value, DateTime.Now); if (it != null) found.Add(it); }
      Merge(found, true);
    }

    void Merge(List<RecvItem> found, bool live) {
      var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (var it in Items) have.Add(it.Path);
      var fresh = new List<RecvItem>();
      foreach (var it in found) if (have.Add(it.Path)) { Items.Add(it); fresh.Add(it); }
      Items.Sort((a, b) => b.Time.CompareTo(a.Time));
      app.OnReceived(fresh, live);
    }

    public void Reclassify() {
      var cfgItems = Items; Items = new List<RecvItem>();
      foreach (var it in cfgItems) { var src = new SourceDef(); src.Name = it.Source; var n = Classify(it.Path, src, it.Time); if (n != null) Items.Add(n); }
    }

    public RecvItem Classify(string path, SourceDef src, DateTime t) {
      var it = new RecvItem(); it.Path = path; it.Source = src.Name; it.Time = t; it.Name = System.IO.Path.GetFileName(path);
      try { it.MTime = File.GetLastWriteTime(path); } catch { it.MTime = t; }
      string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
      it.IsZip = ext == ".zip";
      // 检查文字：文件名 + zip 里的文件名（开了「压缩包」模块才看）
      var text = new StringBuilder(System.IO.Path.GetFileNameWithoutExtension(path));
      if (it.IsZip && peekZip) {
        try {
          if (new FileInfo(path).Length < 500L * 1024 * 1024)
            using (var z = ZipFile.Open(path, ZipArchiveMode.Read, Encoding.Default)) {
              int n = 0; foreach (var e in z.Entries) { text.Append('\n').Append(e.FullName); if (++n > 500) break; }
            }
        } catch { }
      }
      string all = text.ToString();
      foreach (var r in rules) { try { r.Check(it, ext, all); } catch (Exception ex) { Program.Log(ex); } }   // 关注规则模块
      string why; it.Case = Cases.Guess(all, out why); it.CaseWhy = why;
      it.Hit = !it.Veto && it.Reasons.Count > 0;   // 认出属于哪个案件只做显示，不单独算关注
      return it;
    }

    public int Unread() {
      int n = 0; long seen = app.Cfg.LastSeen;
      foreach (var it in Items) if (it.Hit && it.Time.ToUniversalTime().Ticks > seen && !app.Cfg.RecvHidden.Contains(it.Path) && !app.Excluded(it.Path) && Util.IsFile(it.Path)) n++;
      return n;
    }
  }

}
