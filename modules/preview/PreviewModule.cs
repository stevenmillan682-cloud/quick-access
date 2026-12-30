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

  // 文件预览：鼠标在面板某一行上停一会儿，旁边弹出预览窗（PDF 页面、图片、文字、表格、压缩包和文件夹里的文件列表）
  //  各种格式由 IPreviewer 负责（modules\preview\readers\），插件里写的 IPreviewer 也会自动用上。
  public partial class PreviewModule : ModuleBase, IHoverModule, IRowActionModule, ISettingsModule, ISelfTestModule {
    public override string Id { get { return "preview"; } }
    public override string Name { get { return "文件预览"; } }
    public override string Description { get { return "鼠标在一行上停一会儿，旁边弹出预览：PDF 和图片看页面（滚轮翻页），Word、Excel、PPT、文本看文字，压缩包和文件夹看里面的文件。不联网，预览关掉就释放内存"; } }
    public override int Order { get { return 450; } }
    public override bool DefaultOn { get { return false; } }

    PreviewForm form; List<IPreviewer> readers; int closedAt;
    static readonly string[][] Sizes = { new[] { "s", "小（400 × 540）", "400", "540" }, new[] { "m", "中（480 × 640）", "480", "640" }, new[] { "l", "大（600 × 800）", "600", "800" } };
    static readonly int[] Delays = { 800, 1000, 1500, 2000, 3000, 5000 };

    int Delay { get { int v; return int.TryParse(GetSetting("delay", "1500"), out v) && v >= 300 ? v : 1500; } }
    Size Logical {
      get { string k = GetSetting("size", "m"); foreach (var z in Sizes) if (z[0] == k) return new Size(int.Parse(z[2]), int.Parse(z[3])); return new Size(480, 640); }
    }

    public override void Start(App app) { base.Start(app); }
    public override void Stop() {
      if (form != null) { form.Close2(); form.Dispose(); form = null; }
      readers = null;
    }

    // 预览开着或刚关不到 1 秒时，换一行只等 0.4 秒（像提示框那样连着看）
    public int HoverDelay { get { return (form != null && form.Visible) || Environment.TickCount - closedAt < 1000 ? 400 : Delay; } }

    public void HoverStart(Row row, Rectangle rowOnScreen) { Show(row, rowOnScreen, false); }
    // 右键菜单里的「预览」
    public void AddActions(Row row, string tab, List<RowAction> actions) {
      if (row.Path == null || row.Kind == RowKind.Case || row.Kind == RowKind.Header || !row.Exists) return;
      var r = row;
      actions.Add(new RowAction { Id = "preview", Button = false, MenuText = "预览", Run = () => Show(r, App.Panel.ScreenRectOf(r), true) });
    }
    void Show(Row row, Rectangle rowOnScreen, bool stick) {
      if (row == null || string.IsNullOrEmpty(row.Path)) return;
      if (form == null || form.IsDisposed) form = new PreviewForm(App);
      form.VisibleChanged -= OnVis; form.VisibleChanged += OnVis;
      string path = row.Path;
      int g = form.Begin(path, rowOnScreen, Logical, stick);
      var list = Readers(); var f = form;
      System.Threading.ThreadPool.QueueUserWorkItem(_ => {
        PreviewDoc d = Load(list, path);
        App.Ui(() => { if (f.IsDisposed) d.Dispose(); else f.SetDoc(g, d); });
      });
    }
    void OnVis(object o, EventArgs e) { if (form != null && !form.Visible) closedAt = Environment.TickCount; }
    public bool HoverWheel(int delta) { if (form == null || !form.Visible) return false; form.Wheel(delta); return true; }
    public void HoverEnd() { if (form != null) form.AnchorGone(); }

    // 按优先级找第一个认识这种文件的读取器；出错就显示基本信息 + 原因
    public static PreviewDoc Load(List<IPreviewer> list, string path) {
      bool dir = Util.IsDir(path); string ext = dir ? "" : Path.GetExtension(path).ToLowerInvariant();
      if (!dir && !Util.IsFile(path)) return InfoPreviewer.Make(path, null);
      foreach (var r in list) {
        bool can = false;
        try { can = r.Can(path, ext, dir); } catch { }
        if (!can) continue;
        try { return r.Open(path); }
        catch (Exception ex) {
          var e = ex; while (e.InnerException != null) e = e.InnerException;
          if (e is IOException && !(e is FileNotFoundException)) return InfoPreviewer.Make(path, "文件正被别的程序占用，读不了：" + e.Message);
          return InfoPreviewer.Make(path, "预览失败：" + e.Message);
        }
      }
      return InfoPreviewer.Make(path, null);
    }

    // 主程序和插件里所有 IPreviewer，按 Priority 排
    public List<IPreviewer> Readers() {
      if (readers != null) return readers;
      var list = new List<IPreviewer>();
      var asms = new List<Assembly> { typeof(PreviewModule).Assembly };
      foreach (var u in Plugins.Units) if (u.Asm != null) asms.Add(u.Asm);
      foreach (var a in asms) {
        Type[] types; try { types = a.GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types; }
        foreach (var t in types) {
          if (t == null || t.IsAbstract || t.IsInterface || !typeof(IPreviewer).IsAssignableFrom(t) || t.GetConstructor(Type.EmptyTypes) == null) continue;
          try { list.Add((IPreviewer)Activator.CreateInstance(t)); } catch (Exception ex) { Program.Log(ex); }
        }
      }
      list.Sort((x, y) => x.Priority.CompareTo(y.Priority));
      return readers = list;
    }

    // ---- 设置页
    ComboBox cbDelay; RadioButton[] rbSize;
    public TabPage BuildPage(SettingsForm form) {
      var p = new TabPage("文件预览");
      p.Controls.Add(SettingsForm.Lbl("鼠标停多久后预览", 16, 18, 140));
      cbDelay = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(160, 14), Width = 100 };
      int cur = Delay, sel = 2;
      for (int i = 0; i < Delays.Length; i++) { cbDelay.Items.Add((Delays[i] / 1000.0).ToString("0.#") + " 秒"); if (Delays[i] == cur) sel = i; }
      cbDelay.SelectedIndex = sel; p.Controls.Add(cbDelay);
      p.Controls.Add(SettingsForm.Lbl("预览窗大小", 16, 58));
      rbSize = new RadioButton[Sizes.Length]; string sk = GetSetting("size", "m");
      for (int i = 0; i < Sizes.Length; i++) {
        rbSize[i] = new RadioButton { Text = Sizes[i][1], Location = new Point(16 + i * 160, 82), AutoSize = true, Checked = Sizes[i][0] == sk, Tag = Sizes[i][0] };
        p.Controls.Add(rbSize[i]);
      }
      p.Controls.Add(SettingsForm.Lbl(
        "· 预览出来后，鼠标还在那一行上时，滚轮用来翻预览（PDF 一格一页），不滚列表；也可以把鼠标移进预览窗里滚。\n" +
        "· 单击预览窗 = 打开文件。鼠标移开就关，内存随之释放。\n" +
        "· PDF 用 Windows 自带的 PDF 引擎显示真实页面；Word、Excel、PPT 只显示文字（不排版）；doc、xls、rar、7z 等只显示基本信息。\n" +
        "· 想支持别的格式，可以写插件（见源码里的 AGENTS.md）。", 16, 124, 500, 150, true));
      return p;
    }
    public void Commit() {
      SetSetting("delay", Delays[Math.Max(0, cbDelay.SelectedIndex)].ToString());
      foreach (var r in rbSize) if (r.Checked) SetSetting("size", (string)r.Tag);
    }
  }

}
