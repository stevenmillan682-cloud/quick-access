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

  // ---------------------------------------------------------------- theme
  public class Theme {
    public bool Dark, TaskbarDark;
    public Color Bg, Fg, Sub, Faint, Hover, Sel, Line, Accent, AccentB, Btn;
    public string IconFamily;   // Win11: Segoe Fluent Icons；Win10: Segoe MDL2 Assets；都没有就用文字符号

    static int Reg(string name, int def) {
      try {
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) {
          if (k == null) return def; object v = k.GetValue(name); return v is int ? (int)v : def;
        }
      } catch { return def; }
    }
    public static Theme Detect() {
      var t = new Theme();
      t.Dark = Reg("AppsUseLightTheme", 1) == 0;
      t.TaskbarDark = Reg("SystemUsesLightTheme", 1) == 0;
      t.Accent = Color.FromArgb(37, 99, 235); t.AccentB = Color.FromArgb(29, 78, 216);   // 与图标同一钴蓝
      if (t.Dark) {
        t.Bg = Color.FromArgb(32, 33, 37); t.Fg = Color.FromArgb(236, 237, 240); t.Sub = Color.FromArgb(150, 154, 163);
        t.Faint = Color.FromArgb(132, 138, 150); t.Hover = Color.FromArgb(44, 46, 52); t.Sel = Color.FromArgb(37, 52, 84);
        t.Line = Color.FromArgb(52, 54, 60); t.Btn = Color.FromArgb(52, 55, 62);
      } else {
        t.Bg = Color.FromArgb(252, 252, 253); t.Fg = Color.FromArgb(24, 25, 28); t.Sub = Color.FromArgb(110, 114, 122);
        t.Faint = Color.FromArgb(123, 130, 144); t.Hover = Color.FromArgb(240, 242, 246); t.Sel = Color.FromArgb(225, 235, 254);
        t.Line = Color.FromArgb(232, 234, 238); t.Btn = Color.FromArgb(236, 238, 242);
      }
      try {
        using (var fc = new System.Drawing.Text.InstalledFontCollection())
          foreach (var f in fc.Families) {
            if (f.Name == "Segoe Fluent Icons") { t.IconFamily = f.Name; break; }
            if (f.Name == "Segoe MDL2 Assets") t.IconFamily = f.Name;
          }
      } catch { }
      return t;
    }

    // 钴蓝圆 + 两张折角文件叠放（后页半透明）+ 弧形“快速打开”箭头：悬浮球、任务栏按钮、面板、托盘共用
    // 几何取自 设计评审\icon-v2-arrow.svg（24 网格）；半透明后页用“白混底色”的实色渐变画
    public void DrawBadge(Graphics g, RectangleF c, bool bright) {
      Color a = Color.FromArgb(37, 99, 235), b = Color.FromArgb(29, 78, 216);
      if (bright) { a = Lighten(a, 0.12f); b = Lighten(b, 0.12f); }
      var st = g.Save();
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float u = c.Width / 23f;
      g.TranslateTransform(c.X + c.Width / 2f, c.Y + c.Height / 2f);
      g.ScaleTransform(u, u);
      g.TranslateTransform(-12f, -12f);                    // 按 SVG 坐标画，圆心 (12,12)、半径 11.5
      var grad = new RectangleF(0, 0, 24, 24);
      using (var lg = new LinearGradientBrush(grad, a, b, 45f)) g.FillEllipse(lg, 0.5f, 0.5f, 23f, 23f);
      using (var rim = new Pen(Color.FromArgb(36, 255, 255, 255), 0.6f)) g.DrawEllipse(rim, 0.85f, 0.85f, 22.3f, 22.3f);
      g.TranslateTransform(12f, 12f); g.ScaleTransform(1.1f, 1.1f); g.TranslateTransform(-12.2f, -11.85f);   // 文件放大 10% 并居中
      using (var back = new LinearGradientBrush(grad, Mix(a, Color.White, 0.46f), Mix(b, Color.White, 0.46f), 45f))
      using (var p = DocPath(9.1f, 5.1f)) g.FillPath(back, p);
      using (var p = DocPath(5.9f, 7.0f)) g.FillPath(Brushes.White, p);
      using (var fold = new GraphicsPath()) {   // 折角
        float x = 12.5f, y = 7.0f;
        fold.AddLine(x, y, x, y + 2.15f);
        fold.AddArc(x, y + 2.15f - 0.65f, 1.3f, 1.3f, 180, -90);
        fold.AddLine(x + 0.65f, y + 2.8f, x + 2.8f, y + 2.8f);
        fold.CloseFigure();
        using (var fb = new SolidBrush(Mix(Color.White, Color.FromArgb(29, 78, 216), 0.28f))) g.FillPath(fb, fold);
      }
      using (var ar = new GraphicsPath()) {   // 弧形箭头
        ar.AddBezier(7.85f, 16.70f, 7.85f, 13.95f, 9.25f, 12.70f, 11.05f, 12.62f);
        ar.AddLine(11.05f, 12.62f, 11.05f, 11.50f);
        ar.AddBezier(11.05f, 11.50f, 11.05f, 11.12f, 11.48f, 10.92f, 11.77f, 11.16f);
        ar.AddLine(11.77f, 11.16f, 13.68f, 12.86f);
        ar.AddBezier(13.68f, 12.86f, 13.90f, 13.06f, 13.90f, 13.40f, 13.68f, 13.60f);
        ar.AddLine(13.68f, 13.60f, 11.77f, 15.30f);
        ar.AddBezier(11.77f, 15.30f, 11.48f, 15.54f, 11.05f, 15.34f, 11.05f, 14.96f);
        ar.AddLine(11.05f, 14.96f, 11.05f, 13.92f);
        ar.AddBezier(11.05f, 13.92f, 9.78f, 13.98f, 8.85f, 14.90f, 8.38f, 16.74f);
        ar.AddBezier(8.38f, 16.74f, 8.30f, 17.04f, 7.85f, 17.00f, 7.85f, 16.70f);
        ar.CloseFigure();
        using (var ab = new SolidBrush(Color.FromArgb(30, 84, 220))) g.FillPath(ab, ar);
      }
      g.Restore(st);
    }
    // 一张折角文件：宽 9.4、高 11.6、右上折角 2.8、其余三角圆角 1.4
    static GraphicsPath DocPath(float x, float y) {
      float w = 9.4f, h = 11.6f, f = 2.8f, r = 1.4f, d = r * 2;
      var p = new GraphicsPath();
      p.AddLine(x + r, y, x + w - f, y);
      p.AddLine(x + w - f, y, x + w, y + f);
      p.AddLine(x + w, y + f, x + w, y + h - r);
      p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
      p.AddArc(x, y + h - d, d, d, 90, 90);
      p.AddArc(x, y, d, d, 180, 90);
      p.CloseFigure();
      return p;
    }
    public static Color Mix(Color x, Color y, float k) {
      return Color.FromArgb((int)(x.R + (y.R - x.R) * k), (int)(x.G + (y.G - x.G) * k), (int)(x.B + (y.B - x.B) * k));
    }
    public static Color Lighten(Color c, float k) {
      return Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * k), (int)(c.G + (255 - c.G) * k), (int)(c.B + (255 - c.B) * k));
    }
  }

}
