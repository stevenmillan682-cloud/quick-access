// QuickAccess-API: 1
//
// ================================================================ 插件模板：给面板加一栏
//
// 用法：
//   1. 把这个文件复制到 快速访问.exe 旁边的 plugins 文件夹（设置 → 模块 →「打开插件文件夹」），改个文件名。
//   2. 改下面的 Id（必须改，不能和别的模块重复）、Name、Description，再改成你要的功能。
//   3. 设置 → 模块 →「保存并重启」。出错时「模块」页最下面会用红字写出哪一行有问题。
//
// 这个例子演示了 4 种能力：
//   ITabModule        面板上加一栏「文件夹」，列出某个文件夹里的文件
//   IRowActionModule  每行加一个小按钮「复制文件名」，右键菜单里也有
//   ISettingsModule   设置窗口加一页，选要看的文件夹
//   ModuleBase        GetSetting / SetSetting 存取自己的设置
//
// 写法限制（系统自带编译器）：C# 5。不能用 $"..."、?.、=> 形式的属性或方法体、nameof。
// 能用的程序集：System、System.Core、System.Drawing、System.Windows.Forms、System.Xml、System.Web.Extensions、System.IO.Compression。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using QuickAccess;

namespace MyPlugins {   // 命名空间随便起

  public class FolderTabModule : ModuleBase, ITabModule, IRowActionModule, ISettingsModule {

    // ---- 基本信息（「模块」页上显示）
    public override string Id { get { return "example-folder"; } }   // 小写英文，存在设置里，定了以后别改
    public override string Name { get { return "文件夹栏（示例）"; } }
    public override string Description { get { return "面板上加一栏，列出一个文件夹里最近的文件。这是插件模板，照着改。"; } }
    public override int Order { get { return 800; } }               // 栏目顺序：越小越靠前（自带的：最近 100、案件 200、收到 300）
    // public override string Parent { get { return "receive"; } }  // 想挂在别的模块下面就写上级的 Id
    // public override bool DefaultOn { get { return false; } }    // 第一次用时默认关着

    string Folder {   // 自己的设置：存在 settings.json 的 moduleData 里
      get { return GetSetting("folder", Environment.GetFolderPath(Environment.SpecialFolder.Desktop)); }
      set { SetSetting("folder", value); }
    }

    // 启动、停止：要开定时器、监视文件夹之类的在这里做，Stop 里收拾干净（关掉模块时会调用）
    public override void Start(App app) { base.Start(app); }
    public override void Stop() { }

    // ---- ITabModule：面板上的一栏
    public string TabId { get { return "example-folder"; } }   // 不能是 pins
    public string TabTitle { get { return "文件夹"; } }
    public string[][] Filters { get { return new[] { new[] { "all", "全部" }, new[] { "doc", "文档" } }; } }   // 不要筛选就返回 null
    public string DefaultFilter { get { return "all"; } }
    public string Footer { get { return Folder; } }            // 面板底部的一行字
    public int Badge { get { return 0; } }                      // 栏目上的数字角标，0 = 不显示
    public string EmptyText(string filter, bool searching) { return searching ? "没有搜到" : "这个文件夹是空的，到设置里换一个"; }
    public void OnShow() { }                                    // 切到这一栏、或展开面板时调用
    public void OnEmptyClick() { App.ShowSettings(Id); }        // 点空白提示时：打开自己的设置页

    static readonly string[] DocExt = { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt" };

    public void BuildRows(TabBuilder b) {
      if (!Util.IsDir(Folder)) return;
      var files = new List<FileInfo>();
      try { files.AddRange(new DirectoryInfo(Folder).GetFiles()); } catch { return; }   // 没权限之类的别让它崩
      files.Sort((x, y) => y.LastWriteTime.CompareTo(x.LastWriteTime));
      int n = 0;
      foreach (var f in files) {
        if (b.Filter == "doc" && Array.IndexOf(DocExt, f.Extension.ToLowerInvariant()) < 0) continue;
        if (!b.Match(f.Name)) continue;                         // 搜索框：按这些字段匹配
        b.Group(f.LastWriteTime);                               // 按 3 小时 / 今天 / 昨天… 插分组标题
        var r = b.Item(f.FullName, Util.Rel(f.LastWriteTime));  // 文件行：图标、第二行由主程序补
        b.Add(r);
        if (++n >= 200) break;                                  // 别一次放太多行
      }
    }

    // ---- IRowActionModule：行上的小按钮 / 右键菜单。所有栏的行都会问一遍，自己判断要不要加
    public void AddActions(Row row, string tab, List<RowAction> actions) {
      if (row.Path == null || row.IsDir) return;
      string name = Path.GetFileName(row.Path);
      actions.Add(new RowAction {
        Id = "example-copy-name",          // 唯一，别和别的动作重名
        Glyph = "",                        // 图标字（Segoe MDL2 Assets），不会选就留空
        Fallback = "名",                   // 没有图标字时按钮上显示的字
        Tip = "复制文件名",                 // 鼠标停在按钮上的提示
        MenuText = "复制文件名",            // 右键菜单里的文字
        Button = true, Menu = true,        // 要不要显示成按钮 / 放进右键菜单
        Run = () => { try { Clipboard.SetText(name); } catch { } }
      });
    }

    // ---- ISettingsModule：设置窗口里的一页
    TextBox tbFolder;
    public TabPage BuildPage(SettingsForm form) {
      var p = new TabPage("文件夹栏");
      p.Controls.Add(SettingsForm.Lbl("要列出哪个文件夹：", 16, 16));
      tbFolder = new TextBox { Text = Folder, Location = new Point(16, 40), Width = 400 };
      var browse = new Button { Text = "选择…", Location = new Point(424, 38), Size = new Size(80, 26) };
      browse.Click += (o, e) => {
        using (var d = new FolderBrowserDialog()) { d.SelectedPath = tbFolder.Text; if (d.ShowDialog(form) == DialogResult.OK) tbFolder.Text = d.SelectedPath; }
      };
      p.Controls.Add(tbFolder); p.Controls.Add(browse);
      return p;
    }
    public void Commit() { Folder = tbFolder.Text.Trim(); }   // 点「保存」时调用
  }

}
