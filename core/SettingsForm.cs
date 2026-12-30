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

  // ---------------------------------------------------------------- 设置窗口
  // 固定两页：常规、模块；后面每个开着的 ISettingsModule 各一页（如 项目文件夹、收到的文件、关注规则）
  public class SettingsForm : Form {
    App app; Config cfg;
    CheckBox cbAutoStart; RadioButton rbBall, rbBar;
    TabControl tabs;
    Dictionary<string, CheckBox> modBoxes = new Dictionary<string, CheckBox>();
    List<ISettingsModule> pages = new List<ISettingsModule>();
    public string OpenNext;   // 保存后接着打开哪一页：刚勾上的模块有自己的设置页时（比如全局搜索，让人看一眼搜哪些文件夹）

    public SettingsForm(App a, string page) {
      app = a; cfg = a.Cfg;
      Text = "快速访问 · 设置"; Font = new Font("Microsoft YaHei UI", 9f);
      FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
      StartPosition = FormStartPosition.CenterScreen; TopMost = true; ShowInTaskbar = true;
      AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(560, 520);
      try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

      tabs = new TabControl(); tabs.Location = new Point(10, 10); tabs.Size = new Size(540, 460);
      var general = PageGeneral(); general.Tag = "general"; tabs.TabPages.Add(general);
      var mods = PageModules(); mods.Tag = "modules"; tabs.TabPages.Add(mods);
      foreach (var m in app.Modules.Active<ISettingsModule>()) {
        try { var tp = m.BuildPage(this); if (tp == null) continue; tp.Tag = m.Id; tabs.TabPages.Add(tp); pages.Add(m); }
        catch (Exception ex) { Program.Log(ex); }
      }
      foreach (TabPage tp in tabs.TabPages) if ((string)tp.Tag == page) tabs.SelectedTab = tp;
      Controls.Add(tabs);

      var ok = new Button { Text = "保存", Location = new Point(370, 480), Size = new Size(85, 30), DialogResult = DialogResult.None };
      var cancel = new Button { Text = "取消", Location = new Point(465, 480), Size = new Size(85, 30), DialogResult = DialogResult.Cancel };
      ok.Click += (o, e) => { if (Commit()) { DialogResult = DialogResult.OK; Close(); } };
      Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;
    }

    // 模块的设置页也用它摆文字
    public static Label Lbl(string text, int x, int y, int w = 500, int h = 20, bool dim = false) {
      var l = new Label { Text = text, Location = new Point(x, y), Size = new Size(w, h) };
      if (dim) l.ForeColor = Color.DimGray;
      return l;
    }

    TabPage PageGeneral() {
      var p = new TabPage("常规"); p.Padding = new Padding(12);
      cbAutoStart = new CheckBox { Text = "开机自动启动", Location = new Point(16, 18), AutoSize = true, Checked = File.Exists(Shell.StartupLink) };
      p.Controls.Add(cbAutoStart);
      p.Controls.Add(Lbl("显示方式", 16, 58));
      bool bar = app.Modules.IsOn("taskbar");
      rbBall = new RadioButton { Text = "悬浮球", Location = new Point(32, 82), AutoSize = true, Checked = cfg.Mode != "bar" || !bar };
      rbBar = new RadioButton { Text = "缩到任务栏", Location = new Point(140, 82), AutoSize = true, Checked = cfg.Mode == "bar" && bar, Enabled = bar };
      p.Controls.Add(rbBall); p.Controls.Add(rbBar);
      if (!bar) p.Controls.Add(Lbl("（「模块」页里打开「任务栏按钮」后可选）", 250, 84, 260, 20, true));
      p.Controls.Add(Lbl("数据保存在：" + cfg.Dir, 16, 380, 500, 40, true));
      return p;
    }

    public bool RestartAfter;   // 点了「保存并重启」

    // 「模块」页：每个模块一个勾选框 + 说明；子模块缩进，上级关掉时变灰
    TabPage PageModules() {
      var p = new TabPage("模块");
      var intro = Lbl("需要哪些功能就勾哪些。改动在点「保存」后生效；新勾上的模块如果有自己的设置页，保存后会自动打开它。", 12, 10, 510, 36, true);
      p.Controls.Add(intro);
      var box = new Panel { Location = new Point(6, 48), Size = new Size(522, 342), AutoScroll = true };
      // 插件：放进 plugins 文件夹的 .cs，重启后自动编译加载
      var openPlug = new Button { Text = "打开插件文件夹", Location = new Point(12, 396), Size = new Size(120, 28) };
      openPlug.Click += (o, e) => {
        try { Directory.CreateDirectory(Plugins.MainDir); Process.Start("explorer.exe", "\"" + Plugins.MainDir + "\""); }
        catch (Exception ex) { MessageBox.Show(this, "打不开插件文件夹：" + ex.Message, "快速访问"); }
      };
      var restart = new Button { Text = "保存并重启", Location = new Point(140, 396), Size = new Size(100, 28) };
      restart.Click += (o, e) => { if (Commit()) { RestartAfter = true; DialogResult = DialogResult.OK; Close(); } };
      p.Controls.Add(openPlug); p.Controls.Add(restart);
      p.Controls.Add(Lbl("改了插件后重启生效", 248, 402, 260, 20, true));
      p.Controls.Add(box);
      // 位置不在这里定死：窗口按 DPI 缩放之后，文字折几行才算得准，所以在 ModLayout 里按实际大小一行行往下排
      var rows = new List<Control[]>(); var depths = new List<int>();
      var bold = new Font(Font, FontStyle.Bold);
      foreach (var m in app.Modules.All) {
        int depth = 0; var up = m.Parent; while (up != null && depth < 5) { depth++; var pm = app.Modules.Get(up); up = pm == null ? null : pm.Parent; }
        string plug; app.Modules.PluginOf.TryGetValue(m.Id, out plug);
        var cb = new CheckBox { Text = m.Name + (plug == null ? "" : "   （插件 " + plug + "）"), AutoSize = true, Checked = app.Modules.Wanted(m.Id), Font = bold, Tag = m.Id };
        box.Controls.Add(cb); modBoxes[m.Id] = cb;
        Label d = null;
        if (!string.IsNullOrEmpty(m.Description)) {
          d = new Label { Text = m.Description, ForeColor = Color.DimGray, AutoSize = false };
          box.Controls.Add(d);
        }
        rows.Add(new Control[] { cb, d }); depths.Add(depth);
      }
      if (app.Modules.LoadErrors.Count > 0) {
        var err = new Label { Text = "加载出错：\n" + string.Join("\n", app.Modules.LoadErrors.ToArray()), ForeColor = Color.Firebrick, AutoSize = false };
        box.Controls.Add(err); rows.Add(new Control[] { null, err }); depths.Add(0);
      }
      bool laying = false;
      LayoutEventHandler relayout = (o, e) => {
        if (laying) return; laying = true;
        try { ModLayout(p, intro, box, openPlug, rows, depths); } finally { laying = false; }
      };
      p.Layout += relayout; box.Resize += (o, e) => relayout(o, null);
      foreach (var cb in modBoxes.Values) cb.CheckedChanged += (o, e) => RefreshModuleBoxes();
      RefreshModuleBoxes();
      return p;
    }
    // 模块页按实际字号排版：说明文字先量出折行后的高度，再往下放下一行，不会叠在一起
    static void ModLayout(TabPage p, Label intro, Panel box, Button bottom, List<Control[]> rows, List<int> depths) {
      int unit = intro.Font.Height;                       // 跟着 DPI 走的基本间距
      int pad = unit;
      intro.Location = new Point(pad, unit / 2);
      intro.Size = new Size(Math.Max(100, p.ClientSize.Width - pad * 2), 0);
      intro.Height = intro.GetPreferredSize(new Size(intro.Width, 0)).Height;
      box.Location = new Point(pad / 2, intro.Bottom + unit / 2);
      box.Size = new Size(Math.Max(100, p.ClientSize.Width - pad), Math.Max(60, bottom.Top - unit / 2 - box.Top));
      var sp = box.AutoScrollPosition;
      int width = box.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - unit;
      int y = unit / 3 + sp.Y;
      for (int i = 0; i < rows.Count; i++) {
        int x = unit / 2 + depths[i] * unit * 2 + sp.X;
        var cb = rows[i][0]; var d = rows[i][1];
        if (cb != null) { cb.Location = new Point(x, y); y += cb.Height; }
        if (d != null) {
          int dx = cb == null ? x : x + unit + unit / 2;
          int w = Math.Max(80, width - (dx - sp.X));
          d.Location = new Point(dx, y);
          d.Size = new Size(w, d.GetPreferredSize(new Size(w, 0)).Height);
          y += d.Height;
        }
        y += unit * 2 / 3;
      }
    }

    void RefreshModuleBoxes() {   // 上级没勾时子模块变灰
      foreach (var m in app.Modules.All) {
        bool parentOn = true; var up = m.Parent; int guard = 0;
        while (up != null && guard++ < 5) { CheckBox pb; if (modBoxes.TryGetValue(up, out pb) && !pb.Checked) parentOn = false; var pm = app.Modules.Get(up); up = pm == null ? null : pm.Parent; }
        modBoxes[m.Id].Enabled = parentOn;
      }
    }

    bool Commit() {
      cfg.Mode = rbBar.Checked ? "bar" : "ball";
      foreach (var m in pages) { try { m.Commit(); } catch (Exception ex) { Program.Log(ex); MessageBox.Show(this, m.Name + " 的设置保存失败：" + ex.Message, "快速访问"); } }
      OpenNext = null;
      foreach (var m in app.Modules.All) {   // 按 Order，取第一个新勾上、有设置页的
        CheckBox cb;
        if (OpenNext == null && m is ISettingsModule && modBoxes.TryGetValue(m.Id, out cb) && cb.Checked && cb.Enabled && !app.Modules.Wanted(m.Id)) OpenNext = m.Id;
      }
      foreach (var kv in modBoxes) app.Modules.Set(kv.Key, kv.Value.Checked);
      try {
        if (cbAutoStart.Checked && !File.Exists(Shell.StartupLink)) Shell.MakeLink(Shell.StartupLink, Application.ExecutablePath, System.IO.Path.GetDirectoryName(Application.ExecutablePath));
        else if (!cbAutoStart.Checked && File.Exists(Shell.StartupLink)) File.Delete(Shell.StartupLink);
      } catch (Exception ex) { MessageBox.Show(this, "开机启动设置失败：" + ex.Message, "快速访问"); }
      return true;
    }
  }

}
