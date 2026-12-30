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

  // ---------------------------------------------------------------- 入口
  public static class Program {
    static string dataDir;
    public static bool SelfTesting;   // 正在自检（临时数据目录）：模块别去扫真实文件夹
    [STAThread]
    public static void Main(string[] args) {
      if (Array.IndexOf(args, "--selftest") >= 0) {   // 自检：不占单实例锁，用临时数据目录（见 SelfTest.cs）
        Native.SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Environment.Exit(SelfTest.Run(args));
      }
      bool created;
      var mutex = new System.Threading.Mutex(true, @"Local\QuickAccessBall", out created);
      if (!created) {
        // 「保存并重启」：等旧进程退出（最多 10 秒），否则说明已经有一个在运行，直接退出
        if (Array.IndexOf(args, "--restart") < 0) return;
        bool got;
        try { got = mutex.WaitOne(10000); } catch (System.Threading.AbandonedMutexException) { got = true; }
        if (!got) return;
      }
      dataDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "快速访问");
      Directory.CreateDirectory(dataDir);
      // 老版本把数据放在程序目录：第一次运行时搬过来（只复制，不删原文件）
      string exeDir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
      foreach (var f in new[] { "pins.json", "settings.json", "recent-history.json" }) {
        string from = System.IO.Path.Combine(exeDir, f), to = System.IO.Path.Combine(dataDir, f);
        try { if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to); } catch { }
      }
      Application.ThreadException += (s, e) => Log(e.Exception);
      AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);
      Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
      Native.SetProcessDPIAware();
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      try { Application.Run(new App(dataDir)); }
      catch (Exception ex) { Log(ex); MessageBox.Show("快速访问启动失败：\n" + ex.Message + "\n\n详情见 " + System.IO.Path.Combine(dataDir, "error.log"), "快速访问"); }
      GC.KeepAlive(mutex);
    }
    public static void UseDataDir(string d) { dataDir = d; }
    public static void Log(Exception ex) {
      try { File.AppendAllText(System.IO.Path.Combine(dataDir, "error.log"), "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex + "\r\n", new UTF8Encoding(false)); } catch { }
    }
  }

}
