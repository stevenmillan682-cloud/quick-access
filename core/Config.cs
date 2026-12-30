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

  // ---------------------------------------------------------------- 设置
  public class SourceDef { public string Id, Name, Path; public bool Recursive, Custom; }

  public class Config {
    public string Dir;
    public List<string> Paths = new List<string>();
    public string Mode = "ball", Tab = "pins", Noun = "案件", Preset = "generic";
    public List<string> Roots = new List<string>();
    public List<SourceDef> CustomSources = new List<SourceDef>();
    public HashSet<string> DisabledSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public List<string> Types = new List<string> { "pdf", "archive" };
    public List<string> Keywords = new List<string> { "合同", "报价", "方案", "报告" };
    public Dictionary<string, bool> ModuleOn = new Dictionary<string, bool>();   // 模块开关（没写的按模块默认值）
    public Dictionary<string, Dictionary<string, string>> ModuleData = new Dictionary<string, Dictionary<string, string>>();   // 各模块自己的设置
    public long LastSeen;
    public HashSet<string> RecvHidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public int BallX = int.MinValue, BallY = int.MinValue, BallCX = int.MinValue, BallCY = int.MinValue;
    public bool PanelPinned;
    public bool FirstRun;
    string PinsFile { get { return System.IO.Path.Combine(Dir, "pins.json"); } }
    string SetFile { get { return System.IO.Path.Combine(Dir, "settings.json"); } }

    public Config(string dir) { Dir = dir; }

    public void Load() {
      object o = Util.ReadJson(PinsFile);
      var arr = o as object[]; if (arr == null && o != null) arr = new object[] { o };
      if (arr != null) foreach (var it in arr) {
        var d = it as Dictionary<string, object>; object p;
        if (d != null && d.TryGetValue("path", out p) && p is string && ((string)p).Length > 0) Paths.Add((string)p);
        else if (it is string) Paths.Add((string)it);
      }
      var s = Util.ReadJson(SetFile) as Dictionary<string, object>;
      if (s == null) { FirstRun = true; return; }
      object v;
      if (s.TryGetValue("mode", out v) && v is string) Mode = (string)v == "bar" ? "bar" : "ball";
      if (s.TryGetValue("tab", out v) && v is string) Tab = (string)v;
      if (s.TryGetValue("noun", out v) && v is string && ((string)v).Trim().Length > 0) Noun = ((string)v).Trim();
      if (s.TryGetValue("preset", out v) && v is string) Preset = (string)v == "patent" ? "patent" : "generic";
      if (s.TryGetValue("roots", out v)) Roots = Util.Strs(v);
      else if (s.TryGetValue("workRoot", out v) && v is string) {   // 老版本设置兼容
        Roots.Add(System.IO.Path.Combine((string)v, "Projects")); Preset = "generic";
      }
      if (s.TryGetValue("types", out v)) Types = Util.Strs(v);
      if (s.TryGetValue("keywords", out v)) Keywords = Util.Strs(v);
      if (s.TryGetValue("modules", out v) && v is Dictionary<string, object>) {
        foreach (var kv in (Dictionary<string, object>)v) if (kv.Value is bool) ModuleOn[kv.Key] = (bool)kv.Value;
      } else {   // 老版本的两个开关 → 模块开关
        if (s.TryGetValue("pubNo", out v) && v is bool && !(bool)v) ModuleOn["pubno"] = false;
        if (s.TryGetValue("card", out v) && v is bool && !(bool)v) ModuleOn["card"] = false;
      }
      if (s.TryGetValue("moduleData", out v) && v is Dictionary<string, object>) {
        foreach (var kv in (Dictionary<string, object>)v) {
          var dd = kv.Value as Dictionary<string, object>; if (dd == null) continue;
          var m = new Dictionary<string, string>(); foreach (var x in dd) if (x.Value != null) m[x.Key] = x.Value.ToString();
          ModuleData[kv.Key] = m;
        }
      }
      if (s.TryGetValue("lastSeen", out v)) LastSeen = Util.L(v);
      if (s.TryGetValue("disabledSources", out v)) foreach (var x in Util.Strs(v)) DisabledSources.Add(x);
      if (s.TryGetValue("recvHidden", out v)) foreach (var x in Util.Strs(v)) RecvHidden.Add(x);
      if (s.TryGetValue("customSources", out v) && v is object[]) foreach (var x in (object[])v) {
        var d = x as Dictionary<string, object>; object p, r;
        if (d == null || !d.TryGetValue("path", out p) || !(p is string)) continue;
        var sd = new SourceDef(); sd.Path = (string)p; sd.Custom = true; sd.Id = "custom:" + sd.Path.ToLowerInvariant();
        sd.Recursive = d.TryGetValue("recursive", out r) && r is bool && (bool)r;
        object n; sd.Name = d.TryGetValue("name", out n) && n is string ? (string)n : System.IO.Path.GetFileName(sd.Path.TrimEnd('\\'));
        if (string.IsNullOrEmpty(sd.Name)) sd.Name = sd.Path.TrimEnd('\\');
        CustomSources.Add(sd);
      }
      if (s.TryGetValue("ballX", out v) && v is int) BallX = (int)v;
      if (s.TryGetValue("ballY", out v) && v is int) BallY = (int)v;
      if (s.TryGetValue("ballCX", out v) && v is int) BallCX = (int)v;
      if (s.TryGetValue("ballCY", out v) && v is int) BallCY = (int)v;
      if (s.TryGetValue("panelPinned", out v) && v is bool) PanelPinned = (bool)v;
      if (string.IsNullOrEmpty(Tab)) Tab = "pins";   // 栏目由模块决定，没开的栏面板会退回「固定」
    }
    public string GetData(string module, string key, string def) {
      Dictionary<string, string> m; string v;
      return ModuleData.TryGetValue(module, out m) && m.TryGetValue(key, out v) ? v : def;
    }
    public void SetData(string module, string key, string value) {
      Dictionary<string, string> m;
      if (!ModuleData.TryGetValue(module, out m)) { m = new Dictionary<string, string>(); ModuleData[module] = m; }
      m[key] = value;
    }
    public void SavePins() {
      var list = new List<Dictionary<string, string>>();
      foreach (var p in Paths) { var d = new Dictionary<string, string>(); d["path"] = p; list.Add(d); }
      Util.WriteAtomic(PinsFile, Util.Js.Serialize(list));
    }
    public void Save() {
      var d = new Dictionary<string, object>();
      d["mode"] = Mode; d["tab"] = Tab; d["noun"] = Noun; d["preset"] = Preset; d["roots"] = Roots;
      d["types"] = Types; d["keywords"] = Keywords; d["lastSeen"] = LastSeen;
      d["disabledSources"] = new List<string>(DisabledSources); d["recvHidden"] = new List<string>(RecvHidden);
      var cs = new List<Dictionary<string, object>>();
      foreach (var c in CustomSources) { var x = new Dictionary<string, object>(); x["path"] = c.Path; x["name"] = c.Name; x["recursive"] = c.Recursive; cs.Add(x); }
      d["customSources"] = cs; d["ballX"] = BallX; d["ballY"] = BallY;
      d["modules"] = ModuleOn; d["moduleData"] = ModuleData;
      d["ballCX"] = BallCX; d["ballCY"] = BallCY; d["panelPinned"] = PanelPinned;
      Util.WriteAtomic(SetFile, Util.Js.Serialize(d));
    }
  }

}
