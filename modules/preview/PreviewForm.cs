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

  // ================================================================ 预览窗
  //  不抢焦点（面板不会因此收起）、总在最前。分页内容（PDF、图片）滚轮翻页；文字内容滚轮上下滚。
  //  鼠标离开「那一行 + 预览窗」超过 300 毫秒就关掉；单击预览窗 = 打开文件。
  public class PreviewForm : Form {
    App app; Theme T; float s;
    PreviewDoc doc; string path, loadingText; int gen;
    int page, scrollY, wheelAcc, hoverItem = -1;
    readonly Dictionary<int, Bitmap> pages = new Dictionary<int, Bitmap>();
    readonly HashSet<int> pending = new HashSet<int>();
    List<int> paraH; int paraW, totalH;
    Rectangle anchor; bool anchorGone, sticky, entered; int outsideSince;
    Timer watch;
    Font fName, fText, fBold, fMono, fSmall;

    public PreviewForm(App a) {
      app = a; T = a.T; s = a.S;
      FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
      BackColor = T.Bg; DoubleBuffered = true; Text = "预览";
      fName = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold); fText = new Font("Microsoft YaHei UI", 9f);
      fBold = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold); fMono = new Font("Consolas", 9f); fSmall = new Font("Microsoft YaHei UI", 8.25f);
      watch = new Timer { Interval = 100 }; watch.Tick += (o, e) => Watch();
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
      get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8; return cp; }   // NOACTIVATE | TOOLWINDOW | TOPMOST
    }
    const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    protected override void WndProc(ref Message m) {
      if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }   // 点它也不激活
      base.WndProc(ref m);
    }
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

    int HeadH { get { return (int)(34 * s); } }
    int FootH { get { return (int)(26 * s); } }
    int Pad { get { return (int)(10 * s); } }
    Rectangle Body { get { return new Rectangle(Pad, HeadH, ClientSize.Width - Pad * 2, ClientSize.Height - HeadH - FootH); } }

    // ---- 打开 / 关闭
    // stick：从右键菜单打开的，鼠标进过预览窗之前不自动关（面板收起、或预览了别的行时才关）
    public int Begin(string p, Rectangle rowOnScreen, Size logical, bool stick = false) {
      Clear(); gen++; path = p; anchor = rowOnScreen; anchorGone = stick; sticky = stick; entered = false; outsideSince = 0; loadingText = "正在读取…";
      Place(new Size((int)(logical.Width * s), (int)(logical.Height * s)));
      if (!Visible) { ShowWindow(Handle, 4); }   // SW_SHOWNOACTIVATE
      SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // 置顶，不动位置大小，不激活
      Invalidate(); watch.Start();
      return gen;
    }
    public void SetDoc(int g, PreviewDoc d) {
      if (g != gen || !Visible) { Dispose(d); return; }
      doc = d; loadingText = null; page = 0; scrollY = 0; paraH = null; hoverItem = -1;
      if (doc.PageCount > 0) Request(0);
      Invalidate();
    }
    public void AnchorGone() { anchorGone = true; }
    public void Close2() { watch.Stop(); gen++; Clear(); if (Visible) Hide(); }
    void Clear() {
      foreach (var b in pages.Values) b.Dispose(); pages.Clear(); pending.Clear();
      var d = doc; doc = null; paraH = null;
      if (d != null) Dispose(d);
    }
    static void Dispose(PreviewDoc d) {   // 文档可能正在后台渲染：排队在后台释放
      System.Threading.ThreadPool.QueueUserWorkItem(_ => { lock (d) { try { d.Dispose(); } catch { } } });
    }

    // 放在面板旁边空间大的那一侧，顶部和这一行对齐
    void Place(Size sz) {
      var pb = app.Panel.Bounds; var wa = Screen.FromRectangle(pb).WorkingArea; int gap = (int)(8 * s);
      int right = wa.Right - pb.Right, left = pb.Left - wa.Left;
      int w = Math.Min(sz.Width, Math.Max(right, left) - gap * 2), h = Math.Min(sz.Height, wa.Height - gap * 2);
      w = Math.Max(w, (int)(260 * s));
      int x = right >= left ? pb.Right + gap : pb.Left - gap - w;
      x = Math.Max(wa.Left, Math.Min(x, wa.Right - w));
      int y = Math.Max(wa.Top + gap, Math.Min(anchor.Top - HeadH, wa.Bottom - gap - h));
      Bounds = new Rectangle(x, y, w, h);
    }

    // ---- 跟随鼠标：离开「行 + 预览窗」300 毫秒后关；面板收起立刻关
    void Watch() {
      if (!app.Panel.Visible) { Close2(); return; }
      var c = Cursor.Position;
      if (sticky && !entered) { if (Bounds.Contains(c)) entered = true; outsideSince = 0; return; }
      bool inside = Bounds.Contains(c) || (!anchorGone && anchor.Contains(c));
      if (inside) { outsideSince = 0; return; }
      if (outsideSince == 0) outsideSince = Environment.TickCount;
      else if (Environment.TickCount - outsideSince > 300) Close2();
    }

    // ---- 滚轮
    public void Wheel(int delta) {
      if (doc == null) return;
      if (doc.PageCount > 0) {
        wheelAcc += delta; int steps = wheelAcc / 120; if (steps == 0) return; wheelAcc -= steps * 120;
        int np = Math.Max(0, Math.Min(doc.PageCount - 1, page - steps));
        if (np != page) { page = np; Request(page); Invalidate(); }
      } else {
        int line = doc.Items != null ? ItemH / 3 * 2 : TextRenderer.MeasureText("字", fText).Height;   // 文件列表一格滚两行
        if (doc.Items != null) totalH = doc.Items.Count * ItemH + (int)(4 * s);
        scrollY = Math.Max(0, Math.Min(Math.Max(0, totalH - Body.Height), scrollY - delta / 120 * line * 3));
        Invalidate();
      }
    }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Wheel(e.Delta); }
    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      if (e.Button != MouseButtons.Left || path == null) return;
      int i = ItemAt(e.Location); string p = i >= 0 ? doc.Items[i].Path : path;   // 文件列表：点哪一行开哪个
      Close2(); app.Open(p);
    }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = ItemAt(e.Location); if (i != hoverItem) { hoverItem = i; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hoverItem != -1) { hoverItem = -1; Invalidate(); } }
    int ItemH { get { return (int)(40 * s); } }
    int ItemAt(Point pt) {
      if (doc == null || doc.Items == null || !Body.Contains(pt)) return -1;
      int i = (pt.Y - Body.Y - (int)(2 * s) + scrollY) / ItemH;
      return i >= 0 && i < doc.Items.Count ? i : -1;
    }

    // ---- 分页渲染：后台线程一次渲染一页，缓存当前页前后各一页
    void Request(int i) {
      if (doc == null || i < 0 || i >= doc.PageCount || pages.ContainsKey(i) || pending.Contains(i)) return;
      pending.Add(i);
      var d = doc; int g = gen; var b = Body; int w = Math.Max(1, b.Width), h = Math.Max(1, b.Height);
      System.Threading.ThreadPool.QueueUserWorkItem(_ => {
        Bitmap bmp = null; string err = null;
        lock (d) { try { if (g == gen) bmp = d.RenderPage(i, w, h); } catch (Exception ex) { err = ex.Message; } }
        app.Ui(() => {
          pending.Remove(i);
          if (g != gen || IsDisposed) { if (bmp != null) bmp.Dispose(); return; }
          if (bmp != null) pages[i] = bmp; else if (err != null) loadingText = "第 " + (i + 1) + " 页渲染失败：" + err;
          foreach (var k in new List<int>(pages.Keys)) if (Math.Abs(k - page) > 1) { pages[k].Dispose(); pages.Remove(k); }
          Invalidate();
          if (i == page) { Request(page + 1); Request(page - 1); }   // 预先渲染前后一页，翻页不等
        });
      });
    }

    // ---- 绘制
    protected override void OnPaint(PaintEventArgs e) {
      var g = e.Graphics; g.Clear(T.Bg);
      // 先画正文；TextRenderer 不认裁剪区，画完再用底色盖住标题栏和底栏（和面板同样的做法）
      var body = Body;
      if (doc == null) {
        TextRenderer.DrawText(g, loadingText ?? "", fText, body, T.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
      } else if (doc.PageCount > 0) {
        Bitmap b;
        if (pages.TryGetValue(page, out b)) {
          int x = body.X + (body.Width - b.Width) / 2, y = body.Y + (body.Height - b.Height) / 2;
          g.DrawImage(b, x, y, b.Width, b.Height);
          using (var pen = new Pen(T.Line)) g.DrawRectangle(pen, x - 1, y - 1, b.Width + 1, b.Height + 1);
        } else TextRenderer.DrawText(g, loadingText ?? "正在渲染…", fText, body, T.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
      } else if (doc.Items != null) PaintList(g, body);
      else PaintText(g, body);
      using (var bg = new SolidBrush(T.Bg)) { g.FillRectangle(bg, 0, 0, ClientSize.Width, HeadH); g.FillRectangle(bg, 0, ClientSize.Height - FootH, ClientSize.Width, FootH); }
      using (var pen = new Pen(T.Line)) {
        g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        g.DrawLine(pen, Pad, HeadH - 1, ClientSize.Width - Pad, HeadH - 1); g.DrawLine(pen, Pad, ClientSize.Height - FootH, ClientSize.Width - Pad, ClientSize.Height - FootH);
      }
      var nameR = new Rectangle(Pad, 0, ClientSize.Width - Pad * 2, HeadH);
      TextRenderer.DrawText(g, path == null ? "" : Path.GetFileName(path), fName, nameR, T.Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
      // 底部：说明 + 页码 / 进度
      var foot = new Rectangle(Pad, ClientSize.Height - FootH, ClientSize.Width - Pad * 2, FootH);
      string right = "";
      if (doc != null && doc.PageCount > 1) right = (page + 1) + " / " + doc.PageCount + "   滚轮翻页";
      else if (doc != null && doc.PageCount == 0 && totalH > body.Height) right = "滚轮滚动";
      if (right.Length > 0) TextRenderer.DrawText(g, right, fSmall, foot, T.Sub, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
      int rw = right.Length > 0 ? TextRenderer.MeasureText(right, fSmall).Width + Pad : 0;
      var left = new Rectangle(foot.X, foot.Y, foot.Width - rw, foot.Height);
      TextRenderer.DrawText(g, doc == null ? "" : doc.Info, fSmall, left, T.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    // 文件列表：和面板里的行一样——图标、名字、第二行（大小 / 几项）、右边时间
    void PaintList(Graphics g, Rectangle body) {
      int h = ItemH, y0 = body.Y + (int)(2 * s), ic = (int)(20 * s), gap = (int)(10 * s);
      totalH = doc.Items.Count * h + (int)(4 * s);
      scrollY = Math.Max(0, Math.Min(Math.Max(0, totalH - body.Height), scrollY));
      int first = Math.Max(0, scrollY / h);
      const TextFormatFlags one = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
      for (int i = first; i < doc.Items.Count; i++) {
        int y = y0 + i * h - scrollY; if (y >= body.Bottom) break;
        var it = doc.Items[i]; var r = new Rectangle(body.X - (int)(4 * s), y, body.Width + (int)(8 * s), h);
        if (i == hoverItem) using (var hb = new SolidBrush(T.Hover)) g.FillRectangle(hb, r);
        if (it.Icon == null) { try { it.Icon = app.IconFor(it.Path); } catch { } }
        if (it.Icon != null) g.DrawImage(it.Icon, body.X, y + (h - ic) / 2, ic, ic);
        int tx = body.X + ic + gap, half = h / 2;
        int rw = string.IsNullOrEmpty(it.Right) ? 0 : TextRenderer.MeasureText(it.Right, fSmall).Width;
        TextRenderer.DrawText(g, it.Right ?? "", fSmall, new Rectangle(body.Right - rw, y + (int)(4 * s), rw, half), T.Sub, one | TextFormatFlags.Right);
        TextRenderer.DrawText(g, it.Name, fText, new Rectangle(tx, y + (int)(3 * s), body.Right - tx - rw - gap, half), T.Fg, one);
        TextRenderer.DrawText(g, it.Line2 ?? "", fSmall, new Rectangle(tx, y + half, body.Right - tx, half - (int)(2 * s)), T.Sub, one);
      }
      int end = y0 + doc.Items.Count * h - scrollY;
      if (doc.Truncated && end < body.Bottom) TextRenderer.DrawText(g, "……（后面没有显示）", fSmall, new Rectangle(body.X, end, body.Width, (int)(20 * s)), T.Faint, TF);
    }

    const TextFormatFlags TF = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
    void PaintText(Graphics g, Rectangle body) {
      int y0 = body.Y + (int)(6 * s);
      if (doc.Icon != null) {
        int sz = (int)(48 * s); g.DrawImage(doc.Icon, body.X + (body.Width - sz) / 2, y0, sz, sz); y0 += sz + (int)(14 * s);
      }
      int w = body.Width;
      if (paraH == null || paraW != w) {   // 每段测一次高度，只画看得见的段落
        paraH = new List<int>(doc.Paras.Count); paraW = w; totalH = 0;
        int empty = TextRenderer.MeasureText("字", fText).Height / 2;
        foreach (var p in doc.Paras) {
          int h = p.Length == 0 ? empty : TextRenderer.MeasureText(g, Strip(p), FontOf(p), new Size(w, int.MaxValue), TF).Height + (int)(3 * s);
          paraH.Add(h); totalH += h;
        }
        totalH += y0 - body.Y;
      }
      int y = y0 - scrollY;
      for (int i = 0; i < doc.Paras.Count && y < body.Bottom; i++) {
        int h = paraH[i];
        if (y + h > body.Y && doc.Paras[i].Length > 0) {
          var p = doc.Paras[i];
          TextRenderer.DrawText(g, Strip(p), FontOf(p), new Rectangle(body.X, y, w, h), IsBold(p) ? T.Fg : (doc.Icon != null ? T.Sub : T.Fg), TF);
        }
        y += h;
      }
      if (doc.Truncated && y < body.Bottom) TextRenderer.DrawText(g, "……（后面没有显示）", fSmall, new Rectangle(body.X, y, w, (int)(20 * s)), T.Faint, TF);
    }
    static bool IsBold(string p) { return p.Length > 0 && p[0] == PreviewDoc.Bold; }
    static string Strip(string p) { return IsBold(p) ? p.Substring(1) : p; }
    Font FontOf(string p) { return IsBold(p) ? fBold : (doc != null && doc.Mono && !HasCjk(p) ? fMono : fText); }   // Consolas 没有中文字形
    static bool HasCjk(string p) { foreach (char c in p) if (c >= 0x2E80) return true; return false; }

    protected override void Dispose(bool disposing) {
      if (disposing) { watch.Dispose(); Clear(); fName.Dispose(); fText.Dispose(); fBold.Dispose(); fMono.Dispose(); fSmall.Dispose(); }
      base.Dispose(disposing);
    }
  }

}
