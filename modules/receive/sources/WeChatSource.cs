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

  // 来源：微信 4.x / 3.x 的文件目录（每台电脑位置不同，每次启动重新找）
  public class WeChatSource : ModuleBase, ISourceModule {
    public override string Id { get { return "wechat"; } }
    public override string Name { get { return "微信"; } }
    public override string Description { get { return "自动找到微信（4.x 和 3.x）保存文件的文件夹"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 310; } }

    public List<SourceDef> Detect() {
      var list = new List<SourceDef>();
      string docs = SourceDetect.Docs;
      string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
      // 微信 4.x：%APPDATA%\Tencent\xwechat\config\*.ini 里写着存储根目录；文件在 <根>\xwechat_files\<账号>\msg\file
      var wxRoots = new List<string> { docs };
      try { foreach (var ini in Directory.GetFiles(System.IO.Path.Combine(appdata, @"Tencent\xwechat\config"), "*.ini")) { string v = File.ReadAllText(ini).Trim(); if (v.Length > 2 && v.Length < 260 && Util.IsDir(v)) wxRoots.Add(v); } } catch { }
      foreach (var r in wxRoots) {
        try { foreach (var acct in Directory.GetDirectories(System.IO.Path.Combine(r, "xwechat_files"))) SourceDetect.Add(list, "wx4", "微信", System.IO.Path.Combine(acct, @"msg\file")); } catch { }
      }
      // 微信 3.x：<文档 或 自定义>\WeChat Files\<账号>\FileStorage\File
      var wx3 = new List<string> { docs };
      try {
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Tencent\WeChat")) {
          var v = k == null ? null : k.GetValue("FileSavePath") as string;
          if (!string.IsNullOrEmpty(v) && v != "MyDocument:") wx3.Add(v);
        }
      } catch { }
      foreach (var r in wx3) {
        try { foreach (var acct in Directory.GetDirectories(System.IO.Path.Combine(r, "WeChat Files"))) SourceDetect.Add(list, "wx3", "微信", System.IO.Path.Combine(acct, @"FileStorage\File")); } catch { }
      }
      return list;
    }
  }

}
