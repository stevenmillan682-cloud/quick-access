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

  // 关注规则：按人。名单里每个人配几个词（案号、项目名…），文件名或 zip 里的文件名含这些词，就标成这个人发来的，
  //  提示卡片写「张三给你发了文件」。微信、企业微信不在文件上记发件人（文件按月份混放在一个文件夹里），所以只能按文件名认。
  public class PersonRule : ModuleBase, IRuleModule, ISettingsModule, ISelfTestModule {
    TextBox tbList; CheckBox cbOnly;
    public override string Id { get { return "people"; } }
    public override string Name { get { return "按人关注"; } }
    public override string Description { get { return "给常发文件的人建个名单（张三：蓝海项目 A123），文件名含这些词就标成张三发来的，提示「张三给你发了文件」。可以设成只提示名单里的人。微信不在文件上记发件人，所以是按文件名认"; } }
    public override string Parent { get { return "receive"; } }
    public override int Order { get { return 355; } }

    // 名单：一行一个人「名字：词 词 词」（冒号、等号都行）
    public static List<KeyValuePair<string, string[]>> Parse(string s) {
      var r = new List<KeyValuePair<string, string[]>>();
      foreach (var raw in (s ?? "").Split('\n')) {
        string line = raw.Trim(); if (line.Length == 0) continue;
        int k = line.IndexOfAny(new[] { '：', ':', '=' }); if (k <= 0) continue;
        string name = line.Substring(0, k).Trim();
        var words = line.Substring(k + 1).Split(new[] { ' ', ',', '，', '、', ';', '；', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (name.Length > 0 && words.Length > 0) r.Add(new KeyValuePair<string, string[]>(name, words));
      }
      return r;
    }
    public static string Who(List<KeyValuePair<string, string[]>> people, string text) {
      foreach (var p in people) foreach (var w in p.Value) if (Util.Contains(text, w)) return p.Key;
      return null;
    }
    string cacheSrc; List<KeyValuePair<string, string[]>> cache = new List<KeyValuePair<string, string[]>>();
    List<KeyValuePair<string, string[]>> People() {
      string s = GetSetting("list", "");
      if (s != cacheSrc) { cache = Parse(s); cacheSrc = s; }
      return cache;
    }

    public void Check(RecvItem it, string ext, string text) {
      var people = People();
      string who = Who(people, text);
      if (who != null) { it.Person = who; it.Reasons.Add(who); }
      else if (people.Count > 0 && GetSetting("only", "0") == "1") it.Veto = true;   // 只提示名单里的人
    }

    public TabPage BuildPage(SettingsForm form) {
      var p = new TabPage("关注的人");
      p.Controls.Add(SettingsForm.Lbl("一行一个人：名字，冒号，再写这个人发的文件名里常有的词（空格分开），比如案号、项目名、客户名。文件名或 zip 里的文件名含这些词，就标成这个人发来的。", 16, 12, 500, 54));
      tbList = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Location = new Point(16, 70), Size = new Size(498, 150), Text = (GetSetting("list", "") ?? "").Replace("\r", "").Replace("\n", "\r\n") };
      p.Controls.Add(tbList);
      p.Controls.Add(SettingsForm.Lbl("例：张三：蓝海项目 A123 报价", 16, 226, 500, 20, true));
      cbOnly = new CheckBox { Text = "只提示名单里这些人的文件（别的文件不算关注，在「收到 → 全部」里还能看到）", Location = new Point(16, 254), AutoSize = true, Checked = GetSetting("only", "0") == "1" };
      p.Controls.Add(cbOnly);
      p.Controls.Add(SettingsForm.Lbl("说明：微信、企业微信都不在文件上记是谁发的，收到的文件按月份放在同一个文件夹里，所以这里是按文件名认人。同一个人发来的东西，案号、项目名一般是固定的，写这些词最准。", 16, 288, 500, 60, true));
      return p;
    }
    public void Commit() {
      var lines = new List<string>();
      foreach (var raw in tbList.Text.Replace("\r", "").Split('\n')) if (raw.Trim().Length > 0) lines.Add(raw.Trim());
      SetSetting("list", string.Join("\n", lines.ToArray()));
      SetSetting("only", cbOnly.Checked ? "1" : "0");
    }

    public void SelfTest(string tempDir, Action<string, Func<string>> check) {
      check("按人：名单解析、按文件名认人", () => {
        var ppl = Parse("张三：蓝海项目 A123 报价\r\n小王=期限监控,OA\n没有冒号的行\n空词：");
        if (ppl.Count != 2) throw new Exception("应解析出 2 个人，实际 " + ppl.Count);
        if (Who(ppl, "蓝海项目报价单-2026.12.17") != "张三") throw new Exception("没认出张三");
        if (Who(ppl, "新申请及OA-期限监控案件列表") != "小王") throw new Exception("没认出小王");
        if (Who(ppl, "无关的文件") != null) throw new Exception("无关文件认成了人");
        return null;
      });
      check("不看的文件夹：子文件夹也排除，名字相近的不误伤", () => {
        var ex = new List<string> { @"D:\收件\垃圾" };
        if (!Util.UnderAny(@"D:\收件\垃圾\a.pdf", ex) || !Util.UnderAny(@"D:\收件\垃圾\子\b.pdf", ex)) throw new Exception("该排除的没排除");
        if (Util.UnderAny(@"D:\收件\垃圾箱\a.pdf", ex) || Util.UnderAny(@"D:\收件\a.pdf", ex)) throw new Exception("误排除了");
        return null;
      });
    }
  }

}
