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

  // 来源：企业微信的文件目录（注册表 DataLocationPath，默认 文档\WXWork）\<账号>\Cache\File
  public class WXWorkSource : ModuleBase, ISourceModule {
    public override string Id { get { return "wxwork"; } }
    public override string Name { get { return "企业微信"; } }
    public override string Description { get { return "自动找到企业微信保存文件的文件夹"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 320; } }

    public List<SourceDef> Detect() {
      var list = new List<SourceDef>();
      var roots = new List<string> { System.IO.Path.Combine(SourceDetect.Docs, "WXWork") };
      try {
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Tencent\WXWork")) {
          var v = k == null ? null : k.GetValue("DataLocationPath") as string;
          if (!string.IsNullOrEmpty(v)) roots.Insert(0, v);
        }
      } catch { }
      foreach (var r in roots) {
        try { foreach (var acct in Directory.GetDirectories(r)) SourceDetect.Add(list, "wxwork", "企业微信", System.IO.Path.Combine(acct, @"Cache\File")); } catch { }
      }
      return list;
    }
  }

}
