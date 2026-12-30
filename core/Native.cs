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

  // ---------------------------------------------------------------- Win32
  public static class Native {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetParent(IntPtr h, IntPtr parent);
    [DllImport("user32.dll", EntryPoint = "GetWindowLong")] public static extern int GetWindowStyle(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLong")] public static extern int SetWindowStyle(IntPtr h, int index, int value);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    static int myPid = Process.GetCurrentProcess().Id;
    // 前台窗口是不是本程序的（对话框、消息框、菜单都算）
    public static bool ForegroundIsOurs() {
      IntPtr h = GetForegroundWindow(); if (h == IntPtr.Zero) return false;
      int pid; GetWindowThreadProcessId(h, out pid); return pid == myPid;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO {
      public IntPtr hIcon; public int iIcon; public uint attr;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string p, uint a, ref SHFILEINFO i, uint s, uint f);

    public static Bitmap FileIcon(string path) {
      var i = new SHFILEINFO();
      if (SHGetFileInfo(path, 0, ref i, (uint)Marshal.SizeOf(i), 0x100) == IntPtr.Zero || i.hIcon == IntPtr.Zero) return null;
      try { return Icon.FromHandle(i.hIcon).ToBitmap(); } finally { DestroyIcon(i.hIcon); }
    }

    // ---- per-pixel alpha windows
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; public PT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] struct SZ { public int W, H; public SZ(int w, int h) { W = w; H = h; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref SZ size, IntPtr src, ref PT srcPos, int key, ref BLEND b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    public static void PushLayered(Form f, Bitmap bmp, byte alpha) {
      if (!f.IsHandleCreated) return;
      IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
      IntPtr hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
      var size = new SZ(bmp.Width, bmp.Height); var src = new PT(0, 0); var pos = new PT(f.Left, f.Top);
      var bl = new BLEND { Op = 0, Flags = 0, Alpha = alpha, Format = 1 };
      UpdateLayeredWindow(f.Handle, screen, ref pos, ref size, mem, ref src, 0, ref bl, 2);
      SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
    }

    public static GraphicsPath RoundRect(float x, float y, float w, float h, float r) {
      var p = new GraphicsPath(); r = Math.Max(0.5f, Math.Min(r, Math.Min(w, h) / 2f));
      float d = r * 2;
      p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
      p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
      p.CloseFigure(); return p;
    }

    // 任务栏是半透明的：取按钮左侧一小段的主色当底色，才看不出方框（与 AI CLI 看板同法）
    public static Color SampleColor(IntPtr tb, int x0, int x1) {
      RECT tr;
      if (tb == IntPtr.Zero || !GetWindowRect(tb, out tr)) return Color.FromArgb(240, 240, 240);
      int w = Math.Max(1, x1 - x0);
      try {
        using (var bmp = new Bitmap(w, 1)) {
          using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(x0, tr.T + 2, 0, 0, new Size(w, 1));
          var count = new Dictionary<int, int>(); int best = Color.FromArgb(240, 240, 240).ToArgb(), bestN = 0;
          for (int i = 0; i < w; i++) { int c = bmp.GetPixel(i, 0).ToArgb(), n; count.TryGetValue(c, out n); count[c] = ++n; if (n > bestN) { bestN = n; best = c; } }
          return Color.FromArgb(255, Color.FromArgb(best));
        }
      } catch { return Color.FromArgb(240, 240, 240); }
    }
  }

}
