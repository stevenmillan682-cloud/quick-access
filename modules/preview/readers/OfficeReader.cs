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
using System.Xml;

namespace QuickAccess {

  // ---------------------------------------------------------------- Word / Excel / PPT（docx、xlsx、pptx 本身是 zip + XML，只取文字，不排版）
  public class OfficePreviewer : IPreviewer {
    public int Priority { get { return 100; } }
    public bool Can(string path, string ext, bool isDir) { return !isDir && (ext == ".docx" || ext == ".xlsx" || ext == ".pptx" || ext == ".docm" || ext == ".xlsm" || ext == ".pptm"); }

    public PreviewDoc Open(string path) {
      string ext = Path.GetExtension(path).ToLowerInvariant();
      var d = new PreviewDoc();
      using (var z = ZipFile.OpenRead(path)) {
        if (ext.StartsWith(".doc")) Word(z, d);
        else if (ext.StartsWith(".xls")) Excel(z, d);
        else Ppt(z, d);
      }
      if (d.Paras.Count == 0) d.Paras.Add("（没有文字内容）");
      d.Info = PreviewDoc.Size(new FileInfo(path).Length) + " · " + d.Info + (d.Truncated ? " · 只显示前面一部分" : "");
      return d;
    }

    const int MaxParas = 1500, MaxChars = 120000;
    static XmlReader Xml(ZipArchiveEntry e) { return XmlReader.Create(e.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = false }); }
    static bool IsText(XmlReader r) { return r.NodeType == XmlNodeType.Text || r.NodeType == XmlNodeType.CDATA || r.NodeType == XmlNodeType.SignificantWhitespace || r.NodeType == XmlNodeType.Whitespace; }
    static bool Full(PreviewDoc d, int chars) { if (d.Paras.Count >= MaxParas || chars >= MaxChars) { d.Truncated = true; return true; } return false; }

