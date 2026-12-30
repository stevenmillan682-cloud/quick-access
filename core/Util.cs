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

  // ---------------------------------------------------------------- data
  public class Pin {
    public string Path, Name, Dir; public bool Exists; public Bitmap Icon;
  }

  public static class Util {
    public static JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
    public static void WriteAtomic(string file, string text) {
      try { string tmp = file + ".tmp"; File.WriteAllText(tmp, text, new UTF8Encoding(false)); if (File.Exists(file)) File.Delete(file); File.Move(tmp, file); } catch { }
    }
    public static object ReadJson(string file) {
      try { return File.Exists(file) ? Js.DeserializeObject(File.ReadAllText(file, Encoding.UTF8)) : null; } catch { return null; }
    }
    // path 在不在这些文件夹（含子文件夹）里面
    public static bool UnderAny(string path, List<string> dirs) {
      if (string.IsNullOrEmpty(path) || dirs == null) return false;
      foreach (var d in dirs) { if (string.IsNullOrEmpty(d)) continue; if (path.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true; }
      return false;
    }
    public static bool Contains(string hay, string needle) { return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0; }
    public static bool Match(string q, params string[] fields) {
      if (string.IsNullOrEmpty(q)) return true;
      foreach (var term in q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) {
        bool hit = false;
        foreach (var f in fields) if (Contains(f, term)) { hit = true; break; }
        if (!hit) return false;
      }
      return true;
    }
    public static string Rel(DateTime t) {
      var now = DateTime.Now; var d = now - t;
      if (d.TotalMinutes < 1) return "刚刚";
      if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " 分钟前";
      if (t.Date == now.Date) return t.ToString("HH:mm");
      if (t.Date == now.Date.AddDays(-1)) return "昨天 " + t.ToString("HH:mm");
      if (d.TotalDays < 7) return "周" + "日一二三四五六"[(int)t.DayOfWeek] + " " + t.ToString("HH:mm");
      if (t.Year == now.Year) return t.ToString("M月d日");
      return t.ToString("yyyy/M/d");
    }
    public static string Group(DateTime t) {
      var now = DateTime.Now; var d = now - t;
      if (d.TotalHours < 3) return "最近 3 小时";
      if (t.Date == now.Date) return "今天早些时候";
      if (t.Date == now.Date.AddDays(-1)) return "昨天";
      if (d.TotalDays < 7) return "最近一周";
      if (d.TotalDays < 30) return "最近一个月";
      return "更早";
    }
    public static bool IsDir(string p) { try { return !string.IsNullOrEmpty(p) && Directory.Exists(p); } catch { return false; } }
    public static bool IsFile(string p) { try { return !string.IsNullOrEmpty(p) && File.Exists(p); } catch { return false; } }
    public static long L(object o) { try { return Convert.ToInt64(o); } catch { return 0; } }
    public static List<string> Strs(object o) {
      var r = new List<string>(); var a = o as object[]; if (a == null) return r;
      foreach (var x in a) { var s = x as string; if (!string.IsNullOrEmpty(s)) r.Add(s); }
      return r;
    }
    public static string Downloads() {
      try {
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders")) {
          var v = k == null ? null : k.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") as string;
          if (!string.IsNullOrEmpty(v)) return Environment.ExpandEnvironmentVariables(v);
        }
      } catch { }
      return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
    public static string Unique(string path) {
      if (!Directory.Exists(path) && !File.Exists(path)) return path;
      for (int i = 2; ; i++) { string p = path + " (" + i + ")"; if (!Directory.Exists(p) && !File.Exists(p)) return p; }
    }
    // 专利文献号：CN100000000A、US2019123456A1、JPH1182335A、EP3123456B1 …
    public static readonly Regex PubRx = new Regex(@"(?i)(?<![A-Z0-9])(CN|US|EP|JP|WO|KR|DE|TW|GB|FR)[A-Z]?\d{5,}[A-Z]?\d?(?![A-Z0-9])");
    public static readonly Regex DateRx = new Regex(@"(?<!\d)(19|20)\d{2}[.\-_]?\d{2}[.\-_]?\d{2}(?!\d)");
  }

}
