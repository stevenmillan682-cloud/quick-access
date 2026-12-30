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

  // ---------------------------------------------------------------- 动效
  // 系统“在 Windows 中显示动画”关掉时一律不播；计时器只在播放时跑
  public static class Anim {
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, ref int value, int flags);
    static int checkedAt = int.MinValue; static bool on = true;
    public static bool On {
      get {
        int now = Environment.TickCount;
        if (checkedAt == int.MinValue || now - checkedAt > 5000) {
          int v = 1; try { SystemParametersInfo(0x1042, 0, ref v, 0); } catch { }
          on = v != 0; checkedAt = now;
        }
        return on;
      }
    }
    public static int Now { get { return Environment.TickCount; } }
    public static double OutCubic(double t) { t = Clamp(t); return 1 - Math.Pow(1 - t, 3); }
    public static double InCubic(double t) { t = Clamp(t); return t * t * t; }
    public static double OutExpo(double t) { t = Clamp(t); return t >= 1 ? 1 : 1 - Math.Pow(2, -10 * t); }   // ≈ cubic-bezier(0.16,1,0.3,1)
    public static double Clamp(double t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
    public static float Lerp(float a, float b, double k) { return (float)(a + (b - a) * k); }
  }

}