    // Word：每个 <w:p> 一段；标题样式（Heading1 / 中文版的 1、2… / Title）加粗
    static void Word(ZipArchive z, PreviewDoc d) {
      var e = z.GetEntry("word/document.xml"); if (e == null) return;
      var sb = new StringBuilder(); bool head = false, inT = false, inR = false; int chars = 0, paras = 0;
      using (var r = Xml(e)) {
        while (r.Read()) {
          if (inT && IsText(r)) sb.Append(r.Value);
          else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "t") inT = false;
          else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "r") inR = false;
          else if (r.NodeType == XmlNodeType.Element) {
            switch (r.LocalName) {
              case "r": inR = !r.IsEmptyElement; break;
              case "p": sb.Length = 0; head = false; break;
              case "pStyle": { string v = r.GetAttribute("val", r.NamespaceURI) ?? ""; if (Regex.IsMatch(v, @"^(\d|Heading\d?|heading\d?|Title|标题\s*\d?)$")) head = true; break; }
              case "t": inT = !r.IsEmptyElement; break;
              case "tab": if (inR) sb.Append("    "); break;          // 段落格式里的 <w:tab> 是制表位定义，不算
              case "br": case "cr": if (inR) sb.Append('\n'); break;
            }
          } else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "p") {
            paras++;
            string t = sb.ToString();
            d.Paras.Add(head && t.Length > 0 ? PreviewDoc.Bold + t : t);
            chars += t.Length; if (Full(d, chars)) break;
          }
        }
      }
      // 连续空段落只留一个
      for (int i = d.Paras.Count - 1; i > 0; i--) if (d.Paras[i].Length == 0 && d.Paras[i - 1].Length == 0) d.Paras.RemoveAt(i);
      d.Info = paras + " 段";
    }

    // Excel：第一个工作表的前 100 行
    static void Excel(ZipArchive z, PreviewDoc d) {
      var shared = new List<string>();
      var se = z.GetEntry("xl/sharedStrings.xml");
      if (se != null) using (var r = Xml(se)) {
        var sb = new StringBuilder(); bool inSi = false, inT = false;
        while (r.Read()) {
          if (inT && IsText(r)) sb.Append(r.Value);
          else if (r.NodeType == XmlNodeType.Element && r.LocalName == "si") { inSi = true; sb.Length = 0; if (r.IsEmptyElement) { shared.Add(""); inSi = false; } }
          else if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && inSi) inT = !r.IsEmptyElement;
          else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "t") inT = false;
          else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "si") { shared.Add(sb.ToString()); inSi = false; }
        }
      }
      string sheetName = null, sheetPath = FirstSheet(z, out sheetName);
      var we = sheetPath == null ? null : z.GetEntry(sheetPath);
      if (we == null) return;
      int rows = 0;
      using (var r = Xml(we)) {
        List<string> cells = null; string type = null; int col = 0; bool more = false, inV = false; var vb = new StringBuilder();
        while (r.Read()) {
          if (inV && IsText(r)) vb.Append(r.Value);
          else if (r.NodeType == XmlNodeType.Element) {
            if (r.LocalName == "row") { if (rows >= 100) { more = true; break; } cells = new List<string>(); }
            else if (r.LocalName == "c" && cells != null) { type = r.GetAttribute("t"); col = Col(r.GetAttribute("r"), cells.Count); }
            else if ((r.LocalName == "v" || r.LocalName == "t") && cells != null && !r.IsEmptyElement) { inV = true; vb.Length = 0; }
          } else if (r.NodeType == XmlNodeType.EndElement && (r.LocalName == "v" || r.LocalName == "t") && inV) {
            inV = false; string v = vb.ToString(); int si;
            if (type == "s" && int.TryParse(v, out si) && si >= 0 && si < shared.Count) v = shared[si];
            if (col < 40) { while (cells.Count < col) cells.Add(""); if (cells.Count == col) cells.Add(v); else cells[col] += v; }
          } else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "row" && cells != null) {
            cells.RemoveAll(x => x.Trim().Length == 0);   // 只显示有内容的单元格（合并单元格会留下一串空格子）
            d.Paras.Add(string.Join("  │  ", cells.ToArray())); rows++; cells = null;
          }
        }
        if (more) d.Truncated = true;
      }
      int sheets = 0; foreach (var e in z.Entries) if (e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase)) sheets++;
      d.Info = "工作表「" + (sheetName ?? "1") + "」" + (sheets > 1 ? "（共 " + sheets + " 个，只看第一个）" : "") + " · " + rows + " 行";
    }
    static int Col(string cellRef, int fallback) {   // "C5" → 2
      if (string.IsNullOrEmpty(cellRef)) return fallback;
      int c = 0, i = 0;
      while (i < cellRef.Length && char.IsLetter(cellRef[i])) { c = c * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1); i++; }
      return c > 0 ? c - 1 : fallback;
    }
    // 工作簿里排第一的工作表
    static string FirstSheet(ZipArchive z, out string name) {
      name = null; string rid = null;
      var wb = z.GetEntry("xl/workbook.xml");
      if (wb != null) using (var r = Xml(wb)) {
        while (r.Read()) if (r.NodeType == XmlNodeType.Element && r.LocalName == "sheet") {
          name = r.GetAttribute("name");
          for (int i = 0; i < r.AttributeCount; i++) { r.MoveToAttribute(i); if (r.LocalName == "id") rid = r.Value; }
          break;
        }
      }
      var rels = z.GetEntry("xl/_rels/workbook.xml.rels");
      if (rid != null && rels != null) using (var r = Xml(rels)) {
        while (r.Read()) if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship" && r.GetAttribute("Id") == rid) {
          string t = r.GetAttribute("Target") ?? ""; t = t.TrimStart('/');
          return t.StartsWith("xl/") ? t : "xl/" + t;
        }
      }
      return z.GetEntry("xl/worksheets/sheet1.xml") != null ? "xl/worksheets/sheet1.xml" : null;
    }

    // PPT：每页幻灯片的文字，按页号排序
    static void Ppt(ZipArchive z, PreviewDoc d) {
      var slides = new List<KeyValuePair<int, ZipArchiveEntry>>();
      foreach (var e in z.Entries) {
        var m = Regex.Match(e.FullName, @"^ppt/slides/slide(\d+)\.xml$", RegexOptions.IgnoreCase);
        if (m.Success) slides.Add(new KeyValuePair<int, ZipArchiveEntry>(int.Parse(m.Groups[1].Value), e));
      }
      slides.Sort((a, b) => a.Key.CompareTo(b.Key));
      int chars = 0;
      foreach (var kv in slides) {
        if (d.Paras.Count > 0) d.Paras.Add("");
        d.Paras.Add(PreviewDoc.Bold + "第 " + kv.Key + " 页");
        var sb = new StringBuilder(); bool inT = false;
        using (var r = Xml(kv.Value)) {
          while (r.Read()) {
            if (inT && IsText(r)) sb.Append(r.Value);
            else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "t") inT = false;
            else if (r.NodeType == XmlNodeType.Element && r.LocalName == "p") sb.Length = 0;
            else if (r.NodeType == XmlNodeType.Element && r.LocalName == "t") inT = !r.IsEmptyElement;
            else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "p" && sb.Length > 0) { d.Paras.Add(sb.ToString()); chars += sb.Length; sb.Length = 0; }
          }
        }
        if (Full(d, chars)) break;
      }
      d.Info = slides.Count + " 页幻灯片";
    }
  }

}
