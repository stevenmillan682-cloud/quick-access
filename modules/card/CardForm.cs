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

  // ---------------------------------------------------------------- 新文件小卡片
  public class CardForm : Form {
    App app; Theme T; float s;
    List<RecvItem> items = new List<RecvItem>(); int extra;
    Timer life = new Timer(); bool hover, hoverClose; bool useRegion;
    Font fHead, fName, fSub;
    const TextFormatFlags L = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    public CardForm(App a) {
      app = a; T = a.T; s = a.S;
      FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
      DoubleBuffered = true; BackColor = T.Bg; Text = "快速访问 · 新文件";
      string yh = "Microsoft YaHei UI";
      fHead = new Font(yh, 12.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
      fName = new Font(yh, 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      fSub = new Font(yh, 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      life.Interval = 9000; life.Tick += (o, e) => { if (!hover) HideNow(); };
    }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.ExStyle |= 0x80 | 0x08000000; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      int round = 2; if (Native.DwmSetWindowAttribute(Handle, 33, ref round, 4) != 0) useRegion = true;
    }

    int HeadH { get { return (int)(34 * s); } }
    int RowH { get { return (int)(48 * s); } }
    Rectangle CloseBtn { get { int b = (int)(24 * s); return new Rectangle(Width - b - (int)(8 * s), (HeadH - b) / 2 + (int)(2 * s), b, b); } }

    public void Pop(List<RecvItem> hits) {
      // 新的排前面，和还没消失的合并
      var merged = new List<RecvItem>(hits);
      foreach (var it in items) if (!merged.Contains(it)) merged.Add(it);
      extra = Math.Max(0, merged.Count - 3) + (Visible ? extra : 0);
      items = merged.Count > 3 ? merged.GetRange(0, 3) : merged;
      int w = (int)(340 * s), h = HeadH + items.Count * RowH + (extra > 0 ? (int)(24 * s) : 0) + (int)(8 * s);
      Rectangle anchor = app.Cfg.Mode == "bar" ? app.Bar.ScreenRect() : app.Ball.BallRect();
      var wa = Screen.FromRectangle(anchor).WorkingArea;
      int gap = (int)(10 * s), x, y;
      if (app.Cfg.Mode == "bar") { x = anchor.Right - w; y = anchor.Top - h - gap; if (y < wa.Top) y = anchor.Bottom + gap; }
      else {
        bool rightHalf = anchor.Left + anchor.Width / 2 > wa.Left + wa.Width / 2;
        x = rightHalf ? anchor.Left - w - gap : anchor.Right + gap; y = anchor.Top + anchor.Height / 2 - HeadH / 2;
      }
      x = Math.Max(wa.Left + 4, Math.Min(wa.Right - w - 4, x)); y = Math.Max(wa.Top + 4, Math.Min(wa.Bottom - h - 4, y));
      Bounds = new Rectangle(x, y, w, h);
      if (useRegion) using (var p = Native.RoundRect(0, 0, w, h, 10 * s)) Region = new Region(p);
      if (!Visible) Show();
      Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
      life.Stop(); life.Interval = 9000; life.Start();
      Invalidate();
    }
    public void HideNow() { life.Stop(); if (Visible) Hide(); items.Clear(); extra = 0; }

    protected override void OnPaint(PaintEventArgs e) {
      var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(T.Bg);
      int pad = (int)(12 * s);
      var dot = new RectangleF(pad, (HeadH - 16 * s) / 2f + 2 * s, 16 * s, 16 * s);
      T.DrawBadge(g, dot, false);
      string src = items.Count > 0 ? items[0].Source : "";
      bool same = true; foreach (var it in items) if (it.Source != src) same = false;
      string person = items.Count > 0 ? items[0].Person : null;
      foreach (var it in items) if (it.Person != person) person = null;
      int total = items.Count + extra;
      string head = person != null ? person + " 给你发了" + (total > 1 ? " " + total + " 个文件" : "文件") : (same ? src + " " : "") + "收到新文件";
      TextRenderer.DrawText(g, head, fHead, new Rectangle((int)(dot.Right + 7 * s), (int)(2 * s), Width, HeadH), T.Fg, T.Bg, L | TextFormatFlags.VerticalCenter);
      if (hoverClose) using (var b = new SolidBrush(T.Btn)) using (var p = Native.RoundRect(CloseBtn.X, CloseBtn.Y, CloseBtn.Width, CloseBtn.Height, 6 * s)) g.FillPath(b, p);
      TextRenderer.DrawText(g, "×", fName, CloseBtn, hoverClose ? T.Fg : T.Sub, hoverClose ? T.Btn : T.Bg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
      int y = HeadH;
      foreach (var it in items) {
        int ic = (int)(26 * s); var ir = new Rectangle(pad, y + (RowH - ic) / 2, ic, ic);
        var icon = app.IconFor(it.Path); if (icon != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(icon, ir); }
        int tx = ir.Right + (int)(10 * s), tw = Width - tx - pad, mid = y + RowH / 2;
        TextRenderer.DrawText(g, it.Name, fName, new Rectangle(tx, mid - (int)(20 * s), tw, (int)(19 * s)), T.Fg, T.Bg, L | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
        string sub = (same ? "" : it.Source + " · ") + (it.Case != null ? "→ " + it.Case.Label + "  " : "") + string.Join(" · ", ReceiveModule.Why(it).ToArray());
        TextRenderer.DrawText(g, sub, fSub, new Rectangle(tx, mid + (int)(2 * s), tw, (int)(18 * s)), it.Case != null ? (T.Dark ? Color.FromArgb(147, 197, 253) : T.Accent) : T.Sub, T.Bg, L | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        y += RowH;
      }
      if (extra > 0) TextRenderer.DrawText(g, "还有 " + extra + " 个，点开查看", fSub, new Rectangle(pad, y, Width - pad * 2, (int)(22 * s)), T.Faint, T.Bg, L | TextFormatFlags.VerticalCenter);
      if (useRegion) using (var pen = new Pen(T.Line, 1)) using (var p = Native.RoundRect(0, 0, Width - 1, Height - 1, 10 * s)) g.DrawPath(pen, p);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; hoverClose = false; Invalidate(); life.Stop(); life.Interval = 4000; life.Start(); }
    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e); bool hc = CloseBtn.Contains(e.Location);
      if (hc != hoverClose) { hoverClose = hc; Invalidate(); }
      Cursor = Cursors.Hand;
    }
    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button != MouseButtons.Left) return;
      if (CloseBtn.Contains(e.Location)) { HideNow(); return; }
      app.OpenTab("recv");   // 单击卡片任意处：打开「收到」
    }
  }

}
