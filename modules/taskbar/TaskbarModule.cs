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

  // 任务栏按钮：可以把悬浮球缩到任务栏上（BarForm.cs）
  public class TaskbarModule : ModuleBase {
    public override string Id { get { return "taskbar"; } }
    public override string Name { get { return "任务栏按钮"; } }
    public override string Description { get { return "可以把悬浮球缩到任务栏上，变成一个小按钮（右键悬浮球 →「缩到任务栏」）"; } }
    public override int Order { get { return 600; } }
    public override void Stop() { if (App != null && App.Cfg.Mode == "bar") App.SetMode("ball", true); }
  }

}
