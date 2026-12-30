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

  // 「项目」栏（名称可改，如“案件”）：总文件夹下每个子文件夹算一个项目（识别规则见 Cases.cs）
  public class CasesModule : ModuleBase, ITabModule, ISettingsModule {
    TextBox tbNoun; ListBox lbRoots; ComboBox cbPreset;
    public override string Id { get { return "cases"; } }
    public override string Name { get { return "项目文件夹"; } }
    public override string Description { get { return "把一个或几个总文件夹下的子文件夹当作项目（如案件），最近动过的排前面，可展开看子目录和最新文档；收到的文件也会自动猜属于哪个项目"; } }
    public override int Order { get { return 200; } }

    public override void Start(App app) { base.Start(app); Cases.Configure(App.Cfg.Roots, App.Cfg.Preset == "patent"); }
    public override void Stop() { Cases.Configure(new List<string>(), false); }

    string Noun { get { return App.Cfg.Noun; } }
    public string TabId { get { return "cases"; } }
    public string TabTitle { get { return Noun; } }
    public string[][] Filters { get { return null; } }
    public string DefaultFilter { get { return "all"; } }
    public string Footer { get { return "点箭头展开 · 双击打开" + Noun + "文件夹"; } }
    public string EmptyText(string filter, bool searching) { return Cases.Roots.Count == 0 ? "还没有设置" + Noun + "文件夹，点这里设置" : "没有找到" + Noun + "文件夹"; }
    public int Badge { get { return 0; } }
    public void OnShow() { }
    public void OnEmptyClick() { if (Cases.Roots.Count == 0) App.ShowSettings("cases"); }

    DateTime Activity(CaseInfo c, List<HistItem> hist) {
      DateTime best = DateTime.MinValue;
      try { best = Directory.GetLastWriteTime(c.Key); } catch { }
      string prefix = c.Key + "\\";
      foreach (var h in hist) {
        if (h.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || string.Equals(h.Path, c.Key, StringComparison.OrdinalIgnoreCase)) {
          var t = new DateTime(h.T, DateTimeKind.Utc).ToLocalTime(); if (t > best) best = t;
        }
      }
      var docs = Cases.LatestDocs(c);
      if (docs.Count > 0 && docs[0].Time > best) best = docs[0].Time;
      return best;
    }

    public void BuildRows(TabBuilder b) {
      var cs = Cases.Active();
      var act = new Dictionary<string, DateTime>();
      var hist = App.Hist.Copy();
      foreach (var c in cs) act[c.Key] = Activity(c, hist);
      cs.Sort((x, y) => act[y.Key].CompareTo(act[x.Key]));
      float s = App.S;
      foreach (var c in cs) {
        if (!b.Match(c.Folder)) continue;
        var docs = Cases.LatestDocs(c);
        var r = new Row(); r.Kind = RowKind.Case; r.Path = c.Key; r.Case = c; r.Name = c.Title; r.H = (int)(50 * s);
        r.Right = Util.Rel(act[c.Key]); r.Expanded = b.IsExpanded(c.Key);
        r.Line2 = docs.Count > 0 ? "最新：" + docs[0].Name : c.Folder;
        b.Add(r);
        if (!r.Expanded) continue;
        string[] subs; try { subs = Directory.GetDirectories(c.Key); Array.Sort(subs, StringComparer.OrdinalIgnoreCase); } catch { subs = new string[0]; }
        foreach (var d in subs) {
          if (System.IO.Path.GetFileName(d).StartsWith(".")) continue;
          b.Add(b.Sub(d, System.IO.Path.GetFileName(d), null, true));
        }
        int k = 0;
        foreach (var d in docs) { if (k++ >= 4) break; b.Add(b.Sub(d.Path, d.Name, Util.Rel(d.Time), false)); }
      }
    }

    // ---- 设置页
    public TabPage BuildPage(SettingsForm form) {
      var cfg = App.Cfg;
      var p = new TabPage("项目文件夹");
      p.Controls.Add(SettingsForm.Lbl("选一个或几个总文件夹，里面每个子文件夹算一个" + cfg.Noun + "（以“_”或“.”开头的不算）。", 16, 16, 500, 36));
      lbRoots = new ListBox { Location = new Point(16, 56), Size = new Size(400, 130), HorizontalScrollbar = true };
      foreach (var r in cfg.Roots) lbRoots.Items.Add(r);
      p.Controls.Add(lbRoots);
      var add = new Button { Text = "添加…", Location = new Point(426, 56), Size = new Size(88, 28) };
      var del = new Button { Text = "移除", Location = new Point(426, 90), Size = new Size(88, 28) };
      add.Click += (o, e) => {
        using (var d = new FolderBrowserDialog()) { d.Description = "选择总文件夹（里面每个子文件夹是一个" + cfg.Noun + "）"; if (d.ShowDialog(form) == DialogResult.OK && !lbRoots.Items.Contains(d.SelectedPath)) lbRoots.Items.Add(d.SelectedPath); }
      };
      del.Click += (o, e) => { if (lbRoots.SelectedIndex >= 0) lbRoots.Items.RemoveAt(lbRoots.SelectedIndex); };
      p.Controls.Add(add); p.Controls.Add(del);
      p.Controls.Add(SettingsForm.Lbl("名称显示方式", 16, 200));
      cbPreset = new ComboBox { Location = new Point(16, 224), Width = 498, DropDownStyle = ComboBoxStyle.DropDownList };
      cbPreset.Items.Add("通用：去掉文件夹名里的日期");
      cbPreset.Items.Add("专利案件：再去掉公开号，如 “001 20240101-CN100000000A 示例项目” → “001 示例项目”");
      cbPreset.SelectedIndex = cfg.Preset == "patent" ? 1 : 0;
      p.Controls.Add(cbPreset);
      p.Controls.Add(SettingsForm.Lbl("这类文件夹叫什么（显示在栏目标题和菜单上）", 16, 268));
      tbNoun = new TextBox { Text = cfg.Noun, Location = new Point(16, 292), Width = 140 };
      p.Controls.Add(tbNoun);
      p.Controls.Add(SettingsForm.Lbl("例如：案件、项目、客户", 166, 295, 300, 20, true));
      p.Controls.Add(SettingsForm.Lbl("收到的文件会按文件名里的编号、文献号、" + cfg.Noun + "名称里的词，自动猜属于哪个" + cfg.Noun + "。", 16, 336, 500, 40, true));
      return p;
    }
    public void Commit() {
      var cfg = App.Cfg;
      var roots = new List<string>(); foreach (var o in lbRoots.Items) roots.Add((string)o);
      cfg.Roots = roots;
      cfg.Preset = cbPreset.SelectedIndex == 1 ? "patent" : "generic";
      cfg.Noun = tbNoun.Text.Trim().Length > 0 ? tbNoun.Text.Trim() : "案件";
      Cases.Configure(cfg.Roots, cfg.Preset == "patent");
    }
  }

}
