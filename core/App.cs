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

  // ---------------------------------------------------------------- app
  public class App : ApplicationContext {
    public Config Cfg; public Theme T; public float S; public History Hist; public Receiver Recv;
    public List<Pin> Pins = new List<Pin>();
    public BallForm Ball; public BarForm Bar; public PanelForm Panel; public CardForm Card;
    public Modules Modules;   // 所有功能模块（core\Modules\ModuleApi.cs）
    public int UnreadCount;
    public int LastAutoHide = int.MinValue;   // 面板因点别处自动收起的时刻：紧接着的那次点击不再把它打开
    NotifyIcon tray;
    Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
    Control ui;

    public App(string dataDir) {
      ui = new Control(); ui.CreateControl(); var h = ui.Handle;
      using (var g = Graphics.FromHwnd(IntPtr.Zero)) S = Math.Max(1f, g.DpiX / 96f);
      T = Theme.Detect();
      Cfg = new Config(dataDir); Cfg.Load();
      if (Cfg.LastSeen == 0) Cfg.LastSeen = DateTime.UtcNow.Ticks;   // 第一次用：以前收到的不算新
      Hist = new History(dataDir);
      Recv = new Receiver(this);
      RebuildPins();
      Panel = new PanelForm(this);
      Card = new CardForm(this);
      Ball = new BallForm(this);
      Bar = new BarForm(this);
      Modules = new Modules(this);
      Modules.Apply();   // 按设置启动各模块（最近、项目、收到…）
      SetMode(Modules.IsOn("taskbar") ? Cfg.Mode : "ball", false);
      MakeTray();
      foreach (var u in Plugins.Units)   // 插件新出了错（不是上次就有的）：托盘提示一下
        if (u.Error != null && !u.FromCache && tray != null) { tray.ShowBalloonTip(6000, "快速访问", "插件 " + u.Name + " 没有加载成功，详情见 设置 → 模块", ToolTipIcon.Warning); break; }
      if (Cfg.FirstRun) { Cfg.Save(); Ui(() => ShowSettings("modules")); }
    }

    public void Ui(Action a) { try { ui.BeginInvoke(a); } catch { } }

    // 「收到」的来源：各来源模块探测到的 + 自己加的；enabledOnly 时去掉取消勾选的
    public List<SourceDef> Sources(bool enabledOnly) {
      var list = new List<SourceDef>();
      var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (var m in Modules.Active<ISourceModule>()) {
        try { foreach (var sd in m.Detect()) if (seen.Add(sd.Path)) list.Add(sd); } catch (Exception ex) { Program.Log(ex); }
      }
      foreach (var sd in Cfg.CustomSources) if (seen.Add(sd.Path)) list.Add(sd);
      if (!enabledOnly) return list;
      var r = new List<SourceDef>();
      foreach (var s in list) if (!Cfg.DisabledSources.Contains(s.Id) && Util.IsDir(s.Path)) r.Add(s);
      return r;
    }

    public void ApplyConfig() {
      if (!Modules.IsOn("taskbar")) Cfg.Mode = "ball";
      Cfg.Save();
      Modules.Apply();   // 新打开的模块启动、关掉的停止；「收到」会在 AllStarted 里按新来源、新规则重新扫
      RecountUnread();
      if (Cfg.Mode == "bar" && Ball.Visible || Cfg.Mode == "ball" && !Ball.Visible) SetMode(Cfg.Mode, false);
      Panel.Rebuild(); Ball.Render(); Bar.Invalidate();
    }

    // page："general"、"modules"，或某个设置模块的 Id（如 "cases"）
    public void ShowSettings(string page) {
      Panel.HidePanel(true);
      string next = null;
      using (var f = new SettingsForm(this, page)) {
        if (f.ShowDialog() == DialogResult.OK) { ApplyConfig(); next = f.OpenNext; }
        if (f.RestartAfter) { Restart(); return; }
      }
      if (next != null && Modules.IsRunning(next)) Ui(() => ShowSettings(next));   // 刚打开的模块：直接到它的设置页
    }

    // 重启（插件改动生效）：新进程带 --restart，会等这个进程退出再启动
    public void Restart() {
      try { Process.Start(Application.ExecutablePath, "--restart"); }
      catch (Exception ex) { Program.Log(ex); MessageBox.Show("重启失败：" + ex.Message, "快速访问"); return; }
      Quit();
    }

    // ---- 收到
    public void OnReceived(List<RecvItem> fresh, bool live) {
      RecountUnread();
      Panel.Rebuild();   // 隐藏时也更新，下次打开直接是新的
      if (!live || !Modules.IsOn("card")) return;
      var hits = new List<RecvItem>();
      foreach (var it in fresh) if (it.Hit && !Cfg.RecvHidden.Contains(it.Path)) hits.Add(it);
      if (hits.Count > 0 && !(Panel.Visible && Panel.Tab == "recv")) Card.Pop(hits);
    }
    public int RecvUnread;   // 「收到」的未读数；UnreadCount 还加上别的栏（如「新增」）的数字，悬浮球显示它
    public void RecountUnread() {
      RecvUnread = Modules != null && Modules.IsRunning("receive") ? Recv.Unread() : 0;
      int n = RecvUnread;
      if (Modules != null) foreach (var tm in Modules.Active<ITabModule>()) if (tm.Id != "receive") { try { n += Math.Max(0, tm.Badge); } catch { } }
      if (n != UnreadCount) { UnreadCount = n; Ball.Render(); Bar.Invalidate(); Panel.Invalidate(); }
    }
    // ---- 不看的文件夹：「收到」和「新增」都不提示这些文件夹（含子文件夹）里的文件
    string exRaw; List<string> exList = new List<string>();
    public List<string> ExcludeDirs() {
      string raw = Cfg.GetData("common", "excludeDirs", "") ?? "";
      if (raw != exRaw) { var l = new List<string>(); foreach (var s in raw.Split('|')) if (s.Trim().Length > 0) l.Add(s.Trim()); exList = l; exRaw = raw; }
      return exList;
    }
    public bool Excluded(string path) { return Util.UnderAny(path, ExcludeDirs()); }
    public void SetExcludeDirs(List<string> dirs) { Cfg.SetData("common", "excludeDirs", string.Join("|", dirs.ToArray())); }
    // 面板上右键「不再提示这个文件夹」：问一句再加
    public void AskExclude(string file, List<string> protect) {
      string dir = System.IO.Path.GetDirectoryName(file ?? ""); if (string.IsNullOrEmpty(dir)) return;
      if (protect != null) foreach (var p in protect) if (string.Equals(p.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
        MessageBox.Show(Panel, "这是监视的来源文件夹本身：\n" + dir + "\n\n不想看它的话，到 设置 → 收到的文件 里取消勾选。", "快速访问"); return;
      }
      string name = System.IO.Path.GetFileName(dir);
      string warn = Regex.IsMatch(name ?? "", @"^\d{4}-\d{2}$") ? "\n\n注意：这是微信 / 企业微信按月份分的文件夹，排除后这个月收到的所有文件都不提示了。" : "";
      if (MessageBox.Show(Panel, "以后不再提示这个文件夹（含子文件夹）里的文件：\n" + dir + warn + "\n\n可以在 设置 → 收到的文件 里改回来。", "快速访问", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
      var l = new List<string>(ExcludeDirs()); if (!l.Exists(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase))) l.Add(dir);
      SetExcludeDirs(l); Cfg.Save(); RecountUnread(); Panel.Rebuild();
    }
    public void MarkSeen() {
      Cfg.LastSeen = DateTime.UtcNow.Ticks; Cfg.Save();
      RecountUnread();
    }
    public void OpenTab(string tab) {
      Card.HideNow();
      Panel.SetTab(tab);   // 先切栏，面板没开时打开后也是这一栏
      ShowPanel();
    }
    public void ShowPanel() {
      if (Panel.IsOpen) { Panel.Activate(); return; }
      LastAutoHide = int.MinValue;
      TogglePanel(Cfg.Mode == "bar" ? Bar.ScreenRect() : Ball.BallRect(), Cfg.Mode == "bar");
    }

    void MakeTray() {
      tray = new NotifyIcon();
      try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }
      tray.Text = "快速访问";
      var m = MakeMenu();
      var show = Item(m, "显示面板", (s, e) => ShowPanel()); show.Font = new Font(m.Font, FontStyle.Bold);
      var mode = Item(m, "缩到任务栏", (s, e) => SetMode(Cfg.Mode == "bar" ? "ball" : "bar", true));
      Item(m, "设置…", (s, e) => ShowSettings("general"));
      m.Items.Add(new ToolStripSeparator());
      Item(m, "退出", (s, e) => Quit());
      m.Opening += (s, e) => { mode.Text = Cfg.Mode == "bar" ? "变回悬浮球" : "缩到任务栏"; mode.Visible = Modules.IsOn("taskbar"); };
      tray.ContextMenuStrip = m;
      tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) { if (Panel.IsOpen) Panel.HidePanel(); else TogglePanel(Cfg.Mode == "bar" ? Bar.ScreenRect() : Ball.BallRect(), Cfg.Mode == "bar"); } };
      tray.Visible = true;
    }

    // 图标缓存：普通文件按扩展名共用一个；文件夹和 exe、快捷方式这类各有各的图标，按路径记
    static readonly HashSet<string> OwnIconExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "", ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".scr", ".cpl", ".msc" };
    public Bitmap IconFor(string path) {
      Bitmap icon; string ext = "";
      try { ext = System.IO.Path.GetExtension(path.TrimEnd('\\')); } catch { }
      string key = OwnIconExt.Contains(ext) || Util.IsDir(path) ? path : "*" + ext;
      if (iconCache.TryGetValue(key, out icon)) return icon;
      if (iconCache.Count > 3000) iconCache.Clear();   // 搜索结果多了以后别无限涨（旧图标还在列表里用着，不释放，等回收）
      icon = Native.FileIcon(path);
      iconCache[key] = icon;
      return icon;
    }

    public void RebuildPins() {
      Pins.Clear();
      foreach (var p in Cfg.Paths) {
        var pin = new Pin(); pin.Path = p;
        string trimmed = p.TrimEnd('\\', '/');
        pin.Name = System.IO.Path.GetFileName(trimmed); if (string.IsNullOrEmpty(pin.Name)) pin.Name = p;
        try { pin.Dir = System.IO.Path.GetDirectoryName(trimmed) ?? ""; } catch { pin.Dir = ""; }
        if (string.IsNullOrEmpty(pin.Dir)) pin.Dir = p;
        pin.Exists = Util.IsFile(p) || Util.IsDir(p);
        pin.Icon = pin.Exists ? IconFor(p) : null;
        Pins.Add(pin);
      }
    }

    void Changed() { Cfg.SavePins(); RebuildPins(); Panel.Rebuild(); Ball.Render(); }

    public bool IsPinned(string path) {
      foreach (var p in Cfg.Paths) if (string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) return true;
      return false;
    }
    public int AddPaths(IEnumerable<string> paths) {
      int n = 0;
      foreach (var raw in paths) { if (string.IsNullOrEmpty(raw) || IsPinned(raw)) continue; Cfg.Paths.Add(raw); n++; }
      if (n > 0) Changed();
      return n;
    }
    public void Remove(int i) { if (i < 0 || i >= Cfg.Paths.Count) return; Cfg.Paths.RemoveAt(i); Changed(); }
    public void Move(int i, int delta) {
      int j = i + delta; if (i < 0 || j < 0 || i >= Cfg.Paths.Count || j >= Cfg.Paths.Count) return;
      string t = Cfg.Paths[i]; Cfg.Paths[i] = Cfg.Paths[j]; Cfg.Paths[j] = t; Changed();
    }

    public void Open(string path) {
      if (string.IsNullOrEmpty(path)) return;
      if (!Util.IsFile(path) && !Util.IsDir(path)) { Warn("找不到：\n" + path); return; }
      try { var psi = new ProcessStartInfo(path); psi.UseShellExecute = true; Process.Start(psi); Hist.Touch(path); }
      catch (Exception ex) { Warn("打开失败：\n" + ex.Message); }
    }
    public void Reveal(string path) {
      if (string.IsNullOrEmpty(path)) return;
      try {
        if (Util.IsFile(path) || Util.IsDir(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
        else {
          string dir = System.IO.Path.GetDirectoryName(path.TrimEnd('\\'));
          if (Util.IsDir(dir)) Process.Start("explorer.exe", "\"" + dir + "\""); else Warn("找不到：\n" + path);
        }
      } catch (Exception ex) { Warn("打开失败：\n" + ex.Message); }
    }
    public void CopyPath(string path) { try { Clipboard.SetText(path); } catch { } }
    // 复制文件本身（到资源管理器、微信里可以直接粘贴）
    public void CopyFile(string path) { try { var c = new System.Collections.Specialized.StringCollection(); c.Add(path.TrimEnd('\\')); Clipboard.SetFileDropList(c); } catch { } }
    public void Warn(string msg) { MessageBox.Show(Panel.Visible ? (IWin32Window)Panel : null, msg, "快速访问", MessageBoxButtons.OK, MessageBoxIcon.Warning); }

    // 解压 zip 到 目标目录\<压缩包名>\（不覆盖任何已有文件）
    public void ExtractZip(string zip, string targetDir) {
      string dest = Util.Unique(System.IO.Path.Combine(targetDir, System.IO.Path.GetFileNameWithoutExtension(zip)));
      var owner = Panel.Visible ? (IWin32Window)Panel : null;
      if (MessageBox.Show(owner, "解压到：\n" + dest, "快速访问", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
      try {
        ZipFile.ExtractToDirectory(zip, dest, Encoding.Default);
        Process.Start("explorer.exe", "\"" + dest + "\"");
      } catch (Exception ex) { Warn("解压失败：\n" + ex.Message); }
    }

    public void SetMode(string mode, bool save) {
      Panel.HidePanel(true); Card.HideNow();
      Cfg.Mode = mode;
      if (mode == "bar") { Ball.Hide(); Bar.Start(); }
      else { Bar.Stop(); Ball.ShowBall(); }
      if (save) Cfg.Save();
    }

    public void TogglePanel(Rectangle anchor, bool fromBar) {
      Card.HideNow();
      if (Panel.IsOpen) { Panel.HidePanel(); return; }
      if (LastAutoHide != int.MinValue && Anim.Now - LastAutoHide < 300) return;   // 点任务栏按钮时面板先因失焦收起，这一下不应再把它打开
      Panel.ShowAt(anchor, fromBar);   // 固定项、最近记录在面板出现后再刷新
    }

    public string[] DroppedPaths(IDataObject data) {
      if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return null;
      return data.GetData(DataFormats.FileDrop) as string[];
    }

    public void Quit() {
      Cfg.Save();
      Modules.StopAll();
      if (tray != null) { tray.Visible = false; tray.Dispose(); }
      Bar.Stop();
      Card.Close(); Panel.Close(); Ball.Close(); Bar.Close();
      ExitThread();
    }

    public ContextMenuStrip MakeMenu() {
      var m = new ContextMenuStrip();
      m.ShowImageMargin = false;
      m.Font = new Font("Microsoft YaHei UI", 9.5f);
      m.Padding = new Padding(2, 4, 2, 4);
      if (T.Dark) { m.BackColor = Color.FromArgb(43, 44, 48); m.ForeColor = Color.FromArgb(236, 237, 240); m.Renderer = new DarkRenderer(); }
      return m;
    }
    public ToolStripMenuItem Item(ContextMenuStrip m, string text, EventHandler click) {
      var it = new ToolStripMenuItem(text); it.Click += click; it.Padding = new Padding(6, 3, 18, 3); m.Items.Add(it); return it;
    }
  }

  class DarkRenderer : ToolStripProfessionalRenderer {
    public DarkRenderer() : base(new DarkColors()) { RoundedEdges = true; }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Color.FromArgb(236, 237, 240) : Color.Gray; base.OnRenderItemText(e); }
  }
  class DarkColors : ProfessionalColorTable {
    static readonly Color bg = Color.FromArgb(43, 44, 48), hi = Color.FromArgb(60, 63, 70), line = Color.FromArgb(70, 72, 78);
    public override Color ToolStripDropDownBackground { get { return bg; } }
    public override Color MenuItemSelected { get { return hi; } }
    public override Color MenuItemSelectedGradientBegin { get { return hi; } }
    public override Color MenuItemSelectedGradientEnd { get { return hi; } }
    public override Color MenuItemBorder { get { return hi; } }
    public override Color MenuBorder { get { return line; } }
    public override Color SeparatorDark { get { return line; } }
    public override Color SeparatorLight { get { return bg; } }
    public override Color ImageMarginGradientBegin { get { return bg; } }
    public override Color ImageMarginGradientMiddle { get { return bg; } }
    public override Color ImageMarginGradientEnd { get { return bg; } }
  }

}
