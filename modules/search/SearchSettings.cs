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

  public partial class SearchModule : ISelfTestModule {
    // ---- 设置页：索引哪些文件夹
    ListBox lbRoots; Label lbStatus; bool rootsChanged, useDefault;
    public TabPage BuildPage(SettingsForm form) {
      var p = new TabPage("全局搜索"); rootsChanged = false; useDefault = false;
      p.Controls.Add(SettingsForm.Lbl("在这些文件夹（含子文件夹）里按名字搜：", 16, 16));
      lbRoots = new ListBox { Location = new Point(16, 40), Size = new Size(400, 170), HorizontalScrollbar = true };
      foreach (var r in Roots()) lbRoots.Items.Add(r);
      p.Controls.Add(lbRoots);
      var add = new Button { Text = "添加…", Location = new Point(424, 40), Size = new Size(90, 28) };
      add.Click += (o, e) => {
        using (var d = new FolderBrowserDialog { Description = "加一个要搜索的文件夹" })
          if (d.ShowDialog(form) == DialogResult.OK && !lbRoots.Items.Contains(d.SelectedPath)) { lbRoots.Items.Add(d.SelectedPath); rootsChanged = true; useDefault = false; }
      };
      var del = new Button { Text = "移除", Location = new Point(424, 74), Size = new Size(90, 28) };
      del.Click += (o, e) => { if (lbRoots.SelectedIndex >= 0) { lbRoots.Items.RemoveAt(lbRoots.SelectedIndex); rootsChanged = true; useDefault = false; } };
      var reset = new Button { Text = "恢复默认", Location = new Point(424, 108), Size = new Size(90, 28) };
      reset.Click += (o, e) => { lbRoots.Items.Clear(); foreach (var r in DefaultRoots()) lbRoots.Items.Add(r); rootsChanged = true; useDefault = true; };
      var now = new Button { Text = "立即重建索引", Location = new Point(16, 220), Size = new Size(120, 28) };
      now.Click += (o, e) => { Rebuild(); lbStatus.Text = status; };
      p.Controls.Add(add); p.Controls.Add(del); p.Controls.Add(reset); p.Controls.Add(now);
      lbStatus = SettingsForm.Lbl(status, 146, 226, 370, 20, true); p.Controls.Add(lbStatus);
      p.Controls.Add(SettingsForm.Lbl(
        "· 只按文件名搜，不搜文件内容。隐藏文件、.git、node_modules、缓存之类的文件夹会跳过。\n" +
        "· 多个词用空格隔开，都要命中；最后一个词要在名字里，前面的可以是上级文件夹，比如「001 权要」。\n" +
        "· 拼音首字母：wxxg → 无效宣告，多音字几种读音都算。\n" +
        "· 新文件会自动加进来；每 12 小时在后台重扫一遍。索引存在本机，不联网。", 16, 262, 500, 100, true));
      return p;
    }
    public void Commit() {
      if (!rootsChanged) return;
      var list = new List<string>(); foreach (var x in lbRoots.Items) list.Add((string)x);
      SetSetting("roots", useDefault ? null : string.Join("|", list.ToArray()));   // null = 跟着默认走（项目文件夹变了也会跟着变）
      Rebuild();
    }

    // ---- 自检：临时文件夹里造一些文件，建索引、搜、存缓存再加载、监视新文件
    public void SelfTest(string dir, Action<string, Func<string>> check) {
      string root = Path.Combine(dir, "案件");
      Directory.CreateDirectory(Path.Combine(root, "001 示例项目", "权利要求"));
      Directory.CreateDirectory(Path.Combine(root, "040 外观", ".git"));
      Directory.CreateDirectory(Path.Combine(root, "node_modules"));
      foreach (var f in new[] { "001 示例项目\\无效宣告请求书-初稿.docx", "001 示例项目\\权利要求\\权要对比表.xlsx", "001 示例项目\\CN100000000A.pdf",
                                "040 外观\\外观评估报告.docx", "040 外观\\.git\\config", "node_modules\\无效.js", "长城汽车.txt" })
        File.WriteAllText(Path.Combine(root, f), "x");
      var ix = new FileIndex(new List<string> { root });
      check("建索引（跳过 .git、node_modules）", () => { ix.Scan(() => false); Need(ix.Count == 9, "应有 9 项（根+3 个文件夹+5 个文件），实际 " + ix.Count); return null; });
      Func<string, string> top = q => { var h = ix.Search(q, 10, null, () => false); return h.Count == 0 ? "" : Path.GetFileName(h[0].Path); };
      Func<string, int> cnt = q => ix.Search(q, 50, null, () => false).Count;
      check("按名字", () => { Need(top("请求书") == "无效宣告请求书-初稿.docx", "得到 " + top("请求书")); return null; });
      check("拼音首字母", () => { Need(top("wxxg") == "无效宣告请求书-初稿.docx", "wxxg 得到 " + top("wxxg")); Need(top("qydb") == "权要对比表.xlsx", "qydb 得到 " + top("qydb")); return null; });
      check("多音字", () => { Need(top("cc") == "长城汽车.txt" && top("zc") == "长城汽车.txt", "长城：cc→" + top("cc") + " zc→" + top("zc")); return null; });
      check("上级文件夹 + 名字", () => { Need(cnt("001 docx") == 1 && top("001 docx") == "无效宣告请求书-初稿.docx", "001 docx 得到 " + cnt("001 docx") + " 个"); Need(cnt("040 请求书") == 0, "040 请求书 不该有结果"); return null; });
      check("不搜隐藏和跳过的文件夹", () => { Need(cnt("config") == 0, ".git 里的被搜到了"); Need(cnt("无效") == 1, "node_modules 里的被搜到了：" + cnt("无效")); return null; });
      check("完全相同的排最前", () => { Need(top("CN100000000A") == "CN100000000A.pdf", "得到 " + top("CN100000000A")); return null; });
      check("删掉的文件不显示", () => { File.Delete(Path.Combine(root, "长城汽车.txt")); Need(cnt("长城") == 0, "删掉的还在"); return null; });
      string cache = Path.Combine(dir, "ix.bin");
      check("缓存：存了再读", () => { ix.Save(cache); var y = FileIndex.Load(cache, new List<string> { root }); Need(y != null && y.Count == ix.Count, "读回来的条数不对"); Need(y.Search("wxxg", 5, null, () => false).Count == 1, "读回来后搜不到");
        Need(FileIndex.Load(cache, new List<string> { dir }) == null, "范围变了应该重建"); return new FileInfo(cache).Length + " 字节"; });
      check("新文件、新文件夹加进来", () => {
        string nd = Path.Combine(root, "044 新案"); Directory.CreateDirectory(nd); File.WriteAllText(Path.Combine(nd, "检索报告.pdf"), "x");
        ix.Apply(new[] { nd }, new string[0], new string[0]); var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < 3000 && cnt("检索报告") == 0) System.Threading.Thread.Sleep(50);
        Need(cnt("检索报告") == 1, "新文件夹里的文件没加进来"); return null; });
      check("改名、删除、修改时间同步进索引", () => {
        string a = Path.Combine(root, "001 示例项目", "CN100000000A.pdf"), b2 = Path.Combine(root, "001 示例项目", "目标专利.pdf");
        File.Move(a, b2); ix.Apply(new[] { b2 }, new string[0], new[] { a });
        Need(cnt("CN100000000A") == 0 && cnt("目标专利") == 1, "改名后：旧名 " + cnt("CN100000000A") + " 新名 " + cnt("目标专利"));
        File.SetLastWriteTimeUtc(b2, new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc)); ix.Apply(new string[0], new[] { b2 }, new string[0]);
        var h = ix.Search("目标专利", 5, null, () => false); Need(h.Count == 1 && new DateTime(h[0].MTime, DateTimeKind.Utc).Year == 2020, "修改时间没更新");
        ix.Apply(new[] { b2 }, new string[0], new string[0]); Need(cnt("目标专利") == 1, "重复新建出了两条");
        string dd = Path.Combine(root, "040 外观"); Directory.Delete(dd, true); ix.Apply(new string[0], new string[0], new[] { dd });
        Need(cnt("外观") == 0 && cnt("评估报告") == 0, "删掉的文件夹和里面的还在");
        ix.Save(cache); var y = FileIndex.Load(cache, new List<string> { root });
        Need(y.Search("评估报告", 5, null, () => false).Count == 0 && y.Search("目标专利", 5, null, () => false).Count == 1, "存缓存再读后不对");
        return null; });
      check("范围：去重、去掉包含在别的范围里的", () => {
        var r = Normalize(new List<string> { root, Path.Combine(root, "001 示例项目"), root + "\\", Path.Combine(dir, "不存在") });
        Need(r.Count == 1, "得到 " + string.Join(" ; ", r.ToArray())); return null; });
      // 接到面板上：搜索框有字时追加结果
      check("面板里显示搜索结果", () => {
        index = ix; doneQuery = null;
        var b = new TabBuilder(App.Panel, "pins", "wxxg", null);
        AppendResults(b, new HashSet<string>());
        var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < 3000 && doneQuery != "wxxg") { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
        b = new TabBuilder(App.Panel, "pins", "wxxg", null); AppendResults(b, new HashSet<string>());
        Need(b.Rows.Count == 2 && b.Rows[1].Path.EndsWith("无效宣告请求书-初稿.docx"), "行数 " + b.Rows.Count);
        index = null; return b.Rows[0].Name; });
    }
    static void Need(bool ok, string msg) { if (!ok) throw new Exception(msg); }
  }

}
