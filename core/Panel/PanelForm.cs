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

  // ---------------------------------------------------------------- 面板
  public enum RowKind { Header, Item, Case, Sub }
  public class Row {
    public RowKind Kind; public string Path, Name, Line2, Right; public bool Exists = true, IsDir, Expanded;
    public Bitmap Icon; public CaseInfo Case; public int PinIndex = -1; public int H;
    public string Source, Reason; public RecvItem Recv;
    public string Tab;   // 属于哪个栏（右键菜单、行内按钮按它区分）
  }

  public partial class PanelForm : Form {
    App app; Theme T; float s;
    int topH, tabsH, searchH, footH, listH, pad, scroll;
    string tab = "pins", hoverHit = null, notice = null;
    Dictionary<string, string> filters = new Dictionary<string, string>();   // 每个栏当前的筛选
    public string Tab { get { return tab; } }
    List<Row> rows = new List<Row>(); List<int> offs = new List<int>(); int totalH;
    int hoverIdx = -1, selIdx = -1;
    bool dropping, fromBar, useRegion; Rectangle anchor;
    HashSet<string> expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    TextBox search; Timer noticeTimer = new Timer();
    Font fTitle, fCount, fName, fNameB, fPath, fSmall, fHead, fTab, fTabB, fBtn, fNum;
    ContextMenuStrip addMenu;
    Font fIcon, fIconS;   // 图标字体（Segoe Fluent Icons / MDL2）；没有就用文字符号
    ToolTip tip; string tipText = "";
    string hoverAct = null;   // 悬停行上的小按钮
    Timer hideTimer = new Timer(), fxTimer = new Timer();
    int lastDrop = int.MinValue;
    HashSet<string> hiPaths; int hiT0; const int HiMs = 600;
    // 展开/收起：真面板本身淡入淡出 + 滑动（分层窗口整体透明度，不截图，不会闪黑框）
    Timer fadeTm = new Timer(); int fadeT0; bool fadeIn, collapsing; Point restLoc, slideVec;
    const int InMs = 110, OutMs = 80;
    bool built; string builtTab; Size regionSize;
    public bool IsOpen { get { return Visible && !collapsing; } }
    // 栏目：「固定」是主程序自带的，其余来自开着的 ITabModule（按模块 Order 排）
    string[][] Tabs {
      get {
        var l = new List<string[]>(); l.Add(new[] { "pins", "固定" });
        foreach (var m in app.Modules.Active<ITabModule>()) l.Add(new[] { m.TabId, m.TabTitle });
        return l.ToArray();
      }
    }
    ITabModule TabMod(string id) { foreach (var m in app.Modules.Active<ITabModule>()) if (m.TabId == id) return m; return null; }
    ITabModule CurMod { get { return tab == "pins" ? null : TabMod(tab); } }
    string[][] Filters { get { var m = CurMod; return m == null ? null : m.Filters; } }
    bool HasFilters { get { var f = Filters; return f != null && f.Length > 0; } }
    string CurFilter { get { string f; if (filters.TryGetValue(tab, out f)) return f; var m = CurMod; return m == null ? "all" : m.DefaultFilter; } }
    ISortTabModule CurSortMod { get { var m = CurMod as ISortTabModule; return m != null && m.Sorts != null && m.Sorts.Length > 1 ? m : null; } }
    string CurSortLabel() {
      var m = CurSortMod; if (m == null) return null;
      string cur = m.CurSort;
      foreach (var x in m.Sorts) if (x[0] == cur) return x[1];
      return m.Sorts[0][1];
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

    public PanelForm(App a) {
      app = a; T = a.T; s = a.S; tab = app.Cfg.Tab;
      FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
      DoubleBuffered = true; AllowDrop = true; KeyPreview = true; Text = "快速访问"; BackColor = T.Bg;
      topH = (int)(50 * s); tabsH = (int)(38 * s); searchH = (int)(44 * s); footH = (int)(32 * s); listH = (int)(470 * s); pad = (int)(12 * s);
      string yh = "Microsoft YaHei UI";
      fTitle = new Font(yh, 15f * s, FontStyle.Bold, GraphicsUnit.Pixel);
      fCount = new Font(yh, 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      fName = new Font(yh, 13.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      fNameB = new Font(yh, 13.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
      fPath = new Font(yh, 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      fSmall = new Font(yh, 11f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      fHead = new Font(yh, 11.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
      fTab = new Font(yh, 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      fTabB = new Font(yh, 12.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
      fBtn = new Font("Segoe UI", 15f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      fNum = new Font("Segoe UI", 11f * s, FontStyle.Bold, GraphicsUnit.Pixel);

      search = new TextBox();
      search.BorderStyle = BorderStyle.None; search.Font = fName;
      search.BackColor = T.Hover; search.ForeColor = T.Fg;
      search.TextChanged += (o, e) => { scroll = 0; selIdx = -1; Rebuild(); };
      Controls.Add(search);
      search.HandleCreated += (o, e) => SendMessage(search.Handle, 0x1501, (IntPtr)1, "搜索文件、文件夹或案件");

      if (T.IconFamily != null) {
        fIcon = new Font(T.IconFamily, 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
        fIconS = new Font(T.IconFamily, 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
      }
      tip = new ToolTip(); tip.InitialDelay = 450; tip.ReshowDelay = 120; tip.AutoPopDelay = 10000;
      fadeTm.Interval = 10; fadeTm.Tick += (o, e) => FadeStep();
      hideTimer.Interval = 80; hideTimer.Tick += (o, e) => AutoHideTick();
      fxTimer.Interval = 15; fxTimer.Tick += (o, e) => { if (hiPaths == null || Anim.Now - hiT0 >= HiMs) { hiPaths = null; fxTimer.Stop(); } Invalidate(ListRect); };
      noticeTimer.Interval = 2500; noticeTimer.Tick += (o, e) => { noticeTimer.Stop(); notice = null; Invalidate(); };

      addMenu = app.MakeMenu();
      app.Item(addMenu, "添加文件…", (o, e) => {
        using (var d = new OpenFileDialog()) { d.Multiselect = true; d.Title = "添加到快速访问"; if (d.ShowDialog(this) == DialogResult.OK) { Pinned(app.AddPaths(d.FileNames)); HighlightPaths(d.FileNames); } }
      });
      app.Item(addMenu, "添加文件夹…", (o, e) => {
        using (var d = new FolderBrowserDialog()) { d.Description = "选择要固定的文件夹"; if (d.ShowDialog(this) == DialogResult.OK) { Pinned(app.AddPaths(new[] { d.SelectedPath })); HighlightPaths(new[] { d.SelectedPath }); } }
      });
    }
    protected override CreateParams CreateParams {
      get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x80000; return cp; }   // 不用系统阴影：显示快 15~20ms，淡入时也不会先冒出一圈阴影
    }
    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      Native.SetLayeredWindowAttributes(Handle, 0, 255, 2);
      int round = 2;
      if (Native.DwmSetWindowAttribute(Handle, 33, ref round, 4) != 0) useRegion = true;
      int border = T.Dark ? 0x00483F3C : 0x00E4DBD6;   // Win11 边框色（COLORREF 0x00BBGGRR）；Win10 忽略
      Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);
    }
    void ApplyRegion() { using (var p = Native.RoundRect(0, 0, Width, Height, 10 * s)) Region = new Region(p); }

    void Flash(string msg) { notice = msg; noticeTimer.Stop(); noticeTimer.Start(); Invalidate(); }
    void Pinned(int n) { if (n > 0) Flash(tab == "pins" ? "已固定 " + n + " 项" : "已固定 " + n + " 项，在「固定」栏"); else Flash("已经在「固定」栏里了"); }
  }

}
