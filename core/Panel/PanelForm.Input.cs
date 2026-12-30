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
    // ------------------------------------------------ input
    int RowAt(Point pt) {
      var lr = ListRect; if (!lr.Contains(pt)) return -1;
      int y = pt.Y - lr.Y + scroll;
      for (int i = 0; i < rows.Count; i++) if (y >= offs[i] && y < offs[i] + rows[i].H) return rows[i].Kind == RowKind.Header ? -1 : i;
      return -1;
    }
    string HitAt(Point pt) {
      if (GearBtn.Contains(pt)) return "gear";
      if (AddBtn.Contains(pt)) return "add";
      if (PinBtn.Contains(pt)) return "pin";
      if (CloseBtn.Contains(pt)) return "close";
      for (int i = 0; i < Tabs.Length; i++) if (TabRect(i).Contains(pt)) return "tab:" + Tabs[i][0];
      if (HasFilters) for (int i = 0; i < Filters.Length; i++) if (FilterRect(i).Contains(pt)) return "flt:" + Filters[i][0];
      if (!SortBtn.IsEmpty && SortBtn.Contains(pt)) return "sort";
      return null;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int h = RowAt(e.Location); string hit = HitAt(e.Location), act = ActAt(h, e.Location);
      if (h != hoverIdx || hit != hoverHit || act != hoverAct) { hoverIdx = h; hoverHit = hit; hoverAct = act; Invalidate(); }
      DwellOn(h);
      UpdateTip(h, act, hit);
      Cursor = hit != null || h >= 0 ? Cursors.Hand : Cursors.Default;
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverIdx = -1; hoverHit = null; hoverAct = null; DwellOn(-1); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      DwellEnd();
      int i = RowAt(e.Location);
      if (i >= 0) { selIdx = i; Invalidate(); }
      if (e.Button == MouseButtons.Left && e.Y < topH && HitAt(e.Location) == null) DragWindow();
    }
    void DragWindow() {
      var start = Cursor.Position; var orig = Location; Capture = true;
      MouseEventHandler mv = null; MouseEventHandler up = null;
      mv = (o, ev) => { var c = Cursor.Position; Location = new Point(orig.X + c.X - start.X, orig.Y + c.Y - start.Y); };
      up = (o, ev) => { MouseMove -= mv; MouseUp -= up; Capture = false; };
      MouseMove += mv; MouseUp += up;
    }
    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Left) {
        string hit = HitAt(e.Location);
        if (hit == "gear") { app.ShowSettings("general"); return; }
        if (hit == "add") { addMenu.Show(this, new Point(AddBtn.Left, AddBtn.Bottom + (int)(2 * s))); return; }
        if (hit == "close") { HidePanel(); return; }
        if (hit == "pin") { TogglePin(); return; }
        if (hit != null && hit.StartsWith("tab:")) { SetTab(hit.Substring(4)); return; }
        if (hit != null && hit.StartsWith("flt:")) { filters[tab] = hit.Substring(4); scroll = 0; selIdx = -1; Rebuild(); return; }
        if (hit == "sort") { ShowSortMenu(); return; }
        if (rows.Count == 0 && search.Text.Trim().Length == 0 && CurMod != null && ListRect.Contains(e.Location)) { CurMod.OnEmptyClick(); return; }
        int i = RowAt(e.Location);
        string act = ActAt(i, e.Location);
        if (act != null) { DoAct(rows[i], act); return; }
        if (i >= 0 && rows[i].Kind == RowKind.Case && InCaseToggle(i, e.Location)) Toggle(rows[i]);
      }
      if (e.Button == MouseButtons.Right) {
        string hit = HitAt(e.Location);
        if (hit != null && hit.StartsWith("tab:")) { ShowTabMenu(hit.Substring(4), e.Location); return; }
        int i = RowAt(e.Location); if (i >= 0) ShowRowMenu(rows[i], e.Location);
      }
    }
    // 右键页签：关掉这个页签（= 在「模块」页取消勾选它的模块）
    void ShowTabMenu(string id, Point at) {
      var tm = id == "pins" ? null : TabMod(id); if (tm == null) return;   // 「固定」是主程序自带的，不能关
      var m = app.MakeMenu();
      m.Closed += (o, e) => BeginInvoke(new Action(() => m.Dispose()));
      app.Item(m, "关闭「" + tm.TabTitle + "」页签", (o, e) => BeginInvoke(new Action(() => CloseTab(tm, true))));
      app.Item(m, "在设置里管理页签…", (o, e) => BeginInvoke(new Action(() => app.ShowSettings("modules"))));
      m.Show(this, at);
    }
    void ShowSortMenu() {
      var sm = CurSortMod; if (sm == null) return;
      var m = app.MakeMenu();
      m.Closed += (o, e) => BeginInvoke(new Action(() => m.Dispose()));
      string cur = sm.CurSort;
      foreach (var x in sm.Sorts) {
        var id = x[0];
        var it = app.Item(m, x[1], (o, e) => { sm.SetSort(id); scroll = 0; selIdx = -1; Rebuild(); });
        it.Checked = id == cur;
      }
      var sb = SortBtn;
      m.Show(this, new Point(sb.Right, sb.Top - (int)(2 * s)), ToolStripDropDownDirection.AboveLeft);
    }
    internal void CloseTab(ITabModule tm, bool ask) {
      if (ask && MessageBox.Show(this, "关闭「" + tm.TabTitle + "」页签？\n\n以后想要回来：设置 → 模块，勾上「" + tm.Name + "」再保存。", "快速访问",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
      if (tab == tm.TabId) SetTab("pins");
      app.Modules.Set(tm.Id, false);
      app.ApplyConfig();
    }
    void Toggle(Row r) {
      if (expanded.Contains(r.Path)) expanded.Remove(r.Path); else expanded.Add(r.Path);
      Rebuild();
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) {
      base.OnMouseDoubleClick(e);
      int i = RowAt(e.Location); if (e.Button != MouseButtons.Left || i < 0 || ActAt(i, e.Location) != null) return;
      app.Open(rows[i].Path);
    }
    protected override void OnMouseWheel(MouseEventArgs e) {
      base.OnMouseWheel(e);
      if (DwellWheel(e.Delta)) return;   // 停留模块（如预览）用掉了这次滚轮
      scroll = Math.Max(0, Math.Min(MaxScroll, scroll - Math.Sign(e.Delta) * (int)(100 * s)));
      var cp = PointToClient(Cursor.Position); hoverIdx = RowAt(cp); hoverAct = ActAt(hoverIdx, cp); Invalidate();
      DwellOn(hoverIdx);
    }

    // ------------------------------------------------ 停留：鼠标在一行上停够时间，通知 IHoverModule
    string dwellPath; Row dwellRow; int dwellT0; Timer dwellTm;
    readonly List<IHoverModule> dwellFired = new List<IHoverModule>();
    void DwellOn(int i) {
      Row r = i >= 0 && i < rows.Count ? rows[i] : null;
      string p = r == null ? null : r.Path;
      if (p == dwellPath && r != null) return;
      DwellEnd();
      if (p == null) return;
      dwellPath = p; dwellRow = r; dwellT0 = Environment.TickCount;
      if (dwellTm == null) { dwellTm = new Timer { Interval = 100 }; dwellTm.Tick += (o, e) => DwellTick(); }
      dwellTm.Start();
    }
    void DwellTick() {
      if (dwellPath == null || !Visible) { DwellEnd(); return; }
      int idx = rows.IndexOf(dwellRow);
      if (idx < 0) { idx = rows.FindIndex(x => x.Path == dwellPath); if (idx < 0) { DwellEnd(); return; } dwellRow = rows[idx]; }   // 列表刷新过
      int el = Environment.TickCount - dwellT0; bool waiting = false;
      foreach (var m in app.Modules.Active<IHoverModule>()) {
        if (dwellFired.Contains(m)) continue;
        if (el < m.HoverDelay) { waiting = true; continue; }
        dwellFired.Add(m);
        try { m.HoverStart(dwellRow, RowScreenRect(idx)); } catch (Exception ex) { Program.Log(ex); }
      }
      if (!waiting) dwellTm.Stop();
    }
    void DwellEnd() {
      if (dwellTm != null) dwellTm.Stop();
      dwellPath = null; dwellRow = null;
      foreach (var m in dwellFired) { try { m.HoverEnd(); } catch (Exception ex) { Program.Log(ex); } }
      dwellFired.Clear();
    }
    bool DwellWheel(int delta) {
      foreach (var m in dwellFired) { try { if (m.HoverWheel(delta)) return true; } catch (Exception ex) { Program.Log(ex); } }
      return false;
    }
    // 某一行在屏幕上的位置（列表刷新过、找不到这一行时给鼠标所在处）
    public Rectangle ScreenRectOf(Row r) { int i = rows.IndexOf(r); return i < 0 ? new Rectangle(Cursor.Position, new Size(1, 1)) : RowScreenRect(i); }
    Rectangle RowScreenRect(int i) {
      var lr = ListRect; int y = lr.Y + offs[i] - scroll;
      return RectangleToScreen(new Rectangle(lr.X, Math.Max(lr.Y, y), lr.Width, rows[i].H));
    }

    void ShowRowMenu(Row r, Point at) {
      var m = app.MakeMenu();
      m.Closed += (o, e) => BeginInvoke(new Action(() => m.Dispose()));
      string path = r.Path;
      var open = app.Item(m, r.Kind == RowKind.Case ? "打开" + app.Cfg.Noun + "文件夹" : "打开", (o, e) => app.Open(path));
      open.Font = new Font(m.Font, FontStyle.Bold);
      var acts = AllActions(r);
      var reveal = acts.Find(x => x.Id == "reveal");
      if (reveal != null) app.Item(m, reveal.MenuText, (o, e) => reveal.Run());
      if (r.Exists && r.Kind != RowKind.Case) app.Item(m, "复制", (o, e) => app.CopyFile(path));
      app.Item(m, "复制路径", (o, e) => app.CopyPath(path));
      var prev = acts.Find(x => x.Id == "preview");   // 预览模块开着时才有
      if (prev != null) { var pi = app.Item(m, prev.MenuText, (o, e) => prev.Run()); pi.Enabled = prev.Enabled; }
      if (r.PinIndex >= 0) {
        int idx = r.PinIndex;
        m.Items.Add(new ToolStripSeparator());
        app.Item(m, "上移", (o, e) => { app.Move(idx, -1); });
        app.Item(m, "下移", (o, e) => { app.Move(idx, 1); });
      }
      bool sep = false;
      foreach (var a in acts) {   // 固定 / 移除、解压、隐藏…（来自主程序和各模块）
        if (a.Id == "reveal" || a.Id == "preview" || !a.Menu || string.IsNullOrEmpty(a.MenuText)) continue;
        if (!sep) { m.Items.Add(new ToolStripSeparator()); sep = true; }
        var act = a;
        var it = app.Item(m, a.MenuText, (o, e) => { if (act.Run != null) act.Run(); });
        it.Enabled = a.Enabled && !a.Done && a.Run != null;
      }
      m.Show(this, at);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      bool inSearch = search.Focused;
      switch (e.KeyCode) {
        case Keys.Escape: if (search.Text.Length > 0) search.Text = ""; else HidePanel(); break;
        case Keys.Enter: if (selIdx < 0) SelectNext(1); if (selIdx >= 0) { if (rows[selIdx].Kind == RowKind.Case) Toggle(rows[selIdx]); else app.Open(rows[selIdx].Path); } break;
        case Keys.Up: SelectNext(-1); break;
        case Keys.Down: SelectNext(1); break;
        case Keys.Delete: if (inSearch || tab != "pins" || selIdx < 0) return; app.Remove(rows[selIdx].PinIndex); break;
        case Keys.Tab: { int n = Tabs.Length; SetTab(Tabs[(IndexOfTab() + (e.Shift ? n - 1 : 1)) % n][0]); } break;
        case Keys.Right: if (inSearch || selIdx < 0 || rows[selIdx].Kind != RowKind.Case || rows[selIdx].Expanded) return; Toggle(rows[selIdx]); break;
        case Keys.Left: if (inSearch || selIdx < 0 || rows[selIdx].Kind != RowKind.Case || !rows[selIdx].Expanded) return; Toggle(rows[selIdx]); break;
        default: return;
      }
      e.Handled = true; e.SuppressKeyPress = true;
    }
    protected override bool ProcessDialogKey(Keys keyData) {
      if ((keyData & Keys.KeyCode) == Keys.Tab) { OnKeyDown(new KeyEventArgs(keyData)); return true; }
      return base.ProcessDialogKey(keyData);
    }
    int IndexOfTab() { for (int i = 0; i < Tabs.Length; i++) if (Tabs[i][0] == tab) return i; return 0; }
    void SelectNext(int d) {
      if (rows.Count == 0) return;
      int i = selIdx;
      for (int k = 0; k < rows.Count; k++) {
        i += d; if (i < 0) i = 0; if (i >= rows.Count) i = rows.Count - 1;
        if (rows[i].Kind != RowKind.Header) break;
        if ((i == 0 && d < 0) || (i == rows.Count - 1 && d > 0)) { i = selIdx; break; }
      }
      if (i < 0 || rows[i].Kind == RowKind.Header) return;
      selIdx = i;
      int top = offs[i], h = ListRect.Height;
      if (top < scroll) scroll = top; else if (top + rows[i].H > scroll + h) scroll = top + rows[i].H - h;
      Invalidate();
    }

    protected override void OnDragEnter(DragEventArgs e) {
      base.OnDragEnter(e);
      e.Effect = app.DroppedPaths(e.Data) != null ? DragDropEffects.Link : DragDropEffects.None;
      dropping = e.Effect != DragDropEffects.None; Invalidate();
    }
    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropping = false; Invalidate(); }
    protected override void OnDragDrop(DragEventArgs e) {
      base.OnDragDrop(e); dropping = false;
      var paths = app.DroppedPaths(e.Data);
      if (paths != null) { lastDrop = Anim.Now; Pinned(app.AddPaths(paths)); HighlightPaths(paths); Activate(); }
      Invalidate();
    }
  }

}
