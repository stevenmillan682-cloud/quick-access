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

  public partial class PanelForm {
    // ------------------------------------------------ geometry
    Rectangle PinBtn { get { int b = (int)(30 * s); return new Rectangle(Width - pad - b * 2 - (int)(4 * s), (topH - b) / 2, b, b); } }
    Rectangle AddBtn { get { int b = (int)(30 * s); return new Rectangle(Width - pad - b * 3 - (int)(8 * s), (topH - b) / 2, b, b); } }
    Rectangle GearBtn { get { int b = (int)(30 * s); return new Rectangle(Width - pad - b * 4 - (int)(12 * s), (topH - b) / 2, b, b); } }
    Rectangle CloseBtn { get { int b = (int)(30 * s); return new Rectangle(Width - pad - b, (topH - b) / 2, b, b); } }
    Rectangle TabRect(int i) {   // 栏多了就把每个标签变窄，给右边的筛选按钮留位置
      int n = Math.Max(1, Tabs.Length), h = (int)(28 * s), w = (int)(56 * s);
      int avail = Width - pad * 2 - (int)(10 * s) - (HasFilters ? Filters.Length * (int)(46 * s) + (int)(8 * s) : 0);
      if (n * w > avail) w = Math.Max((int)(36 * s), avail / n);
      return new Rectangle(pad + (int)(3 * s) + i * w, topH + (tabsH - h) / 2, w, h);
    }
    Rectangle TabsBox { get { var a = TabRect(0); var b = TabRect(Tabs.Length - 1); return new Rectangle(a.X - (int)(3 * s), a.Y - (int)(3 * s), b.Right - a.X + (int)(6 * s), a.Height + (int)(6 * s)); } }
    Rectangle FilterRect(int i) {
      int w = (int)(46 * s), h = (int)(26 * s), right = Width - pad, n = Filters.Length;
      return new Rectangle(right - (n - i) * w, topH + (tabsH - h) / 2, w, h);
    }
    Rectangle SearchBox { get { return new Rectangle(pad, topH + tabsH + (int)(4 * s), Width - pad * 2, searchH - (int)(10 * s)); } }
    Rectangle ListRect { get { return new Rectangle(pad / 2, topH + tabsH + searchH, Width - pad, listH); } }
    Rectangle SortBtn {
      get {
        string lb = CurSortLabel(); if (lb == null || dropping || notice != null) return Rectangle.Empty;
        int tw = TextRenderer.MeasureText(lb + " ▾", fSmall, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        int w = tw + (int)(16 * s), h = (int)(22 * s);
        return new Rectangle(Width - pad - w, Height - footH + (footH - h) / 2, w, h);
      }
    }
    int MaxScroll { get { return Math.Max(0, totalH - ListRect.Height); } }

    // ------------------------------------------------ show / layout
    public void ShowAt(Rectangle anc, bool bar) {
      bool wasFading = fadeTm.Enabled; fadeTm.Stop(); collapsing = false;
      anchor = anc; fromBar = bar; scroll = 0; hoverIdx = -1; selIdx = -1; hoverAct = null;
      // 先用上次的内容直接显示（第一次或换了栏才当场重建），动画播完再刷新：点下去更快出现
      if (search.Text.Length > 0) search.Text = ""; else if (!built || builtTab != tab) Rebuild();
      Relayout();
      restLoc = Location;
      if (Anim.On) {
        var d = EdgeDir(); int sl = (int)(8 * s); slideVec = new Point(d.X * sl, d.Y * sl);
        SetAlpha(0);
        Location = new Point(restLoc.X + slideVec.X, restLoc.Y + slideVec.Y);
        Show(); Activate(); search.Focus();
        Update(); search.Update();   // 透明状态下先把整块画好，再淡入
        fadeIn = true; fadeT0 = Anim.Now; fadeTm.Start();
      } else { SetAlpha(255); Show(); Activate(); search.Focus(); BeginInvoke(new Action(RefreshAfterOpen)); }
      app.Ball.Render(); app.Bar.Invalidate();
    }
    void RefreshAfterOpen() {
      if (!Visible || collapsing) return;
      app.RebuildPins();
      var cm = CurMod; if (cm != null) { try { cm.OnShow(); } catch (Exception ex) { Program.Log(ex); } }   // 例如：收到栏标为已读、最近栏重新读记录
      Rebuild();
    }

    public void HidePanel() { HidePanel(false); }
    public void HidePanel(bool instant) {   // instant：拖球、开设置时直接收，不播动画
      hideTimer.Stop(); tip.Hide(this); DwellEnd();
      if (!Visible) return;
      if (collapsing && !instant) return;
      bool wasFadeIn = fadeTm.Enabled && fadeIn; fadeTm.Stop();
      if (wasFadeIn) Location = restLoc;
      restLoc = Location;
      if (!instant && Anim.On) {
        var d = EdgeDir(); int sl = (int)(4 * s); slideVec = new Point(d.X * sl, d.Y * sl);
        collapsing = true; fadeIn = false; fadeT0 = Anim.Now; fadeTm.Start();
        app.Ball.Render(); app.Bar.Invalidate();
        return;
      }
      collapsing = false; Hide(); SetAlpha(255);
      app.Ball.Render(); app.Bar.Invalidate();
    }
    void FadeStep() {
      double k = (Anim.Now - fadeT0) / (double)(fadeIn ? InMs : OutMs);
      if (k >= 1) {
        fadeTm.Stop();
        if (fadeIn) { Location = restLoc; SetAlpha(255); BeginInvoke(new Action(RefreshAfterOpen)); }
        else { Hide(); collapsing = false; Location = restLoc; SetAlpha(255); app.Ball.Render(); app.Bar.Invalidate(); }
        return;
      }
      double e = fadeIn ? 1 - Anim.OutCubic(k) : Anim.InCubic(k);   // 偏离静止位置的比例
      SetAlpha(fadeIn ? (int)(255 * (0.3 + 0.7 * Math.Min(1, k / 0.7))) : (int)(255 * (1 - e)));   // 淡入从 30% 起步，第一帧就看得见
      Location = new Point(restLoc.X + (int)Math.Round(slideVec.X * e), restLoc.Y + (int)Math.Round(slideVec.Y * e));
    }
    void SetAlpha(int a) { if (IsHandleCreated) Native.SetLayeredWindowAttributes(Handle, 0, (byte)Math.Max(0, Math.Min(255, a)), 2); }
    // 面板贴着悬浮球（或任务栏按钮）的那条边：从那边滑出来，收起时往那边退
    Point EdgeDir() {
      var b = Bounds; float cx = anchor.X + anchor.Width / 2f, cy = anchor.Y + anchor.Height / 2f;
      float l = Math.Abs(cx - b.Left), r = Math.Abs(cx - b.Right), t = Math.Abs(cy - b.Top), bt = Math.Abs(cy - b.Bottom);
      if (cx >= b.Left && cx <= b.Right) { l = r = float.MaxValue; }
      if (cy >= b.Top && cy <= b.Bottom) { t = bt = float.MaxValue; }
      float m = Math.Min(Math.Min(l, r), Math.Min(t, bt));
      if (m == float.MaxValue) return new Point(0, 0);
      return m == l ? new Point(-1, 0) : m == r ? new Point(1, 0) : m == t ? new Point(0, -1) : new Point(0, 1);
    }

    // 没钉住时：点别处就收起。按着鼠标（可能正从别处拖文件进来）先不收；前台还是本程序（对话框、菜单）也不收
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && !app.Cfg.PanelPinned) hideTimer.Start(); }
    protected override void OnActivated(EventArgs e) { base.OnActivated(e); hideTimer.Stop(); }
    void AutoHideTick() {
      if (!Visible || app.Cfg.PanelPinned || Form.ActiveForm == this) { hideTimer.Stop(); return; }
      if (Control.MouseButtons != MouseButtons.None || dropping) return;
      if (Native.ForegroundIsOurs()) return;
      hideTimer.Stop();
      if (lastDrop != int.MinValue && Anim.Now - lastDrop < 800) return;   // 刚把文件拖进面板：留着
      HidePanel(); app.LastAutoHide = Anim.Now;
    }
    void TogglePin() {
      app.Cfg.PanelPinned = !app.Cfg.PanelPinned; app.Cfg.Save();
      Flash(app.Cfg.PanelPinned ? "已钉住：点别处不会收起" : "已取消钉住：点别处会自动收起");
    }

    // 新放入的项：滚到它并淡蓝高亮 600ms
    public void HighlightPaths(IEnumerable<string> paths) {
      if (!Visible || tab != "pins" || paths == null) return;
      var set = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
      int first = -1;
      for (int i = 0; i < rows.Count; i++) if (rows[i].Path != null && set.Contains(rows[i].Path)) { first = i; break; }
      if (first < 0) return;
      int top = offs[first], h = ListRect.Height;
      if (top < scroll) scroll = top; else if (top + rows[first].H > scroll + h) scroll = Math.Min(MaxScroll, top + rows[first].H - h);
      if (Anim.On) { hiPaths = set; hiT0 = Anim.Now; fxTimer.Start(); }
      Invalidate();
    }

    public void Relayout() {
      int w = (int)(440 * s), h = topH + tabsH + searchH + listH + footH;
      var wa = Screen.FromRectangle(anchor).WorkingArea;
      int gap = (int)(10 * s), x, y;
      if (fromBar) {
        x = anchor.Right - w; y = anchor.Top - h - gap;
        if (y < wa.Top) y = anchor.Bottom + gap;
      } else {
        bool rightHalf = anchor.Left + anchor.Width / 2 > wa.Left + wa.Width / 2;
        x = rightHalf ? anchor.Left - w - gap : anchor.Right + gap;
        y = anchor.Top + anchor.Height / 2 - topH / 2;
      }
      x = Math.Max(wa.Left + 4, Math.Min(wa.Right - w - 4, x));
      y = Math.Max(wa.Top + 4, Math.Min(wa.Bottom - h - 4, y));
      Bounds = new Rectangle(x, y, w, h);
      if (useRegion && Size != regionSize) { ApplyRegion(); regionSize = Size; }
      var sb = SearchBox; int ih = search.PreferredHeight;
      search.Bounds = new Rectangle(sb.X + (int)(32 * s), sb.Y + (sb.Height - ih) / 2, sb.Width - (int)(42 * s), ih);
      Invalidate();
    }

    public void SetTab(string t) {
      var m = t == "pins" ? null : TabMod(t);
      if (t != "pins" && m == null) t = "pins";
      if (m != null) { try { m.OnShow(); } catch (Exception ex) { Program.Log(ex); } }
      if (t == tab) return;
      tab = t; scroll = 0; selIdx = -1; hoverIdx = -1;
      app.Cfg.Tab = t; app.Cfg.Save();
      Rebuild();
    }
  }

}
