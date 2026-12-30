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

  // 收到关注的文件时，在悬浮球旁弹出小卡片（CardForm.cs）
  public class CardModule : ModuleBase {
    public override string Id { get { return "card"; } }
    public override string Name { get { return "新文件小卡片"; } }
    public override string Description { get { return "收到关注的文件时，在悬浮球旁弹出小卡片，点一下直接打开「收到」栏"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 370; } }
    public override void Stop() { if (App != null) App.Card.HideNow(); }
  }

}
