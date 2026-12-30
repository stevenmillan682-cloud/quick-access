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

  // ================================================================ 模块接口
  // 每个功能是一个模块：继承 ModuleBase，按需再实现下面的能力接口。
  // 程序启动时自动找到所有模块（不用登记），在「设置 → 模块」里可以单独开关。
  // 新写模块的步骤见 src\AGENTS.md。

  public static class ModuleApi { public const int Version = 1; }   // 接口有不兼容的改动时 +1

  public interface IModule {
    string Id { get; }            // 唯一、不再改动，例如 "wechat"；设置里按它记开关
    string Name { get; }          // 显示名，例如 "微信"
    string Description { get; }   // 一句话说明，显示在「模块」页
    string Parent { get; }        // 上级模块 Id：上级关掉时本模块也不运行；没有就返回 null
    bool DefaultOn { get; }       // 第一次用时是否开启
    int Order { get; }            // 排序：「模块」页、面板栏目、设置页都按它从小到大
    void Start(App app);          // 开启时调用（启动时、或在设置里打开后）
    void Stop();                  // 关闭时调用：停掉计时器、文件监视等
  }

  public abstract class ModuleBase : IModule {
    protected App App;
    public abstract string Id { get; }
    public abstract string Name { get; }
    public virtual string Description { get { return ""; } }
    public virtual string Parent { get { return null; } }
    public virtual bool DefaultOn { get { return true; } }
    public virtual int Order { get { return 500; } }
    public virtual void Start(App app) { App = app; }
    public virtual void Stop() { }
    // 本模块自己的设置项（存在 settings.json 的 moduleData.<Id> 下）
    protected string GetSetting(string key, string def) { return App.Cfg.GetData(Id, key, def); }
    protected void SetSetting(string key, string value) { App.Cfg.SetData(Id, key, value); }
  }

  // ---- 能力：面板里的一个栏
  public interface ITabModule : IModule {
    string TabId { get; }
    string TabTitle { get; }
    string[][] Filters { get; }          // 栏右侧的筛选按钮 { {id, 文字}, ... }；不要就返回 null
    string DefaultFilter { get; }
    void BuildRows(TabBuilder b);        // 生成列表（b.Query 搜索词、b.Filter 当前筛选）
    void OnShow();                       // 切到本栏、或面板在本栏打开时
    string Footer { get; }               // 底栏提示
    string EmptyText(string filter, bool searching);
    int Badge { get; }                   // 栏标题上的红点（>0 显示）
    void OnEmptyClick();                 // 列表为空时点列表区
  }

  // ---- 能力：栏目支持切换排序（显示在底栏右侧，点击弹出菜单切换）
  public interface ISortTabModule : ITabModule {
    string[][] Sorts { get; }            // { {id, 文字}, ... }，例如 { "recv", "按收到时间" }
    string CurSort { get; }
    void SetSort(string id);
  }

  // ---- 能力：「收到」栏的文件来源
  public interface ISourceModule : IModule {
    List<SourceDef> Detect();            // 找本机上的文件夹，每次启动/改设置时调用
  }

  // ---- 能力：鼠标在面板的某一行上停留（文件预览就是用它做的，见 modules\preview）
  public interface IHoverModule : IModule {
    int HoverDelay { get; }                            // 停留多少毫秒后调用 HoverStart
    void HoverStart(Row row, Rectangle rowOnScreen);   // 鼠标在这一行上停够了；rowOnScreen 是这一行在屏幕上的位置
    bool HoverWheel(int delta);                        // 停留期间滚了滚轮：返回 true 表示自己用掉了，列表就不滚
    void HoverEnd();                                   // 鼠标离开这一行、点了它、或面板收起
  }

  // ---- 能力：模块自带的自检项（selftest 时调用；tempDir 是可以随便写的临时文件夹）
  //      check("检查什么", () => { ...出错就抛异常...; return "补充说明或 null"; })
  // ---- 能力：全局搜索。搜索框有字时，面板在当前栏结果下面调用它追加结果（shown 是已经列出的路径，别重复）。
  //      在界面线程上调用，要快：慢的活放后台，有结果后调 App.Panel.Rebuild() 再来一次（见 modules\search）
  public interface ISearchModule : IModule {
    void AppendResults(TabBuilder b, HashSet<string> shown);
  }

  public interface ISelfTestModule : IModule {
    void SelfTest(string tempDir, Action<string, Func<string>> check);
  }

  // ---- 能力：所有模块都启动完以后再做的事（依赖别的模块时用，比如「收到」要等来源、规则模块都起来）
  //      每次应用设置后都会调用一次（启动时、保存设置后），对正在运行的模块
  public interface IAfterStart : IModule {
    void AllStarted();
  }

  // ---- 能力：「收到」栏的关注规则
  public interface IRuleModule : IModule {
    // ext 扩展名（小写带点），text 文件名 + zip 里的文件名。
    // 命中就往 it.Reasons 里加理由（有一条就算关注）；只想补充说明用 it.Tags；要排除这个文件设 it.Veto = true
    void Check(RecvItem it, string ext, string text);
  }

  // ---- 能力：列表行上的小按钮 / 右键菜单项
  public class RowAction {
    public string Id, Glyph, Fallback, Tip, MenuText;
    public bool Button = true, Menu = true, Enabled = true, Done;   // Button 行内按钮 / Menu 右键菜单；Done：已完成（按钮高亮、不可点）
    public Action Run;
  }
  public interface IRowActionModule : IModule {
    void AddActions(Row row, string tab, List<RowAction> actions);
  }

  // ---- 能力：设置窗口里自己的一页
  public interface ISettingsModule : IModule {
    TabPage BuildPage(SettingsForm form);   // 页面大小约 540×430
    void Commit();                          // 点「保存」时把页面上的值写回设置
  }

  // ---- 构建列表用的工具
  public class TabBuilder {
    PanelForm panel; string lastGroup;
    public readonly List<Row> Rows = new List<Row>();
    public string Query, Filter, Tab;
    public TabBuilder(PanelForm p, string tab, string query, string filter) { panel = p; Tab = tab; Query = query; Filter = filter; }
    public Row Item(string path, string right) { return panel.ItemRow(path, right); }   // 文件/文件夹行（自动取图标、所属项目）
    public Row Sub(string path, string name, string right, bool dir) { return panel.SubRow(path, name, right, dir); }   // 缩进的子行
    public void Add(Row r) { r.Tab = Tab; Rows.Add(r); }
    public void Header(string text) { Rows.Add(panel.Header(text)); }
    public void Group(DateTime t) { string g = Util.Group(t); if (g != lastGroup) { Header(g); lastGroup = g; } }   // 按 3 小时/今天/昨天… 分组
    public bool IsExpanded(string key) { return panel.IsExpanded(key); }
    public bool Match(params string[] fields) { return Util.Match(Query, fields); }
  }

  // ================================================================ 模块管理
  public class Modules {
    App app;
    public readonly List<IModule> All = new List<IModule>();
    readonly HashSet<string> running = new HashSet<string>();
    public readonly List<string> LoadErrors = new List<string>();

    public readonly Dictionary<string, string> PluginOf = new Dictionary<string, string>();   // 模块 Id → 来自哪个插件（内置模块不在里面）

    public Modules(App a) {
      app = a;
      Discover(typeof(Modules).Assembly, null);   // 自动发现：所有实现 IModule 的非抽象类
      foreach (var asm in Plugins.LoadAll(app.Cfg.Dir)) Discover(asm, Plugins.UnitOf(asm));   // plugins 文件夹里的
      foreach (var u in Plugins.Units) if (u.Error != null) LoadErrors.Add("插件 " + u.Name + " " + u.Error);
      All.Sort((x, y) => x.Order != y.Order ? x.Order.CompareTo(y.Order) : string.CompareOrdinal(x.Id, y.Id));
    }

    void Discover(Assembly asm, Plugins.Unit unit) {
      string from = unit == null ? "" : "插件 " + unit.Name + " 里的 ";
      Type[] types;
      try { types = asm.GetTypes(); }
      catch (ReflectionTypeLoadException ex) {
        var r = new List<Type>(); foreach (var t in ex.Types) if (t != null) r.Add(t); types = r.ToArray();
        LoadErrors.Add(from + "部分类型加载失败：" + (ex.LoaderExceptions.Length > 0 ? ex.LoaderExceptions[0].Message : ex.Message));
      }
      int found = 0;
      foreach (var t in types) {
        if (t.IsAbstract || t.IsInterface || !typeof(IModule).IsAssignableFrom(t)) continue;
        found++;
        IModule m;
        try { m = (IModule)Activator.CreateInstance(t); }
        catch (Exception ex) { LoadErrors.Add(from + t.Name + "：" + (ex.InnerException ?? ex).Message); continue; }
        string id = null;
        try { id = m.Id; } catch { }
        if (string.IsNullOrEmpty(id)) { LoadErrors.Add(from + t.Name + "：Id 是空的"); continue; }
        if (Get(id) != null) { LoadErrors.Add(from + t.Name + "：Id「" + id + "」和已有模块重复，没有加载"); continue; }
        All.Add(m);
        if (unit != null) PluginOf[id] = unit.Name;
      }
      if (unit != null && found == 0) LoadErrors.Add("插件 " + unit.Name + " 里没有找到模块（需要一个继承 ModuleBase 的类）");
    }

    public IModule Get(string id) { foreach (var m in All) if (m.Id == id) return m; return null; }
    // 设置里的开关（不看上级）
    public bool Wanted(string id) { var m = Get(id); if (m == null) return false; bool on; return app.Cfg.ModuleOn.TryGetValue(id, out on) ? on : m.DefaultOn; }
    // 真正在运行：自己开 + 所有上级都开
    public bool IsOn(string id) {
      var m = Get(id); int guard = 0;
      while (m != null && guard++ < 20) { if (!Wanted(m.Id)) return false; m = m.Parent == null ? null : Get(m.Parent); }
      return guard > 0 && guard < 20;
    }
    public List<T> Active<T>() where T : class {
      var r = new List<T>();
      foreach (var m in All) { var t = m as T; if (t != null && running.Contains(m.Id)) r.Add(t); }
      return r;
    }
    public void Set(string id, bool on) { app.Cfg.ModuleOn[id] = on; }
    public bool IsRunning(string id) { return running.Contains(id); }

    // 按开关启动 / 停止（启动时和保存设置后调用）
    public void Apply() {
      for (int i = All.Count - 1; i >= 0; i--) { var m = All[i]; if (running.Contains(m.Id) && !IsOn(m.Id)) { Safe(m, false); running.Remove(m.Id); } }
      foreach (var m in All) if (!running.Contains(m.Id) && IsOn(m.Id)) { if (Safe(m, true)) running.Add(m.Id); }
      foreach (var m in All) {
        var a = m as IAfterStart;
        if (a == null || !running.Contains(m.Id)) continue;
        try { a.AllStarted(); } catch (Exception ex) { LoadErrors.Add(m.Name + " 启动失败：" + ex.Message); Program.Log(ex); }
      }
    }
    public void StopAll() { for (int i = All.Count - 1; i >= 0; i--) if (running.Contains(All[i].Id)) Safe(All[i], false); running.Clear(); }
    bool Safe(IModule m, bool start) {
      try { if (start) m.Start(app); else m.Stop(); return true; }
      catch (Exception ex) { LoadErrors.Add(m.Name + (start ? " 启动失败：" : " 停止失败：") + ex.Message); Program.Log(ex); return false; }
    }
  }

}
