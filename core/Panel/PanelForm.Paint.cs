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
    // ------------------------------------------------ paint
    const TextFormatFlags L = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
    static Color Mix(Color a, Color b, float k) { return Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k)); }

    protected override void OnPaint(PaintEventArgs e) {
      var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(T.Bg);
      // 列表
      var lr = ListRect;
      if (rows.Count == 0) DrawEmpty(g, lr);
      else {
        g.SetClip(lr);
        for (int i = 0; i < rows.Count; i++) {
          var r = new Rectangle(lr.X, lr.Y + offs[i] - scroll, lr.Width, rows[i].H);
          if (r.Bottom < lr.Top || r.Top > lr.Bottom) continue;
          DrawRow(g, rows[i], r, i == selIdx, i == hoverIdx);
        }
        g.ResetClip();
        if (MaxScroll > 0) {
          float trackH = lr.Height - 8 * s, thumbH = Math.Max(24 * s, trackH * lr.Height / totalH);
          float ty = lr.Top + 4 * s + (trackH - thumbH) * scroll / MaxScroll;
          using (var b = new SolidBrush(Color.FromArgb(T.Dark ? 70 : 50, T.Sub))) using (var p = Native.RoundRect(Width - 7 * s, ty, 3.5f * s, thumbH, 1.75f * s)) g.FillPath(b, p);
        }
        if (dropping) using (var pen = new Pen(T.Accent, 2f * s)) using (var p = Native.RoundRect(lr.X + 1 * s, lr.Y + 1 * s, lr.Width - 2 * s, lr.Height - 2 * s, 10 * s)) g.DrawPath(pen, p);
      }
      // 列表先画；露出列表区的半行（文字不一定受裁剪）用底色盖掉，再画顶栏和底栏
      using (var bg = new SolidBrush(T.Bg)) {
        g.FillRectangle(bg, 0, 0, Width, lr.Top);
        g.FillRectangle(bg, 0, lr.Bottom, Width, Height - lr.Bottom);
      }

      // 顶栏
      var badge = new RectangleF(pad, (topH - 22 * s) / 2f, 22 * s, 22 * s);
      T.DrawBadge(g, badge, false);
      int tx = (int)(badge.Right + 8 * s);
      TextRenderer.DrawText(g, "快速访问", fTitle, new Rectangle(tx, 0, Width, topH), T.Fg, L | TextFormatFlags.VerticalCenter);
      int tw = TextRenderer.MeasureText("快速访问", fTitle, Size.Empty, L).Width;
      string count = tab == "pins" ? app.Pins.Count + " 项" : CountCases() > 0 ? CountCases() + " 个" : CountItems() + " 项";
      TextRenderer.DrawText(g, count, fCount, new Rectangle(tx + tw + (int)(8 * s), 0, Width, topH + (int)(1 * s)), T.Sub, L | TextFormatFlags.VerticalCenter);
      DrawIconButton(g, GearBtn, "\uE713", "⚙", hoverHit == "gear", false);
      DrawIconButton(g, AddBtn, "\uE710", "+", hoverHit == "add", false);
      bool pinned = app.Cfg.PanelPinned;
      DrawIconButton(g, PinBtn, pinned ? "\uE840" : "\uE718", pinned ? "◆" : "◇", hoverHit == "pin", pinned);
      DrawIconButton(g, CloseBtn, "\uE8BB", "×", hoverHit == "close", false);

      // 分段标签
      using (var b = new SolidBrush(T.Hover)) using (var p = Native.RoundRect(TabsBox.X, TabsBox.Y, TabsBox.Width, TabsBox.Height, 9 * s)) g.FillPath(b, p);
      for (int i = 0; i < Tabs.Length; i++) {
        var r = TabRect(i); bool on = Tabs[i][0] == tab, hot = hoverHit == "tab:" + Tabs[i][0];
        Color bg = T.Hover;
        if (on) { bg = T.Dark ? Color.FromArgb(62, 65, 74) : Color.White; using (var b = new SolidBrush(bg)) using (var p = Native.RoundRect(r.X, r.Y, r.Width, r.Height, 7 * s)) g.FillPath(b, p); }
        TextRenderer.DrawText(g, Tabs[i][1], on ? fTabB : fTab, r, on ? T.Fg : hot ? T.Fg : T.Sub, bg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | L | TextFormatFlags.EndEllipsis);
        var tmod = TabMod(Tabs[i][0]);
        if (tmod != null && tmod.Badge > 0) {
          float d = 7 * s; using (var b = new SolidBrush(Color.FromArgb(239, 68, 68))) g.FillEllipse(b, r.Right - d - 5 * s, r.Y + 4 * s, d, d);
        }
      }
      if (HasFilters) for (int i = 0; i < Filters.Length; i++) {
        var r = FilterRect(i); bool on = Filters[i][0] == CurFilter, hot = hoverHit == "flt:" + Filters[i][0];
        Color bg = T.Bg;
        if (on || hot) { bg = on ? Mix(T.Bg, T.Accent, T.Dark ? 0.22f : 0.12f) : T.Hover; using (var b = new SolidBrush(bg)) using (var p = Native.RoundRect(r.X, r.Y, r.Width, r.Height, r.Height / 2f)) g.FillPath(b, p); }
        TextRenderer.DrawText(g, Filters[i][1], fSmall, r, on ? (T.Dark ? Color.FromArgb(147, 197, 253) : T.Accent) : T.Sub, bg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | L);
      }

      // 搜索框
      var sbx = SearchBox;
      using (var b = new SolidBrush(T.Hover)) using (var p = Native.RoundRect(sbx.X, sbx.Y, sbx.Width, sbx.Height, 9 * s)) g.FillPath(b, p);
      using (var pen = new Pen(T.Faint, 1.6f * s)) {
        float cx = sbx.X + 15 * s, cy = sbx.Y + sbx.Height / 2f - 1 * s, rr = 5 * s;
        g.DrawEllipse(pen, cx - rr, cy - rr, rr * 2, rr * 2);
        g.DrawLine(pen, cx + rr * 0.72f, cy + rr * 0.72f, cx + rr * 1.6f, cy + rr * 1.6f);
      }

      using (var pen = new Pen(T.Line, 1)) g.DrawLine(pen, pad, Height - footH, Width - pad, Height - footH);

      // 底栏
      string foot = notice;
      if (dropping) foot = "松开鼠标即可固定";
      if (foot == null) {
        var cm = CurMod;
        foot = cm != null ? cm.Footer : app.Cfg.PanelPinned ? "双击打开 · 右键更多 · 拖进来即可固定" : "双击打开 · 拖进来即可固定 · 点图钉可常驻";
      }
      bool hi = dropping || notice != null;
      var sb = SortBtn;
      int footW = sb.IsEmpty ? Width - pad * 2 : Math.Max(0, sb.Left - pad - (int)(8 * s));
      TextRenderer.DrawText(g, foot, fPath, new Rectangle(pad, Height - footH, footW, footH), hi ? (T.Dark ? Color.FromArgb(147, 197, 253) : T.Accent) : T.Faint, L | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
      if (!sb.IsEmpty) {
        bool hot = hoverHit == "sort";
        Color sbg = hot ? T.Hover : Mix(T.Bg, T.Accent, T.Dark ? 0.14f : 0.08f);
        using (var b = new SolidBrush(sbg)) using (var p = Native.RoundRect(sb.X, sb.Y, sb.Width, sb.Height, sb.Height / 2f)) g.FillPath(b, p);
        TextRenderer.DrawText(g, CurSortLabel() + " ▾", fSmall, sb, hot ? T.Fg : AccentText, sbg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | L);
      }

      if (useRegion) using (var pen = new Pen(T.Line, 1)) using (var p = Native.RoundRect(0, 0, Width - 1, Height - 1, 10 * s)) g.DrawPath(pen, p);
    }
    int CountItems() { int n = 0; foreach (var r in rows) if (r.Kind == RowKind.Item) n++; return n; }
    int CountCases() { int n = 0; foreach (var r in rows) if (r.Kind == RowKind.Case) n++; return n; }

    Color AccentText { get { return T.Dark ? Color.FromArgb(147, 197, 253) : Color.FromArgb(29, 78, 216); } }
    void DrawIconButton(Graphics g, Rectangle r, string glyph, string fallback, bool hot, bool on) { DrawIconButton(g, r, glyph, fallback, hot, on, fIcon); }
    void DrawIconButton(Graphics g, Rectangle r, string glyph, string fallback, bool hot, bool on, Font f) {
      if (hot || on) {
        Color bg = on ? Mix(T.Bg, T.Accent, T.Dark ? 0.22f : 0.12f) : T.Btn;
        using (var b = new SolidBrush(bg)) using (var p = Native.RoundRect(r.X, r.Y, r.Width, r.Height, 7 * s)) g.FillPath(b, p);
      }
      Color fg = on ? AccentText : hot ? T.Fg : T.Sub;
      var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
      if (f != null) TextRenderer.DrawText(g, glyph, f, r, fg, flags);
      else TextRenderer.DrawText(g, fallback, fBtn, r, fg, flags);
    }

    void DrawEmpty(Graphics g, Rectangle lr) {
      var em = CurMod;
      string text = search.Text.Trim().Length > 0 ? "没有找到匹配的项" :
                    tab == "pins" ? (dropping ? "松开鼠标即可固定" : "把文件或文件夹拖到这里") :
                    em != null ? em.EmptyText(CurFilter, false) : "";
      var r = new RectangleF(lr.X + 6 * s, lr.Y + 8 * s, lr.Width - 12 * s, Math.Min(lr.Height - 16 * s, 200 * s));
      if (tab == "pins") {
        using (var b = new SolidBrush(dropping ? Color.FromArgb(T.Dark ? 40 : 18, T.Accent) : T.Hover)) using (var p = Native.RoundRect(r.X, r.Y, r.Width, r.Height, 12 * s)) g.FillPath(b, p);
        using (var pen = new Pen(dropping ? T.Accent : T.Faint, 1.4f * s)) { pen.DashStyle = DashStyle.Dash; using (var p = Native.RoundRect(r.X, r.Y, r.Width, r.Height, 12 * s)) g.DrawPath(pen, p); }
        float d = 34 * s; T.DrawBadge(g, new RectangleF(r.X + (r.Width - d) / 2, r.Y + r.Height / 2 - d - 4 * s, d, d), dropping);
      }
      TextRenderer.DrawText(g, text, fName, new Rectangle((int)r.X, (int)(r.Y + r.Height / 2 + 6 * s), (int)r.Width, (int)(24 * s)), dropping ? T.Accent : T.Sub,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }

    void DrawPill(Graphics g, string text, int x, int cy, Color rowBg, out int width) { DrawPill(g, text, x, cy, rowBg, false, out width); }
    void DrawPill(Graphics g, string text, int x, int cy, Color rowBg, bool grey, out int width) {
      var f = fSmall; int tw = TextRenderer.MeasureText(text, f, Size.Empty, L).Width, ph = (int)(17 * s), pw = tw + (int)(12 * s);
      Color bg = grey ? Mix(rowBg, T.Sub, T.Dark ? 0.22f : 0.14f) : Mix(rowBg, T.Accent, T.Dark ? 0.24f : 0.13f);
      Color fg = grey ? T.Fg : T.Dark ? Color.FromArgb(160, 200, 255) : Color.FromArgb(37, 99, 235);
      using (var b = new SolidBrush(bg)) using (var p = Native.RoundRect(x, cy - ph / 2f, pw, ph, 4 * s)) g.FillPath(b, p);
      TextRenderer.DrawText(g, text, f, new Rectangle(x, cy - ph / 2, pw, ph), fg, bg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | L);
      width = pw;
    }

    void DrawRow(Graphics g, Row row, Rectangle r, bool sel, bool hot) {
      if (row.Kind == RowKind.Header) {
        TextRenderer.DrawText(g, row.Name, fHead, new Rectangle(r.X + (int)(10 * s), r.Y, r.Width, r.Height - (int)(4 * s)), T.Sub, T.Bg, L | TextFormatFlags.Bottom);
        return;
      }
      int indent = row.Kind == RowKind.Sub ? (int)(36 * s) : 0;
      var inner = new RectangleF(r.X + 4 * s + indent, r.Y + 2 * s, r.Width - 8 * s - indent, r.Height - 4 * s);
      Color rowBg = sel ? T.Sel : hot ? T.Hover : T.Bg;
      if (hiPaths != null && row.Path != null && hiPaths.Contains(row.Path)) {   // 新放入：淡蓝底色渐隐
        double k = Anim.Clamp((Anim.Now - hiT0) / (double)HiMs);
        rowBg = Mix(rowBg, Color.FromArgb(96, 165, 250), (float)((T.Dark ? 0.32 : 0.22) * (1 - Anim.InCubic(k))));
        sel = true;
      }
      if (sel || hot) using (var b = new SolidBrush(rowBg)) using (var path = Native.RoundRect(inner.X, inner.Y, inner.Width, inner.Height, 9 * s)) g.FillPath(b, path);
      int mid = r.Y + r.Height / 2;

      if (row.Kind == RowKind.Case) {
        float bs = 32 * s; var br = new RectangleF(inner.X + 8 * s, mid - bs / 2, bs, bs);
        using (var nb = new SolidBrush(Mix(rowBg, T.Accent, T.Dark ? 0.26f : 0.13f))) using (var p = Native.RoundRect(br.X, br.Y, br.Width, br.Height, 8 * s)) g.FillPath(nb, p);
        string num = string.IsNullOrEmpty(row.Case.Num) ? "案" : row.Case.Num;
        using (var nf = new SolidBrush(AccentText))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
          g.DrawString(num, fNum, nf, new RectangleF(br.X, br.Y + 0.5f * s, br.Width, br.Height), sf);
        int cx = (int)(br.Right + 11 * s), chevW = (int)(18 * s);
        int rw = TextRenderer.MeasureText(row.Right ?? "", fSmall, Size.Empty, L).Width;
        int cw = (int)(inner.Right - cx - chevW - 6 * s);
        TextRenderer.DrawText(g, row.Name, fNameB, new Rectangle(cx, mid - (int)(21 * s), cw, (int)(20 * s)), T.Fg, rowBg, L | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, row.Line2, fPath, new Rectangle(cx, mid + (int)(2 * s), cw - rw - (int)(8 * s), (int)(18 * s)), T.Sub, rowBg, L | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, row.Right ?? "", fSmall, new Rectangle(cx + cw - rw, mid + (int)(2 * s), rw, (int)(18 * s)), T.Faint, rowBg, L | TextFormatFlags.Top);
        // 展开箭头
        float ax = inner.Right - 14 * s, ay = mid, a = 3.6f * s;
        using (var pen = new Pen(T.Sub, 1.6f * s)) {
          pen.StartCap = pen.EndCap = LineCap.Round;
          if (row.Expanded) g.DrawLines(pen, new[] { new PointF(ax - a, ay - a / 2), new PointF(ax, ay + a / 2), new PointF(ax + a, ay - a / 2) });
          else g.DrawLines(pen, new[] { new PointF(ax - a / 2, ay - a), new PointF(ax + a / 2, ay), new PointF(ax - a / 2, ay + a) });
        }
        return;
      }

      int ic = (int)((row.Kind == RowKind.Sub ? 20 : 28) * s);
      var ir = new Rectangle((int)(inner.X + 10 * s), mid - ic / 2, ic, ic);
      if (row.Icon != null) {
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (row.Exists) g.DrawImage(row.Icon, ir);
        else using (var ia = new ImageAttributes()) {
          var cm = new ColorMatrix(); cm.Matrix33 = 0.35f; ia.SetColorMatrix(cm);
          g.DrawImage(row.Icon, ir, 0, 0, row.Icon.Width, row.Icon.Height, GraphicsUnit.Pixel, ia);
        }
      } else using (var pen = new Pen(T.Faint, 1.2f * s)) { pen.DashStyle = DashStyle.Dot; g.DrawRectangle(pen, ir); }
      int tx = ir.Right + (int)(11 * s), right = (int)(inner.Right - 10 * s);
      int rwid = string.IsNullOrEmpty(row.Right) ? 0 : TextRenderer.MeasureText(row.Right, fSmall, Size.Empty, L).Width;
      var acts = hot && row.Kind != RowKind.Case ? ButtonActions(row) : null;
      if (acts != null && acts.Count > 0) {   // 悬停：时间换成小按钮
        for (int j = 0; j < acts.Count; j++) {
          var a = acts[j];
          DrawIconButton(g, ActRect(r, row, j, acts.Count), a.Glyph, a.Fallback, hoverAct == a.Id && !a.Done, a.Done, fIconS);
        }
        int bw = ActRect(r, row, acts.Count - 1, acts.Count).Right - ActRect(r, row, 0, acts.Count).Left;
        if (row.Kind == RowKind.Sub) { TextRenderer.DrawText(g, row.Name, fName, new Rectangle(tx, r.Y, right - tx - bw - (int)(8 * s), r.Height), T.Fg, rowBg, L | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis); return; }
        rwid = bw; right += (int)(4 * s);
        DrawItemText(g, row, r, rowBg, tx, right, rwid, mid, false);
        return;
      }

      if (row.Kind == RowKind.Sub) {
        TextRenderer.DrawText(g, row.Name, fName, new Rectangle(tx, r.Y, right - tx - rwid - (int)(8 * s), r.Height), T.Fg, rowBg, L | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (rwid > 0) TextRenderer.DrawText(g, row.Right, fSmall, new Rectangle(right - rwid, r.Y, rwid, r.Height), T.Faint, rowBg, L | TextFormatFlags.VerticalCenter);
        return;
      }

      DrawItemText(g, row, r, rowBg, tx, right, rwid, mid, true);
    }
    void DrawItemText(Graphics g, Row row, Rectangle r, Color rowBg, int tx, int right, int rwid, int mid, bool showRight) {
      string name = row.Exists ? row.Name : row.Name + "（已不存在）";
      TextRenderer.DrawText(g, name, fName, new Rectangle(tx, mid - (int)(19 * s), right - tx - rwid - (int)(8 * s), (int)(20 * s)), row.Exists ? T.Fg : T.Faint, rowBg, L | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
      if (showRight && rwid > 0) TextRenderer.DrawText(g, row.Right, fSmall, new Rectangle(right - rwid, mid - (int)(18 * s), rwid, (int)(19 * s)), T.Faint, rowBg, L | TextFormatFlags.Bottom);
      int lx = tx, lineRight = showRight ? right : right - rwid - (int)(6 * s);
      if (row.Case != null) {
        int pw; DrawPill(g, row.Case.Label, lx, mid + (int)(10 * s), rowBg, out pw);
        lx += pw + (int)(6 * s);
      }
      TextRenderer.DrawText(g, row.Source != null ? row.Reason : row.Line2, fPath, new Rectangle(lx, mid + (int)(2 * s), Math.Max(0, lineRight - lx), (int)(18 * s)), T.Sub, rowBg, L | TextFormatFlags.Top | TextFormatFlags.PathEllipsis);
    }

    // ---- 行内小按钮
    // 一行能做的事：主程序自带（打开所在文件夹、固定/移除）+ 各 IRowActionModule 加的（解压、隐藏…）
    List<RowAction> AllActions(Row r) {
      var a = new List<RowAction>();
      if (r == null || r.Path == null || r.Kind == RowKind.Header) return a;
      string path = r.Path;
      foreach (var m in app.Modules.Active<IRowActionModule>()) { try { m.AddActions(r, r.Tab ?? tab, a); } catch (Exception ex) { Program.Log(ex); } }
      if (!r.Exists) { a.RemoveAll(x => x.Button); }
      else if (r.Kind != RowKind.Case) a.Add(new RowAction { Id = "reveal", Glyph = "\uE838", Fallback = "夹", Tip = "打开所在文件夹", MenuText = "打开所在文件夹", Run = () => app.Reveal(path) });
      if (r.PinIndex >= 0) {
        int idx = r.PinIndex;
        a.Add(new RowAction { Id = "unpin", Glyph = "\uE711", Fallback = "×", Tip = "从「固定」移除", MenuText = "移除", Run = () => app.Remove(idx) });
      } else if (r.Kind == RowKind.Item && r.Exists) {
        bool pinned = app.IsPinned(path);
        a.Add(new RowAction { Id = "pin", Glyph = pinned ? "\uE840" : "\uE718", Fallback = "钉", Tip = pinned ? "已在「固定」栏" : "固定到「固定」栏",
                              MenuText = pinned ? "已固定" : "固定到「固定」栏", Done = pinned, Run = () => Pinned(app.AddPaths(new[] { path })) });
      }
      return a;
    }
    List<RowAction> ButtonActions(Row r) { var l = AllActions(r); l.RemoveAll(x => !x.Button || string.IsNullOrEmpty(x.Glyph)); return l; }
    RowAction FindAction(Row r, string id) { foreach (var x in AllActions(r)) if (x.Id == id) return x; return null; }
    Rectangle ActRect(Rectangle rowRect, Row row, int j, int n) {
      int b = (int)(26 * s), gap = (int)(2 * s), right = rowRect.Right - (int)(10 * s);
      return new Rectangle(right - (n - j) * (b + gap) + gap, rowRect.Y + (rowRect.Height - b) / 2, b, b);
    }
    Rectangle RowRect(int i) { var lr = ListRect; return new Rectangle(lr.X, lr.Y + offs[i] - scroll, lr.Width, rows[i].H); }
    string ActAt(int i, Point pt) {
      if (i < 0 || rows[i].Kind == RowKind.Case) return null;
      var acts = ButtonActions(rows[i]); var rr = RowRect(i);
      for (int j = 0; j < acts.Count; j++) if (ActRect(rr, rows[i], j, acts.Count).Contains(pt)) return acts[j].Id;
      return null;
    }
    void DoAct(Row r, string id) {
      var a = FindAction(r, id);
      if (a != null && !a.Done && a.Enabled && a.Run != null) a.Run();
    }
    bool InCaseToggle(int i, Point pt) {   // 案件行：点编号块或右边箭头才展开/收起
      var rr = RowRect(i);
      return pt.X < rr.X + (int)(52 * s) || pt.X > rr.Right - (int)(34 * s);
    }
    void UpdateTip(int h, string act, string hit) {
      string t = "";
      if (act != null && h >= 0) { var a = FindAction(rows[h], act); t = a == null ? "" : a.Tip ?? ""; }
      else if (h >= 0 && rows[h].Path != null) t = rows[h].Path;
      else if (hit == "gear") t = "设置";
      else if (hit == "add") t = "添加文件或文件夹";
      else if (hit == "pin") t = app.Cfg.PanelPinned ? "已钉住：点别处不收起（点一下取消）" : "钉住面板：点别处不收起";
      else if (hit == "close") t = "收起 (Esc)";
      else if (hit == "sort") t = "切换排序方式";
      if (t != tipText) { tipText = t; tip.SetToolTip(this, t); }
    }
  }

}
