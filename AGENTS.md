# 给 AI 的说明（Codex、Claude Code、Cursor 等）

这是「快速访问」：Windows 上的一个悬浮球 + 面板小工具，用 C# WinForms 写，只依赖系统自带的 .NET Framework 4。
用户多半不会写代码，会用大白话提需求，比如「加一栏显示 XX」「收到 YY 文件时提醒我」。你的任务是把需求做成一个**模块**，测通后再交给用户。

目录结构和模块列表见 `README.md`。

## 先决定：做插件，还是改源码

- **默认做插件**：新功能写成 `plugins\` 里的一个 `.cs`。不用重新编译 exe，出错也不会影响主程序。
  从 `templates\插件模板.cs`（加一栏 + 行按钮 + 设置页）或 `templates\规则和来源模板.cs`（收到文件的规则、监视来源）复制一份改。
  插件文件夹在 `快速访问.exe` 旁边：`<exe 所在目录>\plugins\`。
- **只有这些情况才改 `core\` 或 `modules\`**：要改主程序已有的行为（面板外观、悬浮球、已有模块），或者插件接口不够用。
  改完要重新编译，并把新 exe 交给用户替换。

## 编译和测试（每次改完都要做）

```
build.cmd nopause                                        编译 + 自检，结果是 build\快速访问.exe
powershell -ExecutionPolicy Bypass -File build.ps1 -SelfTestOnly -Plugins <插件文件夹>   只自检，并加载这个文件夹里的插件
```

- 自检会在临时目录里启动程序，把所有模块（含 templates 里的模板和你指定的插件）全部打开。
  然后逐项检查：生成栏目内容、行按钮、设置页、逐个关掉再打开、退出。
  自检不碰用户的真实数据，也不和正在运行的快速访问冲突。
- 报告在 `build\selftest.txt`。退出码 0 = 全部通过。**有「失败」就继续改，别交差。**
- 插件编译错误会写明文件名和行号。
- 自检只能证明不崩、能跑。功能对不对，还要让用户在真实界面上点一下确认。

## 写代码的硬性限制

- **C# 5**（系统自带编译器）：不能用 `$"..."`、`?.`、`=>` 形式的属性或方法体、`nameof`、`out var`、元组、`is` 模式匹配。
- 只用 .NET Framework 4 自带的程序集，不能用 NuGet。主程序另外引用了 Windows 自带的 winmd（PDF 预览用），只在 `modules\preview\readers\PdfReader.cs` 里用。
  WinRT 只能直接用接口本身，不能用 `AsTask()`、`AsStream()` 这类扩展方法，也不能用 `Windows.Foundation.Size/Rect/Point`（它们要开发包，系统里没有）。插件能引用的：System、System.Core、System.Drawing、System.Windows.Forms、System.Xml、System.Web.Extensions（JSON 用 `JavaScriptSerializer`）、System.IO.Compression。
- 不要写 `using System.Threading;`，因为 `Timer` 会有歧义。需要时写全名 `System.Threading.Thread`。
- 源文件用 UTF-8 保存，中文没问题。
- 插件第一行写 `// QuickAccess-API: 1`（当前接口版本见 `core\Modules\ModuleApi.cs` 的 `ModuleApi.Version`）。

## 模块怎么写

一个模块 = 一个继承 `ModuleBase` 的类，会被自动发现，不用在任何地方登记。

- `Id`：小写英文、数字、`-`，**定了以后不要改**，因为用户的开关和设置按它存。不能和已有模块重复，自检会查。
  已有 Id：recent、cases、receive、wechat、wxwork、downloads、rules、people、pubno、card、zip、preview、search、newfiles、dialogjump、taskbar。
- `Name`、`Description`：显示在「设置 → 模块」页，用户靠它决定开不开，写清楚。
- `Parent`：挂在某个模块下面，上级关掉它也停。`Order`：排序，同时决定栏目顺序。
- `Start(App)` / `Stop()`：启动、停止。定时器、文件监视等在 `Stop` 里要全部收掉，因为用户随时可能在设置里关掉模块。
- `GetSetting(key, 默认值)` / `SetSetting(key, 值)`：模块自己的设置，字符串，存在 settings.json 的 `moduleData` 里。

能力接口，按需实现，定义和注释都在 `core\Modules\ModuleApi.cs`：

