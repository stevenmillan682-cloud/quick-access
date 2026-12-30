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

  // ---------------------------------------------------------------- 悬浮球
  public class BallForm : Form {
    App app; int size, margin, dia; bool hover, dropping, down, dragging; Point downCursor, downLoc;
    ContextMenuStrip menu; ToolStripMenuItem miToggle;
    // 动效：悬停放大、拖入光晕、吞入回弹 + 涟漪、重复时摇头、新角标弹出
    Timer anim = new Timer();
    float scale = 1f, scaleFrom = 1f, scaleTo = 1f; int scaleT0 = -1;
    int gulpT0 = -1, rippleT0 = -1, shakeT0 = -1, popT0 = -1, glowT0 = 0;
    int lastUnread = 0;
    const int ScaleMs = 140, GulpMs = 220, RippleMs = 320, ShakeMs = 240, PopMs = 900;

    public BallForm(App a) {
      app = a;
      FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
      AllowDrop = true; Text = "QuickAccessBall";
      margin = (int)Math.Round(16 * app.S); dia = (int)Math.Round(44 * app.S); size = dia + margin * 2;   // 留够边给光晕和涟漪
      Size = new Size(size, size);
      anim.Interval = 15; anim.Tick += (s, e) => Step();
      FormClosed += (s, e) => anim.Stop();
      lastUnread = app.UnreadCount;

      menu = app.MakeMenu();
      miToggle = app.Item(menu, "展开面板", (s, e) => app.TogglePanel(BallRect(), false));
      var miBar = app.Item(menu, "缩到任务栏", (s, e) => app.SetMode("bar", true));
      app.Item(menu, "设置…", (s, e) => app.ShowSettings("general"));
      menu.Items.Add(new ToolStripSeparator());
      app.Item(menu, "退出", (s, e) => app.Quit());
      menu.Opening += (s, e) => { miToggle.Text = app.Panel.IsOpen ? "收起面板" : "展开面板"; miBar.Visible = app.Modules.IsOn("taskbar"); };
    }
    protected override CreateParams CreateParams {
      get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000; return cp; } // layered | toolwindow | noactivate
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    public Rectangle BallRect() { return new Rectangle(Left + margin, Top + margin, dia, dia); }

    public void ShowBall() {
      Rectangle wa = Screen.PrimaryScreen.WorkingArea;
      int cx = app.Cfg.BallCX, cy = app.Cfg.BallCY;
      if (cx == int.MinValue && app.Cfg.BallX != int.MinValue) {   // 老版本存的是窗口左上角（边距 10、球 48）
        int om = (int)Math.Round(10 * app.S), od = (int)Math.Round(48 * app.S);
        cx = app.Cfg.BallX + om + od / 2; cy = app.Cfg.BallY + om + od / 2;
      }
      int x = cx - size / 2, y = cy - size / 2;
      bool onScreen = false;
      if (cx != int.MinValue) foreach (var sc in Screen.AllScreens) if (sc.WorkingArea.IntersectsWith(new Rectangle(x, y, size, size))) onScreen = true;
      if (!onScreen) { x = wa.Right - size - (int)(6 * app.S); y = wa.Top + (int)(wa.Height * 0.62); }
      Location = new Point(x, y);
      if (!Visible) Show();
      Render();
    }

    // ---- 动画驱动
    void Kick() { if (Anim.On && !anim.Enabled) anim.Start(); Render(); }
    void SetHot() {
      float target = (hover || dropping) && Anim.On ? 1.05f : 1f;
      if (dropping && glowT0 == 0) glowT0 = Anim.Now;
      if (!dropping) glowT0 = 0;
      if (target != scaleTo) { scaleFrom = scale; scaleTo = target; scaleT0 = Anim.Now; }
      Kick();
    }
    void Step() {
      int t = Anim.Now; bool busy = false;
      if (scaleT0 != -1) {
        double k = (t - scaleT0) / (double)ScaleMs;
        if (k >= 1) { scale = scaleTo; scaleT0 = -1; } else { scale = Anim.Lerp(scaleFrom, scaleTo, Anim.OutCubic(k)); busy = true; }
      }
      if (gulpT0 != -1) { if (t - gulpT0 < GulpMs) busy = true; else gulpT0 = -1; }
      if (rippleT0 != -1) { if (t - rippleT0 < RippleMs) busy = true; else rippleT0 = -1; }
      if (shakeT0 != -1) { if (t - shakeT0 < ShakeMs) busy = true; else shakeT0 = -1; }
      if (popT0 != -1) { if (t - popT0 < PopMs) busy = true; else popT0 = -1; }
      if (dropping) busy = true;   // 光晕呼吸
      Render();
      if (!busy) anim.Stop();
    }
    float CurScale() {
      if (gulpT0 == -1) return scale;
      double ms = Anim.Now - gulpT0;   // 1.05 → 0.94 → 1.02 → 1.00
      if (ms < 80) return Anim.Lerp(1.05f, 0.94f, Anim.OutCubic(ms / 80));
      if (ms < 160) return Anim.Lerp(0.94f, 1.02f, Anim.OutCubic((ms - 80) / 80));
      return Anim.Lerp(1.02f, 1f, Anim.OutCubic((ms - 160) / 60));
    }
    float ShakeDx() {
      if (shakeT0 == -1) return 0;
      double k = (Anim.Now - shakeT0) / (double)ShakeMs; if (k >= 1) return 0;
      return (float)(4 * app.S * Math.Sin(k * Math.PI * 6) * (1 - k));
    }
    float PopScale() {
      if (popT0 == -1) return 1;
      double ms = Anim.Now - popT0;
      if (ms < 180) return Anim.Lerp(0.3f, 1.2f, Anim.OutCubic(ms / 180));
      if (ms < 360) return Anim.Lerp(1.2f, 1f, Anim.OutCubic((ms - 180) / 180));
      return 1;
    }
    void Gulp() {
      if (!Anim.On) { Render(); return; }
      gulpT0 = rippleT0 = Anim.Now; scaleT0 = -1; scale = scaleFrom = scaleTo = 1f; Kick();
    }
    void Shake() { if (!Anim.On) { Render(); return; } shakeT0 = Anim.Now; Kick(); }

    public void Render() {
      if (IsDisposed) return;   // 程序退出时窗口已关，还没停的动画、计时器不再画
      if (!IsHandleCreated) CreateHandle();
      float s = app.S;
      if (app.UnreadCount > 0 && lastUnread == 0 && Anim.On) { popT0 = Anim.Now; if (!anim.Enabled) anim.Start(); }
      lastUnread = app.UnreadCount;
      using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb)) {
        using (var g = Graphics.FromImage(bmp)) {
          g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
          float d = dia * CurScale(), cx = size / 2f + ShakeDx(), cy = size / 2f - 1 * s;
          var c = new RectangleF(cx - d / 2, cy - d / 2, d, d);
          int sh = (int)Math.Round(10 * s);
          for (int i = sh; i >= 1; i--) {   // 柔和阴影
            int al = (int)Math.Round(16 * Math.Pow(1 - (float)i / sh, 2)); if (al <= 0) continue;
            using (var b = new SolidBrush(Color.FromArgb(al, 0, 0, 0))) g.FillEllipse(b, c.X - i * 0.8f, c.Y - i * 0.8f + 2.5f * s, c.Width + i * 1.6f, c.Height + i * 1.6f);
          }
          if (dropping) {   // 4px 蓝色柔光，45%↔72% 呼吸（周期 1.5 秒）
            double ph = Anim.On ? (Anim.Now - glowT0) / 1500.0 : 0.5;
            float k = (float)(0.45 + 0.27 * (0.5 - 0.5 * Math.Cos(ph * Math.PI * 2)));
            for (int i = 4; i >= 1; i--) {
              float r = i * s; int al = (int)(255 * k * (1 - (i - 1) / 4f) * 0.55f);
              using (var pen = new Pen(Color.FromArgb(al, 96, 165, 250), 1.6f * s)) g.DrawEllipse(pen, c.X - r, c.Y - r, c.Width + r * 2, c.Height + r * 2);
            }
          }
          app.T.DrawBadge(g, c, hover || dropping);
          if (dropping) using (var pen = new Pen(Color.FromArgb(235, 255, 255, 255), 2.2f * s)) g.DrawEllipse(pen, c.X + 3 * s, c.Y + 3 * s, c.Width - 6 * s, c.Height - 6 * s);
          if (rippleT0 != -1) {   // 吞入后一圈涟漪：向外扩 12px 并淡出
            double k = Anim.Clamp((Anim.Now - rippleT0) / (double)RippleMs), e = Anim.OutCubic(k);
            float r = dia / 2f + (float)(12 * s * e);
            using (var pen = new Pen(Color.FromArgb((int)(170 * (1 - k)), 96, 165, 250), 2f * s)) g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
          }
          if (app.UnreadCount > 0) {   // 只保留红色“新收到”角标
            int n = app.UnreadCount; string t = n > 99 ? "99+" : n.ToString();
            using (var f = new Font("Segoe UI", 9.5f * s, FontStyle.Bold, GraphicsUnit.Pixel)) {
              var sz = g.MeasureString(t, f);
              float bw = Math.Max(16 * s, sz.Width + 6 * s), bh = 16 * s, bx = c.Right - bw + 3 * s, by = c.Top - 2 * s;
              var st = g.Save();
              float ps = PopScale(), pcx = bx + bw / 2, pcy = by + bh / 2;
              g.TranslateTransform(pcx, pcy); g.ScaleTransform(ps, ps); g.TranslateTransform(-pcx, -pcy);
              using (var p = Native.RoundRect(bx, by, bw, bh, bh / 2)) {
                using (var fb = new SolidBrush(Color.FromArgb(239, 68, 68))) g.FillPath(fb, p);
                using (var pen = new Pen(Color.FromArgb(230, 255, 255, 255), 1.5f * s)) g.DrawPath(pen, p);
              }
              using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(t, f, Brushes.White, new RectangleF(bx, by + 0.5f * s, bw, bh), sf);
              g.Restore(st);
            }
          }
        }
        Native.PushLayered(this, bmp, (byte)(hover || dropping || app.Panel.IsOpen ? 255 : 228));
      }
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; SetHot(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; SetHot(); }
    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button == MouseButtons.Left) { down = true; dragging = false; downCursor = Cursor.Position; downLoc = Location; }
    }
    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      if (!down) return;
      var c = Cursor.Position; int dx = c.X - downCursor.X, dy = c.Y - downCursor.Y;
      if (!dragging && Math.Abs(dx) + Math.Abs(dy) > 4) { dragging = true; app.Panel.HidePanel(true); }
      if (dragging) { Location = new Point(downLoc.X + dx, downLoc.Y + dy); Render(); }
    }
    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Right) { menu.Show(Cursor.Position); return; }
      if (e.Button != MouseButtons.Left || !down) return;
      down = false;
      if (dragging) { dragging = false; Snap(); return; }
      app.TogglePanel(BallRect(), false);
      Render();
    }
    void Snap() {   // 靠近屏幕左右边时吸边
      var wa = Screen.FromPoint(new Point(Left + size / 2, Top + size / 2)).WorkingArea;
      int x = Left, y = Top, snap = (int)(28 * app.S), gap = (int)(4 * app.S) - margin;
      if (x - wa.Left < snap) x = wa.Left + gap;
      else if (wa.Right - (x + size) < snap) x = wa.Right - size - gap;
      y = Math.Max(wa.Top - margin, Math.Min(wa.Bottom - size + margin, y));
      Location = new Point(x, y); Render();
      app.Cfg.BallX = x; app.Cfg.BallY = y; app.Cfg.BallCX = x + size / 2; app.Cfg.BallCY = y + size / 2; app.Cfg.Save();
    }

    protected override void OnDragEnter(DragEventArgs e) {
      base.OnDragEnter(e);
      e.Effect = app.DroppedPaths(e.Data) != null ? DragDropEffects.Link : DragDropEffects.None;
      if (e.Effect != DragDropEffects.None) { dropping = true; SetHot(); }
    }
    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropping = false; SetHot(); }
    protected override void OnDragDrop(DragEventArgs e) {
      base.OnDragDrop(e); dropping = false; glowT0 = 0;
      var paths = app.DroppedPaths(e.Data);
      if (paths == null || paths.Length == 0) { SetHot(); return; }
      if (app.AddPaths(paths) > 0) { Gulp(); app.Panel.HighlightPaths(paths); }
      else Shake();   // 都已经固定过了
    }
  }

}
