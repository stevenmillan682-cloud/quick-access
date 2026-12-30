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

  public partial class PanelForm {
    // ------------------------------------------------ rows
    // 「固定」栏在这里生成；其他栏由各自模块的 BuildRows 生成（见 modules\*\*Module.cs）
    public void Rebuild() {
      string q = search.Text.Trim();
      rows.Clear();
      var m = CurMod;
      if (tab != "pins" && m == null) tab = "pins";   // 这个栏的模块被关掉了
      if (tab == "pins") BuildPins(q);
      else {
        var b = new TabBuilder(this, tab, q, CurFilter);
        try { m.BuildRows(b); } catch (Exception ex) { Program.Log(ex); }
        rows.AddRange(b.Rows);
      }
      if (q.Length > 0) {   // 搜索框有字：在本栏结果下面追加全局搜索结果（已经列出的不重复）
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows) if (r.Path != null) shown.Add(r.Path);
        foreach (var sm in app.Modules.Active<ISearchModule>()) {
          var sb = new TabBuilder(this, tab, q, CurFilter);
          try { sm.AppendResults(sb, shown); } catch (Exception ex) { Program.Log(ex); }
          foreach (var r in sb.Rows) { if (r.Path != null) shown.Add(r.Path); rows.Add(r); }
        }
      }
      built = true; builtTab = tab;
      offs.Clear(); totalH = 0;
      foreach (var r in rows) { offs.Add(totalH); totalH += r.H; }
      scroll = Math.Max(0, Math.Min(MaxScroll, scroll));
      if (selIdx >= rows.Count) selIdx = -1;
      hoverIdx = -1;
      Invalidate();
    }
    internal Row ItemRow(string path, string right) {
      var r = new Row(); r.Kind = RowKind.Item; r.Path = path; r.H = (int)(46 * s); r.Right = right;
      string trimmed = path.TrimEnd('\\');
      r.Name = System.IO.Path.GetFileName(trimmed); if (string.IsNullOrEmpty(r.Name)) r.Name = path;
      r.IsDir = Util.IsDir(path); r.Exists = r.IsDir || Util.IsFile(path);
      r.Icon = r.Exists ? app.IconFor(path) : null;
      r.Case = Cases.Of(path);
      if (r.Case != null) { string rel = Cases.RelDir(r.Case, path); r.Line2 = rel == null ? app.Cfg.Noun + "文件夹" : rel; }
      else { try { r.Line2 = System.IO.Path.GetDirectoryName(trimmed) ?? ""; } catch { r.Line2 = ""; } if (r.Line2.Length == 0) r.Line2 = path; }
      return r;
    }
    internal Row Header(string text) { var r = new Row(); r.Kind = RowKind.Header; r.Name = text; r.H = (int)(30 * s); return r; }
    internal Row SubRow(string path, string name, string right, bool dir) {
      var r = new Row(); r.Kind = RowKind.Sub; r.Path = path; r.Name = name; r.Right = right; r.IsDir = dir; r.H = (int)(34 * s);
      r.Icon = app.IconFor(path); r.Case = Cases.Of(path);
      return r;
    }
    internal bool IsExpanded(string key) { return expanded.Contains(key); }

    void BuildPins(string q) {
      for (int i = 0; i < app.Pins.Count; i++) {
        var p = app.Pins[i]; var c = Cases.Of(p.Path);
        if (!Util.Match(q, p.Path, c == null ? null : c.Label)) continue;
        var r = ItemRow(p.Path, null); r.PinIndex = i; r.Tab = "pins"; rows.Add(r);
      }
    }
  }

}
