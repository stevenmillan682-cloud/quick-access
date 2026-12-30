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

  // ---------------------------------------------------------------- 最近使用
  public class HistItem { public string Path; public long T; public bool Hidden; }

  // Windows「最近使用」只留两周左右；这里每 10 分钟抄一份底存进 recent-history.json，保留半年
  public class History {
    string file;
    public Dictionary<string, HistItem> Items = new Dictionary<string, HistItem>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, KeyValuePair<long, string>> lnkCache = new Dictionary<string, KeyValuePair<long, string>>(StringComparer.OrdinalIgnoreCase);
    Type shellType; object shell;
    const int KeepDays = 180;
    public readonly object Sync = new object();
    public List<HistItem> Copy() { lock (Sync) return new List<HistItem>(Items.Values); }

    public History(string dir) { file = System.IO.Path.Combine(dir, "recent-history.json"); Load(); }

    void Load() {
      var arr = Util.ReadJson(file) as object[]; if (arr == null) return;
      foreach (var o in arr) {
        var d = o as Dictionary<string, object>; if (d == null) continue;
        object p, t, h; if (!d.TryGetValue("path", out p) || !(p is string)) continue;
        var it = new HistItem(); it.Path = (string)p;
        if (d.TryGetValue("t", out t)) it.T = Util.L(t);
        if (d.TryGetValue("hidden", out h) && h is bool) it.Hidden = (bool)h;
        Items[it.Path] = it;
      }
    }
    void Save() {
      var list = new List<Dictionary<string, object>>();
      foreach (var it in Items.Values) { var d = new Dictionary<string, object>(); d["path"] = it.Path; d["t"] = it.T; if (it.Hidden) d["hidden"] = true; list.Add(d); }
      Util.WriteAtomic(file, Util.Js.Serialize(list));
    }
    bool TouchNoSave(string path, DateTime local) {
      if (string.IsNullOrEmpty(path)) return false;
      path = path.TrimEnd('\\'); if (path.Length == 2 && path[1] == ':') path += "\\";
      long t = local.ToUniversalTime().Ticks; HistItem it;
      if (Items.TryGetValue(path, out it)) { if (t <= it.T) return false; it.T = t; return true; }
      it = new HistItem(); it.Path = path; it.T = t; Items[path] = it; return true;
    }
    public void Touch(string path) { lock (Sync) if (TouchNoSave(path, DateTime.Now)) Save(); }
    public void Hide(string path) { lock (Sync) { HistItem it; if (Items.TryGetValue(path, out it)) { it.Hidden = true; Save(); } } }
    public void Snapshot() { lock (Sync) SnapshotLocked(); }
    void SnapshotLocked() {
      bool changed = false;
      try {
        string recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        foreach (var lnk in Directory.GetFiles(recent, "*.lnk")) {
          DateTime mt; try { mt = File.GetLastWriteTime(lnk); } catch { continue; }
          KeyValuePair<long, string> c; string target;
          if (lnkCache.TryGetValue(lnk, out c) && c.Key == mt.Ticks) target = c.Value;
          else { target = Shell.LinkTarget(ref shellType, ref shell, lnk); lnkCache[lnk] = new KeyValuePair<long, string>(mt.Ticks, target); }
          if (TouchNoSave(target, mt)) changed = true;
        }
      } catch { }
      long cutoff = DateTime.UtcNow.AddDays(-KeepDays).Ticks;
      var old = new List<string>();
      foreach (var it in Items.Values) if (it.T < cutoff) old.Add(it.Path);
      foreach (var k in old) { Items.Remove(k); changed = true; }
      if (changed) Save();
    }
  }

  // WScript.Shell：读快捷方式目标 / 建快捷方式（开机启动）
  public static class Shell {
    public static string LinkTarget(ref Type t, ref object sh, string lnk) {
      try {
        if (sh == null) { t = Type.GetTypeFromProgID("WScript.Shell"); sh = Activator.CreateInstance(t); }
        object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
        object tp = sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null);
        Marshal.ReleaseComObject(sc);
        return tp as string;
      } catch { return null; }
    }
    public static void MakeLink(string lnk, string target, string workDir) {
      var t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
      object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
      var st = sc.GetType();
      st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
      st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
      st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
      Marshal.ReleaseComObject(sc);
    }
    public static string StartupLink { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "快速访问.lnk"); } }
  }

}
