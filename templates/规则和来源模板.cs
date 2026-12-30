// QuickAccess-API: 1
//
// ================================================================ 插件模板：给「收到的文件」加规则、加来源
//
// 用法同 插件模板.cs：复制到 plugins 文件夹，改 Id，保存并重启。
// 两个模块都挂在「收到的文件」(receive) 下面：那个关掉，它们也停。

using System;
using System.Collections.Generic;
using System.IO;
using QuickAccess;

namespace MyPlugins {

  // 规则：文件名里有这些词就标出来（收到栏的「关注」筛选、悬浮球未读数、小卡片都按规则来）
  // 「关注规则」页默认是「类型对，并且有关键词或文献号」：类型不在勾选范围里的文件会被排除（it.Veto），这里的理由也不算
  public class WordRuleModule : ModuleBase, IRuleModule {
    public override string Id { get { return "example-rule"; } }
    public override string Name { get { return "合同、报价（示例规则）"; } }
    public override string Description { get { return "文件名含「合同」「报价」的标出来。这是插件模板，照着改。"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 380; } }

    static readonly string[] Words = { "合同", "报价" };

    // it.Path 完整路径，it.Source 来源名；ext 扩展名（小写带点）；text 文件名 + zip 里的文件名（压缩包模块打开时）
    public void Check(RecvItem it, string ext, string text) {
      foreach (var w in Words)
        if (text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) { it.Reasons.Add("示例：" + w); return; }   // 加一条理由就算命中
    }
  }

  // 来源：再监视一个文件夹
  public class FolderSourceModule : ModuleBase, ISourceModule {
    public override string Id { get { return "example-source"; } }
    public override string Name { get { return "文档\\收件（示例来源）"; } }
    public override string Description { get { return "监视「文档」下面的「收件」文件夹（没有这个文件夹就什么也不做）。这是插件模板，照着改。"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 340; } }

    public List<SourceDef> Detect() {
      var list = new List<SourceDef>();
      string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "收件");
      SourceDetect.Add(list, "example-source", "收件", dir);   // 文件夹不存在时自动跳过；会监视子文件夹
      return list;
    }
  }

}
