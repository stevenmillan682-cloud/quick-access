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
using System.CodeDom.Compiler;
using Microsoft.CSharp;
using System.Security.Cryptography;

namespace QuickAccess {

  // ================================================================ 插件：plugins 文件夹里的 .cs，启动时自动编译加载
  //
  //  位置：程序旁边的 plugins\ 和 数据目录（%APPDATA%\快速访问）下的 plugins\，两处都读。
  //  一个插件 = plugins 下的一个 .cs 文件，或一个子文件夹（里面所有 .cs 一起编译）。
  //  名字以 _ 或 . 开头的文件/文件夹跳过（想临时停用一个插件就改名加个 _）。
  //  编译结果缓存在 %LOCALAPPDATA%\QuickAccess\plugins\：源码、程序本身、接口版本都没变就直接用上次的 dll，不重新编译。
  //  插件里可以写一行  // QuickAccess-API: 1  标明按哪个接口版本写的（见 ModuleApi.Version），对不上时提示更清楚。
  public static class Plugins {
    public class Unit {
      public string Name;                      // 显示用：文件名或文件夹名
      public List<string> Files = new List<string>();
      public Assembly Asm;
      public string Error;                     // 编译/加载失败的说明（给「模块」页显示）
      public bool FromCache;
    }

    public static readonly List<Unit> Units = new List<Unit>();
    public static string MainDir { get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "plugins"); } }
    static string cacheDir;
    static bool hooked;
    public static readonly List<string> ExtraDirs = new List<string>();   // 自检时额外加载的插件文件夹（--plugins）
    public static string CacheOverride;                                    // 自检时用临时缓存，不动正式缓存

    public static List<string> Dirs(string dataDir) {
      var r = new List<string> { MainDir };
      if (!string.IsNullOrEmpty(dataDir)) { string d = Path.Combine(dataDir, "plugins"); if (!r.Contains(d)) r.Add(d); }
      foreach (string d in ExtraDirs) if (!r.Contains(d)) r.Add(d);
      return r;
    }

    static bool Skip(string name) { return name.StartsWith("_") || name.StartsWith("."); }

    // 扫描、编译、加载。返回成功加载的程序集
    public static List<Assembly> LoadAll(string dataDir) {
      Units.Clear();
      var asms = new List<Assembly>();
      if (!hooked) {   // 插件引用主程序（程序集名 QuickAccess）；主程序文件叫 快速访问.exe，按名字找不到，这里手动交给它
        hooked = true;
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
          var main = typeof(Plugins).Assembly;
          return new AssemblyName(e.Name).Name == main.GetName().Name ? main : null;
        };
      }
      foreach (string dir in Dirs(dataDir)) {
        if (!Directory.Exists(dir)) continue;
        try {
          var files = Directory.GetFiles(dir, "*.cs"); Array.Sort(files, StringComparer.OrdinalIgnoreCase);
          foreach (string f in files) {
            if (Skip(Path.GetFileName(f))) continue;
            var u = new Unit { Name = Path.GetFileName(f) }; u.Files.Add(f); Units.Add(u);
          }
          var subs = Directory.GetDirectories(dir); Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
          foreach (string d in subs) {
            if (Skip(Path.GetFileName(d))) continue;
            var u = new Unit { Name = Path.GetFileName(d) + "\\" };
            foreach (string f in Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories)) {
              bool skip = false;   // 子文件夹里同样跳过 _ 开头的
              foreach (string part in f.Substring(d.Length).Split('\\')) if (part.Length > 0 && Skip(part)) skip = true;
              if (!skip) u.Files.Add(f);
            }
            u.Files.Sort(StringComparer.OrdinalIgnoreCase);
            if (u.Files.Count > 0) Units.Add(u);
          }
        } catch (Exception ex) { Program.Log(ex); }
      }
      if (Units.Count == 0) return asms;

      cacheDir = CacheOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickAccess\\plugins");
      Directory.CreateDirectory(cacheDir);
      var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      string mainRef = MainRef(used);
      foreach (var u in Units) {
        try { var a = Build(u, mainRef, used); if (a != null) { u.Asm = a; asms.Add(a); } }
        catch (Exception ex) { u.Error = ex.Message; Program.Log(ex); }
      }
      // 清掉这次没用到的旧缓存
      try { foreach (string f in Directory.GetFiles(cacheDir)) if (!used.Contains(Path.GetFileName(f))) { try { File.Delete(f); } catch { } } } catch { }
      return asms;
    }

    // 编译时要引用主程序；主程序路径可能有中文，复制一份到缓存目录（纯英文路径）给编译器用
    static string MainRef(HashSet<string> used) {
      string name = "QuickAccess-" + typeof(Plugins).Module.ModuleVersionId.ToString("N").Substring(0, 12) + ".exe";
      string p = Path.Combine(cacheDir, name); used.Add(name);
      if (!File.Exists(p)) File.Copy(typeof(Plugins).Assembly.Location, p, true);
      return p;
    }

    static Assembly Build(Unit u, string mainRef, HashSet<string> used) {
      var sources = new List<string>();
      foreach (string f in u.Files) sources.Add(File.ReadAllText(f, Encoding.UTF8));   // 没有 BOM 也按 UTF-8 读

      // 接口版本
      int want = 0;
      foreach (string s in sources) { var m = Regex.Match(s, @"//\s*QuickAccess-API\s*:\s*(\d+)"); if (m.Success) { want = int.Parse(m.Groups[1].Value); break; } }
      if (want > ModuleApi.Version) { u.Error = "这个插件需要接口版本 " + want + "，当前程序是 " + ModuleApi.Version + "，请更新程序"; return null; }

      // 缓存键：源码 + 主程序版本 + 接口版本
      string key;
      using (var sha = SHA1.Create()) {
        var sb = new StringBuilder();
        sb.Append(ModuleApi.Version).Append('|').Append(typeof(Plugins).Module.ModuleVersionId).Append('|');
        for (int i = 0; i < sources.Count; i++) sb.Append(Path.GetFileName(u.Files[i])).Append('\0').Append(sources[i]).Append('\0');
        key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").Substring(0, 16).ToLowerInvariant();
      }
      string dll = Path.Combine(cacheDir, "p_" + key + ".dll"), err = Path.Combine(cacheDir, "p_" + key + ".err");
      used.Add(Path.GetFileName(dll)); used.Add(Path.GetFileName(err));

      if (File.Exists(err)) { u.Error = File.ReadAllText(err, Encoding.UTF8); u.FromCache = true; return null; }   // 上次就编译失败、源码没改：不再重试
      if (!File.Exists(dll)) {
        string fw = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
        var cp = new CompilerParameters {
          GenerateExecutable = false, GenerateInMemory = false, OutputAssembly = dll,
          TreatWarningsAsErrors = false, IncludeDebugInformation = false, CompilerOptions = "/optimize+ /nowarn:1591"
        };
        foreach (string r in new[] { "System.dll", "System.Core.dll", "System.Drawing.dll", "System.Windows.Forms.dll", "System.Xml.dll",
                                     "System.Web.Extensions.dll", "System.IO.Compression.dll", "System.IO.Compression.FileSystem.dll" }) {
          string full = Path.Combine(fw, r); cp.ReferencedAssemblies.Add(File.Exists(full) ? full : r);
        }
        cp.ReferencedAssemblies.Add(mainRef);
        CompilerResults res;
        using (var prov = new CSharpCodeProvider(new Dictionary<string, string> { { "CompilerVersion", "v4.0" } }))
          res = prov.CompileAssemblyFromSource(cp, sources.ToArray());
        var errs = new List<string>();
        foreach (CompilerError e in res.Errors) {
          if (e.IsWarning) continue;
          errs.Add(SourceName(u, e.FileName) + (e.Line > 0 ? " 第 " + e.Line + " 行" : "") + "：" + e.ErrorText + " (" + e.ErrorNumber + ")");
          if (errs.Count >= 8) { errs.Add("……"); break; }
        }
        if (errs.Count > 0 || !File.Exists(dll)) {
          string msg = "编译失败：\n  " + string.Join("\n  ", errs.ToArray());
          if (want > 0 && want < ModuleApi.Version) msg += "\n  （这个插件是按接口版本 " + want + " 写的，当前是 " + ModuleApi.Version + "，可能需要按新接口改一下）";
          try { File.Delete(dll); } catch { }
          try { File.WriteAllText(err, msg, Encoding.UTF8); } catch { }
          u.Error = msg; return null;
        }
      } else u.FromCache = true;
      return Assembly.Load(File.ReadAllBytes(dll));   // 读成字节再加载，不锁文件
    }

    // 编译器报的是临时文件名（xxx.0.cs、xxx.1.cs…），换回插件自己的文件名
    static string SourceName(Unit u, string tmp) {
      if (string.IsNullOrEmpty(tmp)) return u.Name;
      var m = Regex.Match(tmp, @"\.(\d+)\.cs$", RegexOptions.IgnoreCase);
      int i; if (m.Success && int.TryParse(m.Groups[1].Value, out i) && i < u.Files.Count) return Path.GetFileName(u.Files[i]);
      return u.Name;
    }

    public static Unit UnitOf(Assembly a) { foreach (var u in Units) if (u.Asm == a) return u; return null; }
  }

}
