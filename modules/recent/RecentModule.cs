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

  // 「最近」栏：读取 Windows 的最近打开记录（History.cs），按时间分组显示
  public class RecentModule : ModuleBase, ITabModule, IRowActionModule {
    Timer snap;
    public override string Id { get { return "recent"; } }
    public override string Name { get { return "最近使用"; } }
    public override string Description { get { return "读取 Windows 最近打开过的文件和文件夹，按 3 小时 / 今天 / 昨天 / 一周 / 一个月分组"; } }
    public override int Order { get { return 100; } }

    public override void Start(App app) {
      base.Start(app);
      snap = new Timer(); snap.Interval = 2000;   // 启动 2 秒后先记一次，之后每 10 分钟（后台线程）
      snap.Tick += (s, e) => { snap.Interval = 10 * 60 * 1000; System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { App.Hist.Snapshot(); } catch { } }); };
      snap.Start();
    }
    public override void Stop() { if (snap != null) { snap.Stop(); snap.Dispose(); snap = null; } }

    public string TabId { get { return "recent"; } }
    public string TabTitle { get { return "最近"; } }
    public string[][] Filters { get { return new[] { new[] { "all", "全部" }, new[] { "dir", "文件夹" }, new[] { "file", "文件" } }; } }
    public string DefaultFilter { get { return "all"; } }
    public string Footer { get { return "双击打开 · 右键可固定或从列表隐藏"; } }
    public string EmptyText(string filter, bool searching) { return "还没有最近使用的记录"; }
    public int Badge { get { return 0; } }
    public void OnShow() { App.Hist.Snapshot(); }
    public void OnEmptyClick() { }

    static bool Noise(string p) {
      if (p.Length <= 3) return true;   // 盘符根目录
      string[] skip = {
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        System.IO.Path.GetTempPath().TrimEnd('\\'),
      };
      foreach (var k in skip) if (!string.IsNullOrEmpty(k) && p.StartsWith(k, StringComparison.OrdinalIgnoreCase)) return true;
      return false;
    }

    public void BuildRows(TabBuilder b) {
      var list = App.Hist.Copy();
      list.Sort((x, y) => y.T.CompareTo(x.T));
      int n = 0;
      foreach (var h in list) {
        if (h.Hidden || Noise(h.Path)) continue;
        bool isDir = Util.IsDir(h.Path);
        if (!isDir && !Util.IsFile(h.Path)) continue;
        if (b.Filter == "dir" && !isDir) continue;
        if (b.Filter == "file" && isDir) continue;
        var c = Cases.Of(h.Path);
        if (!b.Match(h.Path, c == null ? null : c.Label)) continue;
        DateTime t = new DateTime(h.T, DateTimeKind.Utc).ToLocalTime();
        b.Group(t);
        b.Add(b.Item(h.Path, Util.Rel(t)));
        if (++n >= 300) break;
      }
    }

    public void AddActions(Row row, string tab, List<RowAction> actions) {
      if (tab != "recent" || row.Path == null) return;
      string path = row.Path;
      actions.Add(new RowAction { Id = "recent-hide", Button = false, MenuText = "从最近列表隐藏", Run = () => { App.Hist.Hide(path); App.Panel.Rebuild(); } });
    }
  }

}
