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

  // ================================================================ 预览内容
  //  两种：分页图片（PDF、图片，PageCount > 0，滚轮翻页），或文字段落（Paras，滚轮上下滚）。
  //  都没有时显示 Icon + Paras 里的基本信息。
  public class PreviewItem {
    public string Path, Name, Line2, Right; public bool IsDir;
    public Bitmap Icon;   // 显示时取（界面线程），不归这里释放
  }

  public class PreviewDoc : IDisposable {
    public string Info = "";                            // 底部一行：大小、页数…
    public int PageCount;                               // 分页内容的页数；0 = 文字内容
    public List<string> Paras = new List<string>();     // 文字内容，一段一项；以 \u0001 开头的段落加粗（标题）
    public bool Mono;                                   // 文字用等宽字体（代码、表格）
    public Bitmap Icon;                                 // 只有基本信息时显示的大图标
    public bool Truncated;                              // 内容太长只读了前面一部分
    public List<PreviewItem> Items;                     // 不为 null 时按文件列表显示（图标 + 名字 + 第二行 + 右侧时间，和面板的行一样），单击某一行打开它
    public const char Bold = '\u0001';

    // 渲染第 index 页，缩放到能放进 w×h（像素）；后台线程调用，同一个文档不会同时调两次
    public virtual Bitmap RenderPage(int index, int w, int h) { return null; }
    public virtual void Dispose() { if (Icon != null) { Icon.Dispose(); Icon = null; } }

    public static string Size(long n) {
      if (n < 1024) return n + " B";
      if (n < 1024 * 1024) return (n / 1024.0).ToString("0.#") + " KB";
      if (n < 1024L * 1024 * 1024) return (n / 1048576.0).ToString("0.#") + " MB";
      return (n / 1073741824.0).ToString("0.##") + " GB";
    }
    // 把 src 等比缩放到能放进 w×h
    public static Bitmap Fit(Image src, int w, int h) {
      double k = Math.Min((double)w / src.Width, (double)h / src.Height); if (k > 1) k = 1;
      int bw = Math.Max(1, (int)(src.Width * k)), bh = Math.Max(1, (int)(src.Height * k));
      var b = new Bitmap(bw, bh);
      using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(src, 0, 0, bw, bh); }
      return b;
    }
  }

  // ================================================================ 读取器：认识某种文件，把它变成 PreviewDoc
  //  主程序和插件里所有实现了 IPreviewer 的类都会被「文件预览」模块自动找到（不需要是模块）。
  //  按 Priority 从小到大问 Can，第一个说能的负责；Open 抛异常时改用基本信息显示。
  public interface IPreviewer {
    int Priority { get; }                          // 自带的：PDF/图片/Office 100，文本 200，zip 300，文件夹 400，基本信息 1000
    bool Can(string path, string ext, bool isDir); // ext 小写带点
    PreviewDoc Open(string path);                  // 后台线程调用，别碰界面
  }

}
