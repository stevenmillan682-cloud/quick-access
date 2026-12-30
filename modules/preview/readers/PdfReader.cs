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
using Windows.Foundation;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace QuickAccess {

  // ---------------------------------------------------------------- PDF：用 Windows 10/11 自带的 PDF 引擎（Windows.Data.Pdf）渲染真实页面
  //  不依赖 WPS、Adobe。编译时引用 System32\WinMetadata 里的 winmd（见 build.ps1）。
  //  只用 WinRT 接口本身、自己等待异步结果，不用 System.Runtime.WindowsRuntime 的扩展方法（那个要开发包里的 Windows.winmd）。
  public class PdfPreviewer : IPreviewer {
    public int Priority { get { return 100; } }
    public bool Can(string path, string ext, bool isDir) { return !isDir && ext == ".pdf"; }
    public PreviewDoc Open(string path) { return new PdfDoc(path); }

    class PdfDoc : PreviewDoc {
      PdfDocument doc;
      public PdfDoc(string path) {
        var file = Wait(StorageFile.GetFileFromPathAsync(path));
        try { doc = Wait(PdfDocument.LoadFromFileAsync(file)); }
        catch (Exception ex) { throw new Exception("打不开这个 PDF（可能有密码或已损坏）：" + ex.Message); }
        PageCount = (int)doc.PageCount;
        Info = PageCount + " 页 · " + Size(new FileInfo(path).Length) + (doc.IsPasswordProtected ? " · 有密码" : "");
      }
      // 先按高度渲染（竖版页面一次就够）；太宽（横版页面）再按宽度重渲。
      // 不读 page.Size：Windows.Foundation.Size 要 System.Runtime.WindowsRuntime，那个依赖开发包里的 Windows.winmd
      public override Bitmap RenderPage(int index, int w, int h) {
        if (doc == null) return null;
        using (var page = doc.GetPage((uint)index)) {
          var b = Render(page, 0, (uint)h);
          if (b.Width <= w) return b;
          b.Dispose();
          return Render(page, (uint)w, 0);
        }
      }
      static Bitmap Render(PdfPage page, uint w, uint h) {
        using (var ms = new InMemoryRandomAccessStream()) {
          var opt = new PdfPageRenderOptions();
          if (w > 0) opt.DestinationWidth = w; else opt.DestinationHeight = h;
          Wait(page.RenderToStreamAsync(ms, opt));
          var bytes = new byte[ms.Size];
          using (var input = ms.GetInputStreamAt(0)) using (var rd = new DataReader(input)) { Wait(rd.LoadAsync((uint)ms.Size)); rd.ReadBytes(bytes); }
          using (var s = new MemoryStream(bytes)) using (var img = Image.FromStream(s)) return new Bitmap(img);
        }
      }
      public override void Dispose() { base.Dispose(); doc = null; }
    }

    // 等 WinRT 异步操作做完（在后台线程上调用）
    static T Wait<T>(IAsyncOperation<T> op) {
      using (var ev = new System.Threading.ManualResetEvent(false)) {
        op.Completed = (o, s) => { try { ev.Set(); } catch { } };
        if (!ev.WaitOne(20000)) { op.Cancel(); throw new TimeoutException("PDF 读取超时"); }
        if (op.Status != AsyncStatus.Completed) throw new Exception(op.ErrorCode != null ? op.ErrorCode.Message : op.Status.ToString());
        return op.GetResults();
      }
    }
    static void Wait(IAsyncAction op) {
      using (var ev = new System.Threading.ManualResetEvent(false)) {
        op.Completed = (o, s) => { try { ev.Set(); } catch { } };
        if (!ev.WaitOne(20000)) { op.Cancel(); throw new TimeoutException("PDF 渲染超时"); }
        if (op.Status != AsyncStatus.Completed) throw new Exception(op.ErrorCode != null ? op.ErrorCode.Message : op.Status.ToString());
        op.GetResults();
      }
    }
    static uint Wait(DataReaderLoadOperation op) { return Wait((IAsyncOperation<uint>)op); }
  }

}
