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

  // ---------------------------------------------------------------- 项目（案件）文件夹
  public class CaseInfo { public string Key, Folder, Num, Title, Label; public List<string> PubNos = new List<string>(); public List<string> Words = new List<string>(); }
  public class DocInfo { public string Path, Name; public DateTime Time; }

  public static class Cases {
    public static List<string> Roots = new List<string>();
    public static bool Patent;
    static Dictionary<string, CaseInfo> cache = new Dictionary<string, CaseInfo>(StringComparer.OrdinalIgnoreCase);
    static Dictionary<string, KeyValuePair<DateTime, List<DocInfo>>> docCache = new Dictionary<string, KeyValuePair<DateTime, List<DocInfo>>>(StringComparer.OrdinalIgnoreCase);
    static readonly Regex VerRx = new Regex(@"(?i)[\s_\-]*v\d+(\.\d+)?(?=$|[\s_\-（(])|[\s_\-]*[（(]\d+[)）]$");

    public static void Configure(List<string> roots, bool patent) {
      Roots = new List<string>(); foreach (var r in roots) if (!string.IsNullOrEmpty(r)) Roots.Add(r.TrimEnd('\\'));
      lock (L) { Patent = patent; cache.Clear(); docCache.Clear(); }
    }

    static readonly object L = new object();
    public static CaseInfo Make(string folderPath) { lock (L) return MakeLocked(folderPath); }
    static CaseInfo MakeLocked(string folderPath) {
      CaseInfo c;
      if (cache.TryGetValue(folderPath, out c)) return c;
      c = new CaseInfo(); c.Key = folderPath; c.Folder = System.IO.Path.GetFileName(folderPath);
      foreach (Match pm in Util.PubRx.Matches(c.Folder)) c.PubNos.Add(pm.Value.ToUpperInvariant());
      var m = Regex.Match(c.Folder, @"^(\d{2,4})(?!\d)[\s_\-.、]*(.*)$");
      string rest = c.Folder;
      if (m.Success) { c.Num = m.Groups[1].Value; rest = m.Groups[2].Value; } else c.Num = "";
      string t = Util.DateRx.Replace(rest, " ");
      if (Patent) t = Util.PubRx.Replace(t, " ");
      var parts = new List<string>();
      foreach (var p in Regex.Split(t, @"[\s_\-]+")) if (p.Length > 0) parts.Add(p);
      c.Title = parts.Count > 0 ? string.Join(" ", parts.ToArray()) : (rest.Length > 0 ? rest : c.Folder);
      foreach (var p in parts) if (p.Length >= 2 && !Util.PubRx.IsMatch(p) && !Regex.IsMatch(p, @"^\d+$")) c.Words.Add(p);
      string shortT = c.Title.Length > 10 ? c.Title.Substring(0, 10) + "…" : c.Title;
      c.Label = c.Num.Length > 0 ? c.Num + " " + shortT : shortT;
      cache[folderPath] = c; return c;
    }

    public static CaseInfo Of(string path) {
      if (string.IsNullOrEmpty(path)) return null;
      foreach (var r in Roots) {
        string root = r + "\\";
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
        string rest = path.Substring(root.Length); int i = rest.IndexOf('\\');
        string folder = i < 0 ? rest : rest.Substring(0, i);
        if (folder.Length == 0) return null;
        return Make(root + folder);
      }
      return null;
    }
    public static string RelDir(CaseInfo c, string path) {
      if (string.Equals(path.TrimEnd('\\'), c.Key, StringComparison.OrdinalIgnoreCase)) return null;
      string dir = System.IO.Path.GetDirectoryName(path) ?? "";
      if (dir.Length <= c.Key.Length) return "";
      return dir.Substring(c.Key.Length).TrimStart('\\').Replace("\\", " › ");
    }
    public static List<CaseInfo> Active() {
      var list = new List<CaseInfo>();
      foreach (var root in Roots) {
        try { foreach (var d in Directory.GetDirectories(root)) { var n = System.IO.Path.GetFileName(d); if (!n.StartsWith(".") && !n.StartsWith("_")) list.Add(Make(d)); } } catch { }
      }
      return list;
    }
    // 收到的文件可能属于哪个项目：文献号对上最准，其次是项目名里的词
    public static CaseInfo Guess(string text, out string why) {
      why = null; CaseInfo best = null; int bestScore = 0;
      if (string.IsNullOrEmpty(text)) return null;
      var pubs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (Match pm in Util.PubRx.Matches(text)) pubs.Add(pm.Value.ToUpperInvariant());
      foreach (var c in Active()) {
        foreach (var p in c.PubNos) if (pubs.Contains(p) && 1000 > bestScore) { best = c; bestScore = 1000; why = p; }
        foreach (var w in c.Words) if (w.Length * 10 > bestScore && Util.Contains(text, w)) { best = c; bestScore = w.Length * 10; why = w; }
        if (c.Num.Length >= 3 && 30 > bestScore && Regex.IsMatch(text, @"(?<!\d)" + c.Num + @"(?!\d)[\s_\-]")) { best = c; bestScore = 30; why = c.Num; }
      }
      return best;
    }

    public static List<DocInfo> LatestDocs(CaseInfo c) {
      KeyValuePair<DateTime, List<DocInfo>> hit;
      if (docCache.TryGetValue(c.Key, out hit) && (DateTime.Now - hit.Key).TotalSeconds < 60) return hit.Value;
      var groups = new Dictionary<string, DocInfo>(StringComparer.OrdinalIgnoreCase);
      int budget = 4000;
      Scan(c.Key, 0, groups, ref budget);
      var list = new List<DocInfo>(groups.Values);
      list.Sort((a, b) => b.Time.CompareTo(a.Time));
      if (list.Count > 6) list.RemoveRange(6, list.Count - 6);
      docCache[c.Key] = new KeyValuePair<DateTime, List<DocInfo>>(DateTime.Now, list);
      return list;
    }
    static readonly string[] DocExt = { ".docx", ".doc", ".xlsx", ".xls", ".pptx", ".md", ".pdf" };
    static void Scan(string dir, int depth, Dictionary<string, DocInfo> groups, ref int budget) {
      if (depth > 4 || budget <= 0) return;
      string[] files, dirs;
      try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); } catch { return; }
      foreach (var f in files) {
        if (--budget <= 0) return;
        string name = System.IO.Path.GetFileName(f);
        if (name.StartsWith("~$") || name.StartsWith(".")) continue;
        string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
        if (Array.IndexOf(DocExt, ext) < 0) continue;
        DateTime t; try { t = File.GetLastWriteTime(f); } catch { continue; }
        string key = VerRx.Replace(System.IO.Path.GetFileNameWithoutExtension(f), "") + ext;
        DocInfo cur;
        if (!groups.TryGetValue(key, out cur) || t > cur.Time) { var d = new DocInfo(); d.Path = f; d.Name = name; d.Time = t; groups[key] = d; }
      }
      foreach (var d in dirs) {
        string n = System.IO.Path.GetFileName(d);
        if (n.StartsWith(".") || n.Equals("_temp", StringComparison.OrdinalIgnoreCase) || n.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) continue;
        Scan(d, depth + 1, groups, ref budget);
      }
    }
  }

}
