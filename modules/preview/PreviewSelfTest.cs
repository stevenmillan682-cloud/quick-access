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

  // 文件预览的自检：现场生成各种格式的小样例，每个读取器读一遍、渲染一页；再模拟一次鼠标停留
  public partial class PreviewModule {
    public void SelfTest(string dir, Action<string, Func<string>> check) {
      var list = Readers();
      check("读取器", () => { var names = new List<string>(); foreach (var r in list) names.Add(r.GetType().Name); return string.Join("、", names.ToArray()); });

      string pdf = Path.Combine(dir, "两页.pdf"); MakePdf(pdf);
      check("PDF", () => { using (var d = Load(list, pdf)) { Need(d.PageCount == 2, "页数应为 2，实际 " + d.PageCount + " " + Note(d)); using (var b = d.RenderPage(1, 300, 400)) Need(b != null && b.Width > 10, "第 2 页没渲染出来"); return d.Info; } });

      string png = Path.Combine(dir, "图.png");
      using (var b = new Bitmap(320, 200)) { using (var g = Graphics.FromImage(b)) g.Clear(Color.SteelBlue); b.Save(png, ImageFormat.Png); }
      check("图片", () => { using (var d = Load(list, png)) { Need(d.PageCount == 1, "应为 1 页 " + Note(d)); using (var b = d.RenderPage(0, 160, 160)) Need(b.Width == 160 && b.Height == 100, "缩放不对：" + b.Width + "×" + b.Height); return d.Info; } });

      string gbk = Path.Combine(dir, "国标.txt"); File.WriteAllBytes(gbk, Encoding.GetEncoding(936).GetBytes("第一行中文\r\n第二行"));
      check("文本（GBK）", () => { using (var d = Load(list, gbk)) { Need(d.Paras.Count == 2 && d.Paras[0] == "第一行中文", "解码不对：" + string.Join("/", d.Paras.ToArray())); return null; } });
      string md = Path.Combine(dir, "说明.md"); File.WriteAllText(md, "# 标题\n正文", new UTF8Encoding(false));
      check("文本（UTF-8）", () => { using (var d = Load(list, md)) { Need(d.Paras.Count == 2 && d.Paras[1] == "正文", "解码不对"); return null; } });
      string html = Path.Combine(dir, "页.html"); File.WriteAllText(html, "<html><head><style>x{}</style></head><body><p>甲&amp;乙</p><script>var a;</script></body></html>", Encoding.UTF8);
      check("网页（只取文字）", () => { using (var d = Load(list, html)) { string t = string.Join("", d.Paras.ToArray()); Need(t.Contains("甲&乙") && !t.Contains("var a") && !t.Contains("<p>"), "取文字不对：" + t); return null; } });

      string docx = Path.Combine(dir, "文档.docx");
      MakeZip(docx, "word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
        "<w:p><w:pPr><w:pStyle w:val=\"1\"/><w:tabs><w:tab w:val=\"left\" w:pos=\"420\"/></w:tabs></w:pPr><w:r><w:t>测试标题</w:t></w:r></w:p>" +
        "<w:p><w:r><w:t xml:space=\"preserve\">第一段 </w:t><w:tab/><w:t>后半</w:t></w:r></w:p></w:body></w:document>");
      check("Word", () => { using (var d = Load(list, docx)) {
        Need(d.Paras.Count == 2, "段数应为 2：" + string.Join("/", d.Paras.ToArray()) + Note(d));
        Need(d.Paras[0] == PreviewDoc.Bold + "测试标题", "标题没加粗或有多余字符：" + d.Paras[0]);
        Need(d.Paras[1] == "第一段     后半", "正文不对：[" + d.Paras[1] + "]"); return d.Info; } });

      string xlsx = Path.Combine(dir, "表格.xlsx");
      MakeZip(xlsx, "xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"清单\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
        "xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/sheet1.xml\"/></Relationships>",
        "xl/sharedStrings.xml", "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>甲</t></si><si><r><t>乙</t></r><r><t>丙</t></r></si></sst>",
        "xl/worksheets/sheet1.xml", "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"s\"><v>1</v></c></row><row r=\"2\"><c r=\"A2\"><v>42</v></c></row></sheetData></worksheet>");
      check("Excel", () => { using (var d = Load(list, xlsx)) {
        Need(d.Paras.Count == 2 && d.Paras[0] == "甲  │  乙丙" && d.Paras[1] == "42", "内容不对：" + string.Join(" / ", d.Paras.ToArray()) + Note(d));
        Need(d.Info.Contains("清单"), "没认出工作表名：" + d.Info); return d.Info; } });

      string pptx = Path.Combine(dir, "演示.pptx");
      MakeZip(pptx, "ppt/slides/slide10.xml", "<p:sld xmlns:p=\"p\" xmlns:a=\"a\"><a:p><a:r><a:t>第十页文字</a:t></a:r></a:p></p:sld>",
        "ppt/slides/slide2.xml", "<p:sld xmlns:p=\"p\" xmlns:a=\"a\"><a:p><a:r><a:t>第二</a:t></a:r><a:r><a:t>页</a:t></a:r></a:p></p:sld>");
      check("PPT", () => { using (var d = Load(list, pptx)) {
        string t = string.Join("/", d.Paras.ToArray()).Replace(PreviewDoc.Bold.ToString(), "*");
        Need(t == "*第 2 页/第二页//*第 10 页/第十页文字", "顺序或内容不对：" + t + Note(d)); return d.Info; } });

      string zip = Path.Combine(dir, "包.zip"); MakeZip(zip, "子目录/检索报告.pdf", "x", "说明.txt", "y");
      check("zip", () => { using (var d = Load(list, zip)) { Need(d.Paras.Count == 2 && d.Paras[0].StartsWith("子目录\\检索报告.pdf"), "列表不对：" + string.Join(" / ", d.Paras.ToArray())); return d.Info; } });
      string zip2 = Path.Combine(dir, "同一层.zip"); MakeZip(zip2, "案卷/a.pdf", "x", "案卷/图/b.png", "y");
      check("zip（去掉共同的顶层文件夹）", () => { using (var d = Load(list, zip2)) { Need(d.Paras.Count == 2 && d.Paras[0].StartsWith("a.pdf") && d.Paras[1].StartsWith("图\\b.png") && d.Info.Contains("案卷"), "不对：" + string.Join(" / ", d.Paras.ToArray()) + " | " + d.Info); return d.Info; } });
      check("文件夹", () => { using (var d = Load(list, dir)) { Need(d.Paras.Count >= 8, "列表不对：" + d.Paras.Count); return d.Info; } });
      string doc = Path.Combine(dir, "老格式.doc"); File.WriteAllText(doc, "x");
      check("不支持的格式（doc）", () => { using (var d = Load(list, doc)) { Need(d.Icon != null || d.Paras.Count > 0, "没有基本信息"); Need(string.Join("", d.Paras.ToArray()).Contains("老格式"), "没有说明原因"); return null; } });
      check("不存在的文件", () => { using (var d = Load(list, Path.Combine(dir, "没有.pdf"))) { Need(string.Join("", d.Paras.ToArray()).Contains("不存在"), "没提示不存在"); return null; } });

      // 模拟一次停留：弹出、滚轮翻页、离开
      check("停留弹出预览 + 滚轮翻页", () => {
        var r = new Row { Path = pdf };
        HoverStart(r, new Rectangle(App.Panel.Left + 10, App.Panel.Top + 100, 300, 30));
        var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < 3000 && !Loaded()) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
        Need(form != null && form.Visible, "预览窗没出现");
        Need(Loaded(), "3 秒内没读出内容");
        Need(HoverWheel(-120), "滚轮没被预览用掉");
        HoverEnd(); form.Close2();
        Need(!form.Visible, "关不掉"); return null;
      });
    }
    bool Loaded() { return form != null && typeof(PreviewForm).GetField("doc", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form) != null; }

    static void Need(bool ok, string msg) { if (!ok) throw new Exception(msg); }
    static string Note(PreviewDoc d) { return d.Icon != null ? "（用了基本信息：" + string.Join(" ", d.Paras.ToArray()) + "）" : ""; }
    static void MakeZip(string path, params string[] nameAndText) {
      using (var z = ZipFile.Open(path, ZipArchiveMode.Create, Encoding.UTF8))
        for (int i = 0; i + 1 < nameAndText.Length; i += 2) {
          var e = z.CreateEntry(nameAndText[i]);
          using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(nameAndText[i + 1]);
        }
    }
    // 最小的两页 PDF（xref 偏移现算）
    static void MakePdf(string path) {
      string content = "BT /F1 24 Tf 40 300 Td (Hello) Tj ET";
      var objs = new[] {
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 400] /Contents 5 0 R /Resources << /Font << /F1 6 0 R >> >> >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 400] /Contents 5 0 R /Resources << /Font << /F1 6 0 R >> >> >>",
        "<< /Length " + content.Length + " >>\nstream\n" + content + "\nendstream",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>" };
      var sb = new StringBuilder("%PDF-1.4\n"); var offs = new List<int>();
      for (int i = 0; i < objs.Length; i++) { offs.Add(sb.Length); sb.Append(i + 1).Append(" 0 obj\n").Append(objs[i]).Append("\nendobj\n"); }
      int xref = sb.Length;
      sb.Append("xref\n0 ").Append(objs.Length + 1).Append("\n0000000000 65535 f \n");
      foreach (var o in offs) sb.Append(o.ToString("D10")).Append(" 00000 n \n");
      sb.Append("trailer\n<< /Size ").Append(objs.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
      File.WriteAllBytes(path, Encoding.ASCII.GetBytes(sb.ToString()));
    }
  }

}
