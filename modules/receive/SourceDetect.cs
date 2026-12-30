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

  // 来源模块共用的小工具：去重后加入一个来源文件夹
  public static class SourceDetect {
    public static void Add(List<SourceDef> list, string kind, string name, string path) {
      if (!Util.IsDir(path)) return;
      foreach (var x in list) if (string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)) return;
      var s = new SourceDef(); s.Id = kind + ":" + path.ToLowerInvariant(); s.Name = name; s.Path = path; s.Recursive = true; list.Add(s);
    }
    public static string Docs { get { return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } }
  }

}
