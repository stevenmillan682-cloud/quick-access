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

  // 来源：浏览器的「下载」文件夹
  public class DownloadsSource : ModuleBase, ISourceModule {
    public override string Id { get { return "downloads"; } }
    public override string Name { get { return "下载文件夹"; } }
    public override string Description { get { return "监视系统的「下载」文件夹（浏览器、Foxmail 另存的附件一般在这里）"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 330; } }
    public List<SourceDef> Detect() { var list = new List<SourceDef>(); SourceDetect.Add(list, "downloads", "下载", Util.Downloads()); return list; }
  }

}
