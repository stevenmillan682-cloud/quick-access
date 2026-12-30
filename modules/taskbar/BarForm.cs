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

  // ---------------------------------------------------------------- 任务栏按钮
  public class BarForm : Form {
    App app; Timer pos = new Timer(); IntPtr taskbar = IntPtr.Zero; int sampleTick = 0, barH = 40; bool hover, dropping;
    ContextMenuStrip menu; Font font, fBadge;
    Timer flashTm = new Timer(); int flashT0 = -1; const int FlashMs = 320;
    const string Label = "快速访问";
    string BadgeText { get { return app.UnreadCount > 99 ? "99+" : app.UnreadCount.ToString(); } }

    public BarForm(App a) {
      app = a;
      FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
      DoubleBuffered = true; AllowDrop = true; Text = "QuickAccessBar";
      pos.Interval = 250; pos.Tick += (s, e) => Reposition();
      flashTm.Interval = 15; flashTm.Tick += (s, e) => { if (Anim.Now - flashT0 >= FlashMs) { flashT0 = -1; flashTm.Stop(); } Invalidate(); };
      menu = app.MakeMenu();
      app.Item(menu, "展开面板", (s, e) => app.TogglePanel(ScreenRect(), true));
      app.Item(menu, "变回悬浮球", (s, e) => app.SetMode("ball", true));
      app.Item(menu, "设置…", (s, e) => app.ShowSettings("general"));
      menu.Items.Add(new ToolStripSeparator());
      app.Item(menu, "退出", (s, e) => app.Quit());
    }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }

    public void Start() { sampleTick = 0; pos.Start(); Reposition(); }
    public void Stop() {
      pos.Stop();
      if (IsHandleCreated && taskbar != IntPtr.Zero && Native.GetParent(Handle) == taskbar) Native.SetParent(Handle, IntPtr.Zero);
      taskbar = IntPtr.Zero;
      Hide();
    }
    public Rectangle ScreenRect() { Native.RECT r; Native.GetWindowRect(Handle, out r); return new Rectangle(r.L, r.T, r.R - r.L, r.B - r.T); }

    // 选悬浮球最后所在屏幕的任务栏；找不到就用主任务栏
    IntPtr PickTaskbar() {
      var all = new List<IntPtr>();
      IntPtr primary = Native.FindWindow("Shell_TrayWnd", null); if (primary != IntPtr.Zero) all.Add(primary);
      IntPtr h = IntPtr.Zero; while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) all.Add(h);
      Point anchor = app.Cfg.BallX == int.MinValue ? Screen.PrimaryScreen.Bounds.Location : new Point(app.Cfg.BallX + 20, app.Cfg.BallY + 20);
      var screen = Screen.FromPoint(anchor).Bounds;
      foreach (var t in all) { Native.RECT r; if (Native.GetWindowRect(t, out r) && Native.IsWindowVisible(t) && screen.IntersectsWith(new Rectangle(r.L, r.T, r.R - r.L, r.B - r.T))) return t; }
      return primary;
    }

    int MeasureWidth() {
      float s = barH / 40f;
      float px = Math.Max(12f, 12.5f * s);
      if (font == null || Math.Abs(font.Size - px) > 0.3f) {
        font = new Font("Microsoft YaHei UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
        fBadge = new Font("Segoe UI", Math.Max(10f, 10.5f * s), FontStyle.Bold, GraphicsUnit.Pixel);
      }
      int tw = TextRenderer.MeasureText(Label, font, Size.Empty, TextFormatFlags.NoPadding).Width;
      int bw = app.UnreadCount > 0 ? (int)(Math.Max(16, TextRenderer.MeasureText(BadgeText, fBadge, Size.Empty, TextFormatFlags.NoPadding).Width + 8) + 5 * s) : 0;
      return (int)(8 * s) + (int)(20 * s) + (int)(6 * s) + tw + bw + (int)(10 * s);
    }

    void Reposition() {
      IntPtr tb = PickTaskbar();
      Native.RECT tr; if (tb == IntPtr.Zero || !Native.GetWindowRect(tb, out tr)) return;
      if (tb != taskbar) {
        if (taskbar != IntPtr.Zero && Native.GetParent(Handle) == taskbar) Native.SetParent(Handle, IntPtr.Zero);
        taskbar = tb; sampleTick = 0;
      }
      int h = tr.B - tr.T, w = tr.R - tr.L;
      if (w < h || !Native.IsWindowVisible(tb)) { if (Visible) Hide(); return; }
      barH = h; int width = MeasureWidth(); float s = barH / 40f;
      int right = tr.R - (int)(8 * s);
      bool primary = tb == Native.FindWindow("Shell_TrayWnd", null);
      IntPtr edge = Native.FindWindowEx(tb, IntPtr.Zero, primary ? "TrayNotifyWnd" : "ClockButton", null);
      Native.RECT nr;
      if (edge != IntPtr.Zero && Native.IsWindowVisible(edge) && Native.GetWindowRect(edge, out nr)) right = nr.L - (int)(6 * s);
      // 让开 AI CLI 看板的光点条
      IntPtr board = Native.FindWindowEx(tb, IntPtr.Zero, null, "AiCliBoardTray");
      Native.RECT br;
      if (board != IntPtr.Zero && Native.IsWindowVisible(board) && Native.GetWindowRect(board, out br) && br.L < right + 2) right = Math.Min(right, br.L - (int)(6 * s));
      int x = right - width;
      if (sampleTick-- <= 0) {
        sampleTick = 20;   // 每 5 秒取一次任务栏底色（切深浅色、透明度变化时跟得上）
        Color bg = Native.SampleColor(tb, x - 6, x - 1);
        if (bg != BackColor) { BackColor = bg; Invalidate(); }
      }
      if (!Visible) Show();
      bool embedded = Native.GetParent(Handle) == tb;
      if (!embedded) {
        int old = Native.GetWindowStyle(Handle, -16);
        Native.SetWindowStyle(Handle, -16, (old & unchecked((int)~0x80000000u)) | 0x40000000);
        Native.SetParent(Handle, tb);
        embedded = Native.GetParent(Handle) == tb;
        if (embedded) { int ex = Native.GetWindowStyle(Handle, -20); Native.SetWindowStyle(Handle, -20, ex | 0x00080000); if (!Native.SetLayeredWindowAttributes(Handle, 0, 255, 2)) Native.SetWindowStyle(Handle, -20, ex); }
        else Native.SetWindowStyle(Handle, -16, old);
      }
      Native.RECT cur;
      bool moved = !Native.GetWindowRect(Handle, out cur) || cur.L != x || cur.T != tr.T || cur.R - cur.L != width || cur.B - cur.T != h;
      if (moved) Native.SetWindowPos(Handle, embedded ? IntPtr.Zero : new IntPtr(-1), embedded ? x - tr.L : x, embedded ? 0 : tr.T, width, h, 0x0010 | 0x0200 | 0x0020);
      else if (embedded) Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    protected override void OnPaint(PaintEventArgs e) {
      var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
      float s = barH / 40f;
      bool darkBar = BackColor.GetBrightness() < 0.5f;
      if (hover || dropping || app.Panel.IsOpen) {
        Color hc = darkBar ? Color.FromArgb(dropping ? 50 : 28, 255, 255, 255) : Color.FromArgb(dropping ? 30 : 16, 0, 0, 0);
        using (var b = new SolidBrush(hc)) using (var p = Native.RoundRect(2 * s, 4 * s, Width - 4 * s, Height - 8 * s, 5 * s)) g.FillPath(b, p);
      }
      float d = 20 * s; var c = new RectangleF(8 * s, (Height - d) / 2f, d, d);
      app.T.DrawBadge(g, c, hover);
      if (flashT0 != -1) {   // 放入后按钮淡蓝一闪
        double k = Anim.Clamp((Anim.Now - flashT0) / (double)FlashMs);
        using (var b = new SolidBrush(Color.FromArgb((int)(110 * (1 - k)), 96, 165, 250))) using (var p = Native.RoundRect(2 * s, 4 * s, Width - 4 * s, Height - 8 * s, 5 * s)) g.FillPath(b, p);
      }
      int tx = (int)(c.Right + 6 * s);
      Color fg = darkBar ? Color.FromArgb(235, 235, 235) : Color.FromArgb(30, 30, 30);
      if (font == null) MeasureWidth();
      TextRenderer.DrawText(g, Label, font, new Rectangle(tx, 0, Width - tx, Height), fg,
        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
      if (app.UnreadCount > 0) {
        int lw = TextRenderer.MeasureText(Label, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        string bt = BadgeText; int bw = Math.Max(16, TextRenderer.MeasureText(bt, fBadge, Size.Empty, TextFormatFlags.NoPadding).Width + 8), bh = (int)(16 * s);
        var br = new Rectangle(tx + lw + (int)(5 * s), (Height - bh) / 2, bw, bh);
        using (var b = new SolidBrush(Color.FromArgb(239, 68, 68))) using (var p = Native.RoundRect(br.X, br.Y, br.Width, br.Height, bh / 2f)) g.FillPath(b, p);
        TextRenderer.DrawText(g, bt, fBadge, br, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
      }
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Right) { menu.Show(Cursor.Position); return; }
      if (e.Button == MouseButtons.Left) { app.TogglePanel(ScreenRect(), true); Invalidate(); }
    }
    protected override void OnDragEnter(DragEventArgs e) {
      base.OnDragEnter(e);
      e.Effect = app.DroppedPaths(e.Data) != null ? DragDropEffects.Link : DragDropEffects.None;
      dropping = e.Effect != DragDropEffects.None; Invalidate();
    }
    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropping = false; Invalidate(); }
    protected override void OnDragDrop(DragEventArgs e) {
      base.OnDragDrop(e); dropping = false; Invalidate();
      var paths = app.DroppedPaths(e.Data);
      if (paths != null && app.AddPaths(paths) > 0) {
        app.Panel.HighlightPaths(paths);
        if (Anim.On) { flashT0 = Anim.Now; flashTm.Start(); }
      }
    }
  }

}
