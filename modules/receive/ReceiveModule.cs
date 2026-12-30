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

  // 「收到」栏：监视各来源文件夹（来源由 ISourceModule 提供，如 WeChatSource.cs），按关注规则（IRuleModule）标出命中的文件
  public class ReceiveModule : ModuleBase, ISortTabModule, ISettingsModule, IRowActionModule, IAfterStart, ISelfTestModule {
    CheckedListBox clSources; List<SourceDef> sources; ListBox lbEx; ComboBox cbSort;
    string sourceNames; DateTime sourceNamesAt;
    public override string Id { get { return "receive"; } }
    public override string Name { get { return "收到的文件"; } }
    public override string Description { get { return "监视下面勾选的来源文件夹里新收到的文件，按关注规则标出来，悬浮球上显示未读数"; } }
    public override int Order { get { return 300; } }

    // 来源（WeChatSource 等）和规则模块排在后面，要等它们都起来再开始监视；保存设置后也会走这里重新扫
    public void AllStarted() { App.Recv.Start(App.Sources(true)); }
    public override void Stop() { App.Recv.Stop(); App.RecountUnread(); }

    public string TabId { get { return "recv"; } }
    public string TabTitle { get { return "收到"; } }
    public string[][] Filters { get { return new[] { new[] { "hit", "关注" }, new[] { "all", "全部" } }; } }
    public string DefaultFilter { get { return "hit"; } }
    public string[][] Sorts { get { return new[] { new[] { "recv", "按收到时间" }, new[] { "mtime", "按修改时间" } }; } }
    public string CurSort { get { return GetSetting("sort", "recv") == "mtime" ? "mtime" : "recv"; } }
    public void SetSort(string id) {
      string v = id == "mtime" ? "mtime" : "recv";
      if (v == CurSort) return;
      SetSetting("sort", v);
      App.Cfg.Save();
    }
    public string Footer { get { return "来自 " + SourceNames() + " · 右键可隐藏"; } }
    public string EmptyText(string filter, bool searching) { return filter == "hit" ? "最近 30 天没有收到关注的文件" : "最近 30 天没有收到文件"; }
    public int Badge { get { return App.RecvUnread; } }
    public void OnShow() { App.MarkSeen(); }
    public void OnEmptyClick() { }

    string SourceNames() {
      if (sourceNames != null && (DateTime.Now - sourceNamesAt).TotalSeconds < 30) return sourceNames;
      var names = new List<string>();
      foreach (var sd in App.Sources(true)) if (!names.Contains(sd.Name)) names.Add(sd.Name);
      sourceNamesAt = DateTime.Now;
      return sourceNames = names.Count == 0 ? "（未设置）" : string.Join("、", names.ToArray());
    }

    public static List<string> Why(RecvItem it) {   // 人在最前，然后类型，最后理由
      var l = new List<string>(); if (it.Person != null) l.Add(it.Person);
      l.AddRange(it.Tags); foreach (var r in it.Reasons) if (r != it.Person) l.Add(r);
      return l;
    }

    public void BuildRows(TabBuilder b) {
      var list = new List<RecvItem>();
      bool byMod = CurSort == "mtime";
      foreach (var it in App.Recv.Items) {
        if (App.Cfg.RecvHidden.Contains(it.Path) || App.Excluded(it.Path) || !Util.IsFile(it.Path)) continue;
        if (b.Filter == "hit" && !it.Hit) continue;
        if (!b.Match(it.Path, it.Source, it.Person, it.Case == null ? null : it.Case.Label)) continue;
        if (byMod) { try { it.MTime = File.GetLastWriteTime(it.Path); } catch { } }
        list.Add(it);
      }
      if (byMod) list.Sort((a, c) => { int cmp = c.MTime.CompareTo(a.MTime); return cmp != 0 ? cmp : c.Time.CompareTo(a.Time); });
      else list.Sort((a, c) => c.Time.CompareTo(a.Time));
      int n = 0;
      foreach (var it in list) {
        DateTime t = byMod ? it.MTime : it.Time;
        b.Group(t);
        var r = b.Item(it.Path, it.Source + " · " + Util.Rel(t));
        r.Recv = it; r.Source = it.Source; r.Case = it.Case;
        r.Reason = string.Join(" · ", Why(it).ToArray());
        if (r.Reason.Length == 0) r.Reason = r.Line2;
        b.Add(r);
        if (++n >= 300) break;
      }
    }

    public void AddActions(Row row, string tab, List<RowAction> actions) {
      if (row.Recv == null) return;
      string path = row.Path;
      actions.Add(new RowAction { Id = "recv-hide", Button = false, MenuText = "从列表隐藏", Run = () => { App.Cfg.RecvHidden.Add(path); App.Cfg.Save(); App.RecountUnread(); App.Panel.Rebuild(); } });
      actions.Add(new RowAction { Id = "recv-exclude", Button = false, MenuText = "不再提示这个文件夹…", Run = () => {
        var roots = new List<string>(); foreach (var sd in App.Sources(false)) roots.Add(sd.Path);
        App.AskExclude(path, roots); } });
    }

    // ---- 设置页：来源文件夹
    static string Line(SourceDef sd) { return sd.Name + "　" + sd.Path + (sd.Recursive ? "" : "（不含子文件夹）"); }
    public TabPage BuildPage(SettingsForm form) {
      var cfg = App.Cfg;
      var p = new TabPage("收到的文件");
      p.Controls.Add(SettingsForm.Lbl("监视这些文件夹里新收到的文件（自动找到的来源由「模块」页里的微信、企业微信、下载等决定，也可以自己加）：", 16, 12, 510, 36));
      clSources = new CheckedListBox { Location = new Point(16, 52), Size = new Size(400, 124), HorizontalScrollbar = true, CheckOnClick = true };
      sources = App.Sources(false);
      foreach (var sd in sources) clSources.Items.Add(Line(sd), !cfg.DisabledSources.Contains(sd.Id));
      p.Controls.Add(clSources);
      var add = new Button { Text = "添加…", Location = new Point(426, 52), Size = new Size(88, 28) };
      var del = new Button { Text = "移除", Location = new Point(426, 86), Size = new Size(88, 28) };
      add.Click += (o, e) => {
        using (var d = new FolderBrowserDialog()) {
          d.Description = "选择要监视的文件夹";
          if (d.ShowDialog(form) != DialogResult.OK) return;
          bool root = d.SelectedPath.TrimEnd('\\').Length <= 2;
          bool rec = !root && MessageBox.Show(form, "子文件夹里的新文件也要监视吗？", "快速访问", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
          var sd = new SourceDef { Path = d.SelectedPath, Recursive = rec, Custom = true, Id = "custom:" + d.SelectedPath.ToLowerInvariant() };
          sd.Name = System.IO.Path.GetFileName(d.SelectedPath.TrimEnd('\\')); if (string.IsNullOrEmpty(sd.Name)) sd.Name = d.SelectedPath.TrimEnd('\\');
          sources.Add(sd); clSources.Items.Add(Line(sd), true);
        }
      };
      del.Click += (o, e) => {
        int i = clSources.SelectedIndex; if (i < 0) return;
        if (!sources[i].Custom) { MessageBox.Show(form, "自动找到的文件夹不能移除，取消勾选即可不再监视；也可以在「模块」页关掉整个来源。", "快速访问"); return; }
        sources.RemoveAt(i); clSources.Items.RemoveAt(i);
      };
      p.Controls.Add(add); p.Controls.Add(del);
      // 不看的文件夹（「收到」和「新增」共用）
      p.Controls.Add(SettingsForm.Lbl("不看的文件夹（含子文件夹；「收到」和「新增」都不提示里面的文件。也可以在面板上右键文件添加）：", 16, 186, 500, 20));
      lbEx = new ListBox { Location = new Point(16, 210), Size = new Size(400, 84), HorizontalScrollbar = true };
      foreach (var d in App.ExcludeDirs()) lbEx.Items.Add(d);
      p.Controls.Add(lbEx);
      var exAdd = new Button { Text = "添加…", Location = new Point(426, 210), Size = new Size(88, 28) };
      var exDel = new Button { Text = "移除", Location = new Point(426, 244), Size = new Size(88, 28) };
      exAdd.Click += (o, e) => {
        using (var d = new FolderBrowserDialog()) {
          d.Description = "选择不想看的文件夹";
          if (d.ShowDialog(form) == DialogResult.OK && !lbEx.Items.Contains(d.SelectedPath)) lbEx.Items.Add(d.SelectedPath);
        }
      };
      exDel.Click += (o, e) => { if (lbEx.SelectedIndex >= 0) lbEx.Items.RemoveAt(lbEx.SelectedIndex); };
      p.Controls.Add(exAdd); p.Controls.Add(exDel);
      p.Controls.Add(SettingsForm.Lbl("列表排序：", 16, 304, 72, 22));
      cbSort = new ComboBox { Location = new Point(92, 300), Width = 156, DropDownStyle = ComboBoxStyle.DropDownList };
      cbSort.Items.Add("按收到时间（默认）");
      cbSort.Items.Add("按修改时间");
      cbSort.SelectedIndex = CurSort == "mtime" ? 1 : 0;
      p.Controls.Add(cbSort);
      p.Controls.Add(SettingsForm.Lbl("也可以在「收到」栏底栏右侧直接切换", 258, 304, 260, 22, true));
      p.Controls.Add(SettingsForm.Lbl("说明：微信、企业微信只能看到已经下载到本机的文件（大文件需要在聊天里点一下下载）。Foxmail 的附件不单独存成文件，请把附件保存到「下载」或自己添加的文件夹。",
        16, 336, 500, 56, true));
      return p;
    }
    public void Commit() {
      var cfg = App.Cfg;
      cfg.CustomSources = new List<SourceDef>();
      // 只改这次列出来的来源的勾选状态；没列出来的（所在模块关着）保持原样
      for (int i = 0; i < sources.Count; i++) {
        if (sources[i].Custom) cfg.CustomSources.Add(sources[i]);
        if (clSources.GetItemChecked(i)) cfg.DisabledSources.Remove(sources[i].Id); else cfg.DisabledSources.Add(sources[i].Id);
      }
      var ex = new List<string>(); foreach (var o in lbEx.Items) ex.Add(o.ToString());
      App.SetExcludeDirs(ex);
      if (cbSort != null) SetSetting("sort", cbSort.SelectedIndex == 1 ? "mtime" : "recv");
      sourceNames = null;
    }

    public void SelfTest(string tempDir, Action<string, Func<string>> check) {
      check("按收到时间 / 修改时间排序", () => {
        string fA = System.IO.Path.Combine(tempDir, "a_后收到_早修改.pdf");
        string fB = System.IO.Path.Combine(tempDir, "b_先收到_晚修改.pdf");
        File.WriteAllText(fA, "a"); File.WriteAllText(fB, "b");
        DateTime now = DateTime.Now;
        File.SetLastWriteTime(fA, now.AddDays(-10));
        File.SetLastWriteTime(fB, now.AddMinutes(-1));
        var oldItems = App.Recv.Items;
        string oldSort = CurSort;
        try {
          var src = new SourceDef { Name = "测试" };
          var itA = App.Recv.Classify(fA, src, now.AddMinutes(-2));
          var itB = App.Recv.Classify(fB, src, now.AddHours(-3));
          App.Recv.Items = new List<RecvItem> { itB, itA };

          SetSort("recv");
          var b1 = new TabBuilder(App.Panel, TabId, "", "all");
          BuildRows(b1);
          var paths1 = new List<string>(); foreach (var r in b1.Rows) if (r.Kind == RowKind.Item) paths1.Add(r.Path);
          if (paths1.Count != 2 || paths1[0] != fA || paths1[1] != fB) throw new Exception("按收到时间顺序不对");

          SetSort("mtime");
          var b2 = new TabBuilder(App.Panel, TabId, "", "all");
          BuildRows(b2);
          var paths2 = new List<string>(); foreach (var r in b2.Rows) if (r.Kind == RowKind.Item) paths2.Add(r.Path);
          if (paths2.Count != 2 || paths2[0] != fB || paths2[1] != fA) throw new Exception("按修改时间顺序不对");

          // 收到后再次修改 fA，再按修改时间排应立刻排到最前
          File.SetLastWriteTime(fA, now.AddSeconds(5));
          var b3 = new TabBuilder(App.Panel, TabId, "", "all");
          BuildRows(b3);
          var paths3 = new List<string>(); foreach (var r in b3.Rows) if (r.Kind == RowKind.Item) paths3.Add(r.Path);
          if (paths3.Count != 2 || paths3[0] != fA || paths3[1] != fB) throw new Exception("文件再次修改后排序未刷新");
          return "两种排序及修改后刷新均正确";
        } finally {
          App.Recv.Items = oldItems;
          SetSort(oldSort);
        }
      });
    }
  }

}
