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

  // 关注规则：按文件类型、按关键词（文件名或 zip 里的文件名含有就算）
  public class TypeKeywordRule : ModuleBase, IRuleModule, ISettingsModule {
    TextBox tbKeywords; Dictionary<string, CheckBox> typeBoxes;
    public static readonly Dictionary<string, string[]> TypeExt = new Dictionary<string, string[]> {
      { "pdf", new[] { ".pdf" } }, { "archive", new[] { ".zip", ".rar", ".7z" } },
      { "word", new[] { ".doc", ".docx", ".wps" } }, { "excel", new[] { ".xls", ".xlsx", ".et", ".csv" } },
      { "ppt", new[] { ".ppt", ".pptx", ".dps" } }, { "web", new[] { ".html", ".htm", ".mht" } },
      { "image", new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff" } }, { "text", new[] { ".txt", ".md" } },
    };
    public static readonly string[][] TypeNames = {
      new[] { "pdf", "PDF" }, new[] { "archive", "压缩包" }, new[] { "word", "Word" }, new[] { "excel", "表格" },
      new[] { "ppt", "PPT" }, new[] { "web", "网页" }, new[] { "image", "图片" }, new[] { "text", "文本" } };

    public override string Id { get { return "rules"; } }
    public override string Name { get { return "按类型和关键词关注"; } }
    public override string Description { get { return "按文件类型（PDF、压缩包…）和文件名里的关键词标出关注的文件；默认两者都满足才算"; } }

    // 组合方式：and = 类型对、且文件名有关键词（或文献号等其他规则命中）才算；or = 满足任一就算
    bool All { get { return GetSetting("combine", "and") != "or"; } }
    RadioButton rbAnd, rbOr;
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 350; } }

    public void Check(RecvItem it, string ext, string text) {
      var cfg = App.Cfg;
      string type = null;
      foreach (var tkey in cfg.Types) {
        string[] exts; if (!TypeExt.TryGetValue(tkey, out exts) || Array.IndexOf(exts, ext) < 0) continue;
        foreach (var tn in TypeNames) if (tn[0] == tkey) type = tn[1];
      }
      if (All) {   // 都满足：类型只是门槛（没选任何类型 = 不限类型），关键词、文献号等才算命中
        if (type != null) it.Tags.Add(type);
        else if (cfg.Types.Count > 0) it.Veto = true;
      } else if (type != null) it.Reasons.Add(type);
      foreach (var kw in cfg.Keywords) if (kw.Length > 0 && Util.Contains(text, kw)) it.Reasons.Add("关键词：" + kw);
    }

    public TabPage BuildPage(SettingsForm form) {
      var cfg = App.Cfg;
      var p = new TabPage("关注规则");
      p.Controls.Add(SettingsForm.Lbl("关注的类型", 16, 16));
      typeBoxes = new Dictionary<string, CheckBox>();
      int x = 16, y = 40;
      foreach (var tn in TypeNames) {
        var cb = new CheckBox { Text = tn[1], Location = new Point(x, y), AutoSize = true, Checked = cfg.Types.Contains(tn[0]) };
        typeBoxes[tn[0]] = cb; p.Controls.Add(cb);
        x += 92; if (x > 420) { x = 16; y += 26; }
      }
      p.Controls.Add(SettingsForm.Lbl("关注的关键词（空格或逗号分隔，文件名或 zip 里的文件名含有就算）", 16, 110));
      tbKeywords = new TextBox { Text = string.Join(" ", cfg.Keywords.ToArray()), Location = new Point(16, 134), Width = 498 };
      p.Controls.Add(tbKeywords);
      p.Controls.Add(SettingsForm.Lbl("怎么算关注", 16, 176));
      rbAnd = new RadioButton { Text = "类型对，并且文件名里有关键词或文献号（推荐）", Location = new Point(16, 200), AutoSize = true, Checked = All };
      rbOr = new RadioButton { Text = "满足任一条就算（类型对，或有关键词，或有文献号）", Location = new Point(16, 226), AutoSize = true, Checked = !All };
      p.Controls.Add(rbAnd); p.Controls.Add(rbOr);
      p.Controls.Add(SettingsForm.Lbl("一个类型都不勾 = 不限类型。zip 里的文件名需要打开「模块」页的「压缩包」才会检查；rar、7z 只看外面的文件名。专利文献号识别在「模块」页单独开关。", 16, 260, 500, 56, true));
      return p;
    }
    public void Commit() {
      var cfg = App.Cfg;
      cfg.Types = new List<string>(); foreach (var kv in typeBoxes) if (kv.Value.Checked) cfg.Types.Add(kv.Key);
      SetSetting("combine", rbOr.Checked ? "or" : "and");
      cfg.Keywords = new List<string>();
      foreach (var k in tbKeywords.Text.Split(new[] { ' ', ',', '，', '、', ';', '；' }, StringSplitOptions.RemoveEmptyEntries)) if (!cfg.Keywords.Contains(k)) cfg.Keywords.Add(k);
    }
  }

}
