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

  // 关注规则：文件名或 zip 里出现专利文献号（CN100000000A、US2019123456A1 …）就算关注
  public class PubNoRule : ModuleBase, IRuleModule {
    public override string Id { get { return "pubno"; } }
    public override string Name { get { return "识别专利文献号"; } }
    public override string Description { get { return "文件名或 zip 里出现 CN、US、EP、JP、WO 等文献号（如 CN100000000A）就标为关注"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 360; } }
    public void Check(RecvItem it, string ext, string text) {
      var m = Util.PubRx.Match(text);
      if (m.Success) it.Reasons.Add("文献号：" + m.Value.ToUpperInvariant());
    }
  }

}
