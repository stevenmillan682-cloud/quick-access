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

  // ================================================================ 自检：快速访问.exe --selftest
  //
  //  在临时数据目录里启动一遍程序（不碰真实数据，也不和正在运行的快速访问冲突），把所有模块和插件都打开，逐项检查：
  //  加载、栏目内容（每个筛选、带搜索词）、行按钮、设置页、逐个关掉再打开、退出。
  //  参数：--plugins <文件夹>  额外加载这个文件夹里的插件（编译脚本用它检查 templates）
  //        --out <文件>        报告写到哪（默认 %TEMP%\快速访问-selftest.txt）
  //  退出码：0 全部通过，1 有失败。改完代码或写完插件后跑一次：selftest.cmd
  public static class SelfTest {
    static List<string> lines = new List<string>();
    static int fails, checks;
    static App app;

    public static int Run(string[] args) {
      Program.SelfTesting = true;
      string outFile = Path.Combine(Path.GetTempPath(), "快速访问-selftest.txt");
      for (int i = 0; i < args.Length - 1; i++) {
        if (args[i] == "--plugins") Plugins.ExtraDirs.Add(Path.GetFullPath(args[i + 1]));
        if (args[i] == "--out") outFile = Path.GetFullPath(args[i + 1]);
      }
      string tmp = Path.Combine(Path.GetTempPath(), "qa-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
      Directory.CreateDirectory(tmp);
      Program.UseDataDir(tmp);
      Plugins.CacheOverride = Path.Combine(tmp, "plugin-cache");
      File.WriteAllText(Path.Combine(tmp, "settings.json"), "{\"mode\":\"ball\",\"lastSeen\":1}", new UTF8Encoding(false));
      lines.Add("快速访问 自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
      lines.Add("程序：" + Application.ExecutablePath + "   接口版本：" + ModuleApi.Version);
      try { Steps(); }
      catch (Exception ex) { Fail("自检本身出错", ex); }
      try { if (app != null) app.Quit(); } catch { }
      try { Directory.Delete(tmp, true); } catch { }
      lines.Add("");
      lines.Add(fails == 0 ? "结果：全部通过（" + checks + " 项）" : "结果：" + fails + " 项失败（共 " + checks + " 项）");
      try { Directory.CreateDirectory(Path.GetDirectoryName(outFile)); File.WriteAllLines(outFile, lines.ToArray(), new UTF8Encoding(true)); } catch { }
      return fails == 0 ? 0 : 1;
    }

    static void Steps() {
      Section("启动");
      Check("创建程序", () => { app = new App(Path.GetDirectoryName(Plugins.CacheOverride)); });
      if (app == null) return;
      Pump(1500);
      try { app.Ball.Hide(); } catch { }
      var M = app.Modules;
      foreach (var u in Plugins.Units) lines.Add("  插件 " + u.Name + "（" + u.Files.Count + " 个文件）" + (u.Asm != null ? (u.FromCache ? " 已加载（缓存）" : " 已编译加载") : " 未加载"));
      int errs = 0;
      foreach (var e in M.LoadErrors) { Fail("加载：" + e.Replace("\n", "\n        "), null); errs++; }
      if (errs == 0) Pass("模块和插件全部加载（" + M.All.Count + " 个模块）");

      Section("模块信息");
      foreach (var m in M.All) {
        var m1 = m;
        Check(m.Id + "（" + Safe(() => m1.Name) + "）", () => {
          if (string.IsNullOrEmpty(m1.Name)) throw new Exception("Name 是空的");
          if (!Regex.IsMatch(m1.Id, @"^[a-z0-9][a-z0-9_.\-]*$")) throw new Exception("Id 请只用小写英文、数字、- _ .（它存在设置里，以后别改）");
          if (m1.Parent != null && M.Get(m1.Parent) == null) throw new Exception("上级模块「" + m1.Parent + "」不存在");
        });
      }

      Section("全部打开");
      int before = M.LoadErrors.Count;
      Check("打开所有模块", () => { foreach (var m in M.All) M.Set(m.Id, true); app.ApplyConfig(); Pump(800); });
      NewErrors(before);
      foreach (var m in M.All) if (!M.IsRunning(m.Id)) Fail(m.Id + " 没有运行起来", null);

      Section("栏目");
      var tabs = M.Active<ITabModule>();
      var allRows = new List<Row>();
      foreach (var t in tabs) {
        var tm = t;
        Check("「" + tm.TabTitle + "」(" + tm.TabId + ")", () => {
          if (string.IsNullOrEmpty(tm.TabId) || tm.TabId == "pins") throw new Exception("TabId 不能为空，也不能是 pins");
          tm.OnShow();
          var filters = tm.Filters == null || tm.Filters.Length == 0 ? new string[] { tm.DefaultFilter } : null;
          if (filters == null) { filters = new string[tm.Filters.Length]; for (int i = 0; i < filters.Length; i++) filters[i] = tm.Filters[i][0]; }
          int n = 0;
          foreach (var f in filters) {
            foreach (var q in new[] { "", "a 1" }) {
              var b = new TabBuilder(app.Panel, tm.TabId, q, f);
              tm.BuildRows(b);
              if (q == "") { n += b.Rows.Count; allRows.AddRange(b.Rows); }
            }
            string e1 = tm.EmptyText(f, false), e2 = tm.EmptyText(f, true);
          }
          string foot = tm.Footer; int badge = tm.Badge;
          app.Panel.SetTab(tm.TabId); app.Panel.Rebuild();
          return n + " 行";
        });
      }
      Check("面板切换各栏并绘制", () => {
        using (var bmp = new Bitmap(Math.Max(1, app.Panel.Width), Math.Max(1, app.Panel.Height))) {
          foreach (var t in tabs) { app.Panel.SetTab(t.TabId); app.Panel.Rebuild(); app.Panel.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height)); }
          app.Panel.SetTab("pins"); app.Panel.Rebuild(); app.Panel.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        }
        return null;
      });

      Section("行按钮 / 右键菜单");
      foreach (var a in M.Active<IRowActionModule>()) {
        var am = a;
        Check(((IModule)am).Id, () => {
          int n = 0, seen = 0;
          foreach (var r in allRows) {
            if (r.Path == null) continue;
            if (++seen > 400) { seen = 400; break; }
            var list = new List<RowAction>();
            am.AddActions(r, r.Tab, list);
            foreach (var x in list) {
              if (string.IsNullOrEmpty(x.Id)) throw new Exception("有 RowAction 没写 Id");
              if (x.Enabled && x.Run == null) throw new Exception("动作 " + x.Id + " 可用但没有 Run");
              if (x.Menu && string.IsNullOrEmpty(x.MenuText)) throw new Exception("动作 " + x.Id + " 要进右键菜单但没有 MenuText");
              n++;
            }
          }
          return "在 " + seen + " 行上给出 " + n + " 个动作";
        });
      }

      Section("设置页");
      Check("设置窗口（含所有模块的页面）", () => { using (var f = new SettingsForm(app, "modules")) { } return null; });
      foreach (var s in M.Active<ISettingsModule>()) {
        var sm = s;
        Check(((IModule)sm).Id + " 设置页：生成 + 保存", () => {
          using (var f = new SettingsForm(app, "general")) {
            var page = sm.BuildPage(f);
            if (page == null) return "没有页面";
            sm.Commit();
            return "「" + page.Text + "」";
          }
        });
      }

      Section("模块自带的检查");
      int nst = 0;
      foreach (var st in M.Active<ISelfTestModule>()) {
        string dir = Path.Combine(Path.GetDirectoryName(Plugins.CacheOverride), "selftest-" + ((IModule)st).Id);
        Directory.CreateDirectory(dir); nst++;
        string id = ((IModule)st).Id;
        try { st.SelfTest(dir, (name, f) => Check(id + "：" + name, f)); }
        catch (Exception ex) { Fail(id + " 的自检本身出错", ex); }
      }
      if (nst == 0) lines.Add("  （没有）");

      Section("逐个关掉再打开");
      foreach (var m in M.All) {
        var id = m.Id;
        int b0 = M.LoadErrors.Count;
        Check(id, () => {
          M.Set(id, false); app.ApplyConfig(); Pump(30);
          if (M.IsRunning(id)) throw new Exception("关掉后还在运行");
          M.Set(id, true); app.ApplyConfig(); Pump(30);
          if (!M.IsRunning(id)) throw new Exception("重新打开后没有运行");
          if (M.LoadErrors.Count > b0) throw new Exception(M.LoadErrors[M.LoadErrors.Count - 1]);
          return null;
        });
      }

      Section("退出");
      Check("停止所有模块并退出", () => { var a = app; app = null; a.Quit(); Pump(100); return null; });
    }

    // ---- 小工具
    static void Section(string s) { lines.Add(""); lines.Add("【" + s + "】"); }
    static void Pass(string s) { checks++; lines.Add("  通过  " + s); }
    static void Fail(string s, Exception ex) {
      checks++; fails++;
      if (ex != null) { while (ex.InnerException != null && (ex is TargetInvocationException || ex is TypeInitializationException)) ex = ex.InnerException; }
      lines.Add("  失败  " + s + (ex == null ? "" : "：" + ex.GetType().Name + "：" + ex.Message));
      if (ex != null && ex.StackTrace != null) {
        int k = 0;
        foreach (var l in ex.StackTrace.Split('\n')) { if (k++ >= 4) break; lines.Add("          " + l.Trim()); }
      }
    }
    static void Check(string name, Action a) { Check(name, () => { a(); return null; }); }
    static void Check(string name, Func<string> a) {
      try { string note = a(); Pass(name + (string.IsNullOrEmpty(note) ? "" : "：" + note)); }
      catch (Exception ex) { Fail(name, ex); }
    }
    static void NewErrors(int from) { var M = app.Modules; for (int i = from; i < M.LoadErrors.Count; i++) Fail(M.LoadErrors[i], null); }
    static string Safe(Func<string> f) { try { return f(); } catch (Exception ex) { return "取名出错：" + ex.Message; } }
    static void Pump(int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(10); } }
  }

}
