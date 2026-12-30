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

  // ---------------------------------------------------------------- 图片（多页 TIFF 可翻页，专利附图常见）
  public class ImagePreviewer : IPreviewer {
    static readonly string[] Exts = { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico" };
    public int Priority { get { return 100; } }
    public bool Can(string path, string ext, bool isDir) { return !isDir && Array.IndexOf(Exts, ext) >= 0 && new FileInfo(path).Length < 80L * 1024 * 1024; }
    public PreviewDoc Open(string path) { return new ImageDoc(path); }

    class ImageDoc : PreviewDoc {
      MemoryStream ms; Image img;
      public ImageDoc(string path) {
        ms = new MemoryStream(File.ReadAllBytes(path));   // 读进内存，不锁文件
        img = Image.FromStream(ms, false, false);
        int frames = 1;
        try { frames = img.GetFrameCount(FrameDimension.Page); } catch { }
        PageCount = Math.Max(1, frames);
        Info = img.Width + " × " + img.Height + " · " + Size(ms.Length) + (PageCount > 1 ? " · " + PageCount + " 页" : "");
      }
      public override Bitmap RenderPage(int index, int w, int h) {
        if (PageCount > 1) img.SelectActiveFrame(FrameDimension.Page, index);
        return Fit(img, w, h);
      }
      public override void Dispose() { base.Dispose(); if (img != null) img.Dispose(); if (ms != null) ms.Dispose(); img = null; ms = null; }
    }
  }

  // ---------------------------------------------------------------- 文本、代码、网页（只看文字）
  public class TextPreviewer : IPreviewer {
    static readonly string[] Plain = { ".txt", ".md", ".markdown", ".log", ".ini", ".cfg", ".conf", ".rtf" };
    static readonly string[] Code = { ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".cs", ".js", ".ts", ".py", ".ps1", ".bat", ".cmd", ".sh",
                                      ".sql", ".java", ".c", ".cpp", ".h", ".go", ".rs", ".css", ".vbs", ".reg" };
    static readonly string[] Web = { ".html", ".htm", ".mht", ".xhtml" };
    const int MaxBytes = 128 * 1024;
    public int Priority { get { return 200; } }
    public bool Can(string path, string ext, bool isDir) { return !isDir && (Array.IndexOf(Plain, ext) >= 0 || Array.IndexOf(Code, ext) >= 0 || Array.IndexOf(Web, ext) >= 0); }

    public PreviewDoc Open(string path) {
      var d = new PreviewDoc(); string ext = Path.GetExtension(path).ToLowerInvariant();
      long len = new FileInfo(path).Length;
      byte[] buf;
      using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
        buf = new byte[(int)Math.Min(len, MaxBytes)]; int n = 0, r;
        while (n < buf.Length && (r = f.Read(buf, n, buf.Length - n)) > 0) n += r;
      }
      string text = Decode(buf, len > MaxBytes);
      if (Array.IndexOf(Web, ext) >= 0) text = HtmlText(text);
      d.Mono = Array.IndexOf(Code, ext) >= 0;
      d.Truncated = len > MaxBytes;
      Split(d, text, 2000);
      d.Info = Size(len) + (d.Truncated ? " · 只显示前 128 KB" : "");
      return d;
    }
    static string Size(long n) { return PreviewDoc.Size(n); }

    // 有 BOM 按 BOM；否则先试 UTF-8，不合法就按系统编码（中文 Windows 是 GBK）
    public static string Decode(byte[] b) { return Decode(b, false); }
    public static string Decode(byte[] b, bool cut) {
      if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
      if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
      if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
      int len = b.Length;
      if (cut) {   // 只读了前面一部分：最后一个 UTF-8 字符可能被切开，不完整就去掉
        int i = len - 1, k = 0;
        while (i >= 0 && k < 3 && (b[i] & 0xC0) == 0x80) { i--; k++; }
        if (i >= 0 && b[i] >= 0xC0) { int need = b[i] >= 0xF0 ? 4 : b[i] >= 0xE0 ? 3 : 2; if (len - i < need) len = i; }
      }
      try { return new UTF8Encoding(false, true).GetString(b, 0, len); }
      catch (DecoderFallbackException) { return Encoding.Default.GetString(b); }
    }
    public static string HtmlText(string html) {
      string t = Drop(Drop(Drop(html, "script"), "style"), "head");
      t = Regex.Replace(t, @"<(br|/p|/div|/h\d|/li|/tr|/table)[^>]*>", "\n", RegexOptions.IgnoreCase);
      t = Regex.Replace(t, @"<[^>]+>", "");
      t = System.Net.WebUtility.HtmlDecode(t);
      t = Regex.Replace(t, @"[ \t ]+", " ");
      t = Regex.Replace(t, @"\n\s*\n\s*\n+", "\n\n");
      return t.Trim();
    }
    // 去掉 <tag ...> … </tag> 整块（只读了前面一部分时结束标签可能不在，就丢掉后面全部）；线性扫描，不用回溯正则
    static string Drop(string t, string tag) {
      var sb = new StringBuilder(t.Length); int i = 0;
      while (i < t.Length) {
        int a = t.IndexOf("<" + tag, i, StringComparison.OrdinalIgnoreCase);
        while (a >= 0 && a + tag.Length + 1 < t.Length && !(t[a + tag.Length + 1] == '>' || char.IsWhiteSpace(t[a + tag.Length + 1])))   // <header> 不是 <head>
          a = t.IndexOf("<" + tag, a + 1, StringComparison.OrdinalIgnoreCase);
        if (a < 0) { sb.Append(t, i, t.Length - i); break; }
        sb.Append(t, i, a - i).Append(' ');
        int b = t.IndexOf("</" + tag, a, StringComparison.OrdinalIgnoreCase);
        if (b < 0) break;
        int c = t.IndexOf('>', b); i = c < 0 ? t.Length : c + 1;
      }
      return sb.ToString();
    }
    public static void Split(PreviewDoc d, string text, int max) {
      foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')) {
        if (d.Paras.Count >= max) { d.Truncated = true; break; }
        d.Paras.Add(line.Replace("\t", "    "));
      }
    }
  }

  // ---------------------------------------------------------------- zip：里面的文件列表
  public class ZipPreviewer : IPreviewer {
    public int Priority { get { return 300; } }
    public bool Can(string path, string ext, bool isDir) { return !isDir && ext == ".zip"; }
    public PreviewDoc Open(string path) {
      var d = new PreviewDoc(); long total = 0; int files = 0;
      var names = new List<string>(); var sizes = new List<long>();
      using (var z = ZipFile.Open(path, ZipArchiveMode.Read, Encoding.Default)) {
        foreach (var e in z.Entries) {
          if (e.FullName.EndsWith("/")) continue;
          files++; total += e.Length;
          if (names.Count < 1000) { names.Add(e.FullName.Replace('\\', '/')); sizes.Add(e.Length); } else d.Truncated = true;
        }
      }
      // 所有文件都在同一个顶层文件夹里：去掉它，免得每行重复
      string top = null;
      foreach (var n in names) { int k = n.IndexOf('/'); string t = k > 0 ? n.Substring(0, k + 1) : ""; if (top == null) top = t; else if (top != t) { top = ""; break; } }
      if (string.IsNullOrEmpty(top) || names.Count < 2) top = "";
      for (int i = 0; i < names.Count; i++) d.Paras.Add(names[i].Substring(top.Length).Replace('/', '\\') + "    " + PreviewDoc.Size(sizes[i]));
      d.Info = files + " 个文件 · 解压后 " + PreviewDoc.Size(total) + (top.Length > 0 ? " · 都在「" + top.TrimEnd('/') + "」里" : "");
      return d;
    }
  }

  // ---------------------------------------------------------------- 文件夹：里面有什么
  public class FolderPreviewer : IPreviewer {
    public int Priority { get { return 400; } }
    public bool Can(string path, string ext, bool isDir) { return isDir; }
    public PreviewDoc Open(string path) {
      var d = new PreviewDoc(); var di = new DirectoryInfo(path);
      var dirs = di.GetDirectories(); var files = di.GetFiles();
      Array.Sort(dirs, (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
      Array.Sort(files, (a, b) => b.LastWriteTime.CompareTo(a.LastWriteTime));   // 文件按修改时间，新的在前
      d.Items = new List<PreviewItem>();
      foreach (var x in dirs) {
        if ((x.Attributes & FileAttributes.Hidden) != 0) continue;
        if (d.Items.Count >= 500) { d.Truncated = true; break; }
        string n = "文件夹";
        if (d.Items.Count < 100) n = Count(x.FullName);   // 子文件夹里有几项（前 100 个文件夹才数，太多就不数了）
        d.Items.Add(new PreviewItem { Path = x.FullName, Name = x.Name, IsDir = true, Line2 = n, Right = Util.Rel(x.LastWriteTime) });
      }
      foreach (var x in files) {
        if ((x.Attributes & FileAttributes.Hidden) != 0) continue;
        if (d.Items.Count >= 500) { d.Truncated = true; break; }
        d.Items.Add(new PreviewItem { Path = x.FullName, Name = x.Name, Line2 = PreviewDoc.Size(x.Length), Right = Util.Rel(x.LastWriteTime) });
      }
      foreach (var it in d.Items) d.Paras.Add(it.IsDir ? "▸ " + it.Name : it.Name + "    " + it.Line2 + " · " + it.Right);   // 文字版（插件、自检用）
      if (d.Items.Count == 0) { d.Items = null; d.Paras.Add("（空文件夹）"); }
      d.Info = dirs.Length + " 个文件夹 · " + files.Length + " 个文件";
      return d;
    }
    static string Count(string dir) {
      int n = 0;
      try { foreach (var e in Directory.EnumerateFileSystemEntries(dir)) { if (++n > 999) return "999+ 项"; } } catch { return "文件夹"; }
      return n == 0 ? "空文件夹" : n + " 项";
    }
  }

  // ---------------------------------------------------------------- 兜底：图标 + 基本信息
  public class InfoPreviewer : IPreviewer {
    public int Priority { get { return 1000; } }
    public bool Can(string path, string ext, bool isDir) { return true; }
    public PreviewDoc Open(string path) {
      string ext = Path.GetExtension(path).ToLowerInvariant(), note = null;
      if (ext == ".doc" || ext == ".xls" || ext == ".ppt" || ext == ".wps" || ext == ".et" || ext == ".dps") note = "老格式文档，轻量预览读不了内容（另存为 docx / xlsx / pptx 就能看）";
      else if (ext == ".rar" || ext == ".7z") note = "rar、7z 看不了里面的文件（zip 可以）";
      return Make(path, note);
    }
    public static PreviewDoc Make(string path, string note) {
      var d = new PreviewDoc();
      try { using (var ic = Icon.ExtractAssociatedIcon(path)) d.Icon = ic.ToBitmap(); } catch { }
      bool dir = Util.IsDir(path);
      d.Paras.Add(PreviewDoc.Bold + Path.GetFileName(path));
      if (!dir && Util.IsFile(path)) {
        var fi = new FileInfo(path);
        d.Paras.Add("大小：" + PreviewDoc.Size(fi.Length));
        d.Paras.Add("修改：" + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm") + "（" + Util.Rel(fi.LastWriteTime) + "）");
      } else if (!dir) d.Paras.Add("文件不存在了");
      d.Paras.Add("位置：" + Path.GetDirectoryName(path));
      if (note != null) { d.Paras.Add(""); d.Paras.Add(note); }
      d.Info = note == null ? "这种文件只能显示基本信息" : "";
      return d;
    }
  }

}