| 接口 | 作用 |
|---|---|
| `ITabModule` | 面板上加一栏：`BuildRows(TabBuilder b)` 里用 `b.Item(path, 右侧文字)` 生成行、`b.Add(row)` 加入，`b.Group(时间)` 加分组标题，`b.Match(...)` 处理搜索 |
| `ISortTabModule` | 继承 `ITabModule`，给栏目加底栏右侧排序切换菜单：`Sorts`（选项列表）、`CurSort`、`SetSort(id)` |
| `IRowActionModule` | 给行加小按钮 / 右键菜单：`AddActions(row, tab, list)` 里 `list.Add(new RowAction {...})`。所有栏的行都会调用，自己判断加不加。`tab` 是这一行所属的栏（全局搜索的结果是 `"search"`） |
| `ISettingsModule` | 设置窗口加一页：`BuildPage` 返回 `TabPage`，`Commit` 在点保存时把值写回 |
| `ISourceModule` | 给「收到的文件」加一个监视文件夹：`Detect()` 返回 `SourceDef` 列表，可用 `SourceDetect.Add(list, id, 名字, 路径)` |
| `IRuleModule` | 给「收到的文件」加关注规则：`Check(it, ext, text)` 命中就 `it.Reasons.Add("理由")`；只做说明用 `it.Tags`，要排除设 `it.Veto = true`。注意：「关注规则」默认是「类型对**并且**有关键词/文献号」，类型不对的文件会被 Veto，你的理由也不算 |
| `IAfterStart` | 依赖别的模块时用：所有模块启动完后调用 `AllStarted()` |
| `IHoverModule` | 鼠标在某一行上停留 `HoverDelay` 毫秒后调 `HoverStart(row, 屏幕位置)`；停留期间的滚轮先问 `HoverWheel`（返回 true 列表就不滚）；离开时 `HoverEnd` |
| `ISearchModule` | 搜索框有字时，面板在当前栏结果下面调 `AppendResults(b, shown)`：`b.Query` 是搜索词，`shown` 是已经列出的路径（别重复）。在界面线程上调用，要快；慢的放后台，有结果后调 `App.Panel.Rebuild()`，例子见 `modules\search\SearchModule.cs` |
| （文件变化通知） | 不是接口：全局搜索开着时，`SearchModule.FileEvent += (kind, path, old) => ...` 能收到索引范围内的新建(0)/删除(2)/改名(3) 事件。在监视线程上调用，只排队、别做慢活；模块要 `Parent = "search"`。例子见 `modules\newfiles\NewFilesModule.cs` |
| （不看的文件夹） | `App.Excluded(path)` 为 true 的文件，「收到」和「新增」都不提示；右键加排除用 `App.AskExclude(path, 不许排除的根目录)` |
| （悬浮球数字） | 栏的 `Badge` 会加进悬浮球上的数字（`App.RecountUnread()` 重新算；「收到」自己的数是 `App.RecvUnread`）。数字变了就调一次 `App.RecountUnread()` |
| `ISelfTestModule` | 模块自带的自检项：`SelfTest(临时文件夹, check)`，例子见 `modules\preview\PreviewSelfTest.cs` |

**让文件预览认识新格式**：写一个实现 `IPreviewer` 的类（不用是模块），放进插件就会被「文件预览」自动用上。
`Can(path, ext, isDir)` 说认不认识，`Open(path)` 在后台线程里返回 `PreviewDoc`。分页内容就设 `PageCount`，并重写 `RenderPage`；文字内容就填 `Paras`。要显示成文件列表（像面板里的行：图标、名字、第二行、右边时间，单击某一行打开它）就填 `Items`（`PreviewItem`），例子见文件夹预览 `FolderPreviewer`。
`Priority` 比自带的小（自带的是 100–400，兜底的是 1000），就会先问你的。定义在 `modules\preview\PreviewDoc.cs`。

主程序里可以直接用的：

- `App.Open(path)` 打开；`App.Reveal(path)` 在资源管理器里选中；`App.CopyPath(path)`；`App.Warn(消息)`。
- `App.AddPaths(路径列表)` 固定到「固定」栏；`App.ShowSettings(页 Id)` 打开设置；`App.Panel.Rebuild()` 刷新面板。
- `App.Ui(() => ...)`：**后台线程要改界面时必须用它切回界面线程。**
- `App.Cfg`：用户设置。`Cfg.Paths` 是固定的路径，`Cfg.Roots` 是项目文件夹，`Cfg.Noun` 是用户对项目的称呼（如「案件」）。
- `Util.IsDir`、`Util.IsFile`、`Util.Rel(时间)`（"3 分钟前"）、`Util.Match(搜索词, 字段...)`、`Util.Unique(路径)`（不覆盖的新文件名）。
- `Program.Log(异常)`：写到数据目录的 error.log。

## 别做的事

- 别动用户数据目录 `%APPDATA%\快速访问\` 里的文件格式。要存东西用 `GetSetting` / `SetSetting`，或在那里建自己的文件。
- 别在界面线程上做慢操作，比如扫大文件夹或联网，要放到 `System.Threading.ThreadPool` 里，再用 `App.Ui` 回来。
- 别让异常漏出去：读文件、访问网络都要 try/catch。一个模块出错不应该让整个程序崩。
- 不要默认删除、移动用户文件。真要做，先给预览，并且能撤销。
- 改了 `ModuleApi.cs` 里已有接口的签名，就是不兼容的改动，`ModuleApi.Version` 要 +1，README 里也要说明。只加新接口不算。
