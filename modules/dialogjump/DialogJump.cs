using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace QuickAccess {

  // 文件对话框一键跳转的底层：认对话框、取资源管理器的当前文件夹、让对话框跳过去。
  // 不依赖 App，真机测试脚本可以直接用（见 DialogJumpWatcher）。
  public static class DialogJump {
    const int WM_SETTEXT = 0x000C, WM_GETTEXT = 0x000D, WM_GETTEXTLENGTH = 0x000E, WM_COMMAND = 0x0111;
    const int SMTO_ABORTIFHUNG = 0x0002, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, VK_RETURN = 0x0D;
    const int ID_FILENAME_COMBO = 0x47C, ID_FILENAME_EDIT = 0x480, ID_SAVE_EDIT = 1001, IDOK = 1;

    delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc f, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool altTab);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, StringBuilder l, int flags, int timeout, out IntPtr result);
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    public static string ClassOf(IntPtr h) {
      if (h == IntPtr.Zero) return "";
      var sb = new StringBuilder(256); GetClassName(h, sb, sb.Capacity); return sb.ToString();
    }

    static List<IntPtr> Descendants(IntPtr h) {
      var list = new List<IntPtr>();
      EnumChildWindows(h, (c, p) => { list.Add(c); return true; }, IntPtr.Zero);
      return list;
    }

    // 是不是「打开 / 另存为 / 选择文件夹」这类文件对话框：类名 #32770，里面有文件名框（控件 1148 或 1152），并且有文件列表。
    // 普通消息框、老式「浏览文件夹」树形对话框都返回 false。
    public static bool IsFileDialog(IntPtr h) {
      if (h == IntPtr.Zero || !IsWindow(h) || ClassOf(h) != "#32770") return false;
      bool view = false;
      foreach (var c in Descendants(h)) {
        string cls = ClassOf(c);
        if (cls == "DirectUIHWND" || cls == "SHELLDLL_DefView") { view = true; break; }
      }
      return view && FileNameEdit(h) != IntPtr.Zero;
    }

    public static bool IsExplorer(IntPtr h) {
      string c = ClassOf(h); return c == "CabinetWClass" || c == "ExploreWClass";
    }

    // 文件名输入框。三种样式：
    //   「打开」：控件 1148（ComboBoxEx32 → ComboBox → Edit，或直接是 Edit）
    //   「另存为」：FloatNotifySink → ComboBox → Edit（控件 1001）
    //   「选择文件夹」和老式对话框：Edit（控件 1152）
    public static IntPtr FileNameEdit(IntPtr dlg) {
      IntPtr combo = IntPtr.Zero, save = IntPtr.Zero, edt1 = IntPtr.Zero;
      foreach (var c in Descendants(dlg)) {
        int id = GetDlgCtrlID(c); string cls = ClassOf(c);
        if (id == ID_FILENAME_COMBO && combo == IntPtr.Zero) {
          if (cls == "Edit") combo = c;
          else {
            IntPtr x = c;
            if (cls == "ComboBoxEx32") x = FindWindowEx(c, IntPtr.Zero, "ComboBox", null);
            if (x != IntPtr.Zero) combo = FindWindowEx(x, IntPtr.Zero, "Edit", null);
          }
        }
        if (cls == "Edit" && id == ID_SAVE_EDIT && save == IntPtr.Zero) {
          IntPtr cb = GetParent(c);
          if (ClassOf(cb) == "ComboBox" && ClassOf(GetParent(cb)) == "FloatNotifySink") save = c;
        }
        if (id == ID_FILENAME_EDIT && cls == "Edit" && edt1 == IntPtr.Zero) edt1 = c;
      }
      if (combo != IntPtr.Zero) return combo;
      if (save != IntPtr.Zero) return save;
      return edt1;
    }

    public static string GetText(IntPtr h) {
      IntPtr r;
      if (SendMessageTimeout(h, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 1000, out r) == IntPtr.Zero) return null;
      var sb = new StringBuilder(Math.Max(16, r.ToInt32() + 2));
      if (SendMessageTimeout(h, WM_GETTEXT, (IntPtr)sb.Capacity, sb, SMTO_ABORTIFHUNG, 1000, out r) == IntPtr.Zero) return null;
      return sb.ToString();
    }
    static bool SetText(IntPtr h, string s) {
      IntPtr r; return SendMessageTimeout(h, WM_SETTEXT, IntPtr.Zero, s, SMTO_ABORTIFHUNG, 1000, out r) != IntPtr.Zero && r != IntPtr.Zero;
    }

    // 对话框（或资源管理器）地址栏现在显示的位置，如「地址: D:\Work」→「D:\Work」；取不到返回 null
    public static string AddressOf(IntPtr h) {
      foreach (var c in Descendants(h)) {
        if (ClassOf(c) != "Breadcrumb Parent") continue;
        IntPtr tb = FindWindowEx(c, IntPtr.Zero, "ToolbarWindow32", null);
        if (tb == IntPtr.Zero) return null;
        return ParseAddress(GetText(tb));
      }
      return null;
    }
    public static string ParseAddress(string t) {
      if (string.IsNullOrEmpty(t)) return null;
      int i = t.IndexOf(": "); if (i < 0) i = t.IndexOf("：");
      if (i >= 0 && i < 20) t = t.Substring(i + (t[i] == ':' ? 2 : 1));
      return t.Trim();
    }

    // 把 Shell 给的位置变成真实的文件夹路径：「此电脑」、库、网络位置等返回 null
    public static string NormPath(string p) {
      if (string.IsNullOrEmpty(p)) return null;
      try {
        if (p.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) p = new Uri(p).LocalPath;
        if (p.StartsWith("::") || p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return null;
        if (!Path.IsPathRooted(p) || !Directory.Exists(p)) return null;
        return p;
      } catch { return null; }
    }

    public static bool SamePath(string a, string b) {
      if (a == null || b == null) return false;
      return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    static object Get(object o, string prop) { return o.GetType().InvokeMember(prop, System.Reflection.BindingFlags.GetProperty, null, o, null); }
    static object Call(object o, string m, params object[] a) { return o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, o, a); }

    // 资源管理器窗口当前所在的文件夹（Shell.Application.Windows() 里按窗口句柄找）
    public static string ExplorerPath(IntPtr hwnd) {
      object shell = null, wins = null;
      try {
        var t = Type.GetTypeFromProgID("Shell.Application"); if (t == null) return null;
        shell = Activator.CreateInstance(t);
        wins = Call(shell, "Windows");
        int n = Convert.ToInt32(Get(wins, "Count"));
        for (int i = 0; i < n; i++) {
          object w = null;
          try {
            w = Call(wins, "Item", i); if (w == null) continue;
            long h = Convert.ToInt64(Get(w, "HWND"));
            if (h != hwnd.ToInt64()) continue;
            string p = null;
            try { object doc = Get(w, "Document"); object f = Get(doc, "Folder"); object self = Get(f, "Self"); p = (string)Get(self, "Path"); } catch { }
            string r = NormPath(p);
            if (r == null) { try { r = NormPath((string)Get(w, "LocationURL")); } catch { } }
            return r;
          } catch { }
          finally { if (w != null && Marshal.IsComObject(w)) Marshal.ReleaseComObject(w); }
        }
      } catch { }
      finally {
        if (wins != null && Marshal.IsComObject(wins)) Marshal.ReleaseComObject(wins);
        if (shell != null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
      }
      return null;
    }

    // 地址栏里平时藏着的输入框（Address Band Root → … → ComboBoxEx32 → ComboBox → Edit）
    public static IntPtr AddressEdit(IntPtr dlg) {
      foreach (var c in Descendants(dlg)) {
        if (ClassOf(c) != "Address Band Root") continue;
        foreach (var x in Descendants(c)) {
          if (ClassOf(x) != "ComboBoxEx32") continue;
          IntPtr cb = FindWindowEx(x, IntPtr.Zero, "ComboBox", null);
          IntPtr e = cb != IntPtr.Zero ? FindWindowEx(cb, IntPtr.Zero, "Edit", null) : IntPtr.Zero;
          if (e != IntPtr.Zero) return e;
        }
      }
      return IntPtr.Zero;
    }

    // 地址栏的输入框要点过一次地址栏才会生成：往地址栏最右边的空白处发一次单击（只是窗口消息，不动鼠标），等它出来
    static IntPtr EnsureAddressEdit(IntPtr dlg) {
      IntPtr e = AddressEdit(dlg); if (e != IntPtr.Zero) return e;
      IntPtr crumb = IntPtr.Zero;
      foreach (var c in Descendants(dlg)) if (ClassOf(c) == "Breadcrumb Parent") { crumb = FindWindowEx(c, IntPtr.Zero, "ToolbarWindow32", null); break; }
      if (crumb == IntPtr.Zero) return IntPtr.Zero;
      RECT rc; if (!GetClientRect(crumb, out rc) || rc.R < 10) return IntPtr.Zero;
      IntPtr pos = (IntPtr)(((rc.B / 2) << 16) | ((rc.R - 4) & 0xFFFF));
      PostMessage(crumb, 0x0201, (IntPtr)1, pos);   // WM_LBUTTONDOWN
      PostMessage(crumb, 0x0202, IntPtr.Zero, pos); // WM_LBUTTONUP
      var sw = Stopwatch.StartNew();
      while (sw.ElapsedMilliseconds < 800) {
        System.Threading.Thread.Sleep(30);
        e = AddressEdit(dlg); if (e != IntPtr.Zero) return e;
      }
      return IntPtr.Zero;
    }

    static bool WaitArrive(IntPtr dlg, string folder, int ms) {
      var sw = Stopwatch.StartNew();
      while (sw.ElapsedMilliseconds < ms) {
        if (!IsWindow(dlg)) return false;
        if (SamePath(AddressOf(dlg), folder)) return true;
        System.Threading.Thread.Sleep(30);
      }
      return false;
    }

    // 让对话框跳到 folder。返回 null = 成功，否则是原因。
    // 办法一（优先）：在对话框地址栏里填路径、回车——只是进入文件夹，不碰文件名，也不会替用户按「确定」。
    // 办法二（地址栏不行时，只用于「打开 / 另存为」）：文件名框临时换成文件夹路径 → 按「打开/保存」（对话框会进入文件夹）→ 恢复原来的文件名。
    //   「选择文件夹」对话框不用办法二：按确定可能直接把那个文件夹选上并关掉对话框。
    public static string Jump(IntPtr dlg, string folder) { string how; return Jump(dlg, folder, out how); }
    public static string Jump(IntPtr dlg, string folder, out string how) {
      how = null;
      if (!IsFileDialog(dlg)) return "不是文件对话框";
      IntPtr ed = FileNameEdit(dlg); if (ed == IntPtr.Zero) return "找不到文件名框";
      IntPtr addr = EnsureAddressEdit(dlg);
      if (addr != IntPtr.Zero) {
        if (!SetText(addr, folder)) return "改不了地址栏（对方可能是管理员权限程序）";
        // 回车直接交给地址栏的窗口过程，不经过对话框的消息循环（经过的话会被当成按「确定」）
        IntPtr r0;
        SendMessageTimeout(addr, WM_KEYDOWN, (IntPtr)VK_RETURN, (IntPtr)0x001C0001, SMTO_ABORTIFHUNG, 2000, out r0);
        SendMessageTimeout(addr, WM_KEYUP, (IntPtr)VK_RETURN, unchecked((IntPtr)(int)0xC01C0001), SMTO_ABORTIFHUNG, 2000, out r0);
        if (WaitArrive(dlg, folder, 1500)) { how = "地址栏"; return null; }
        if (!IsWindow(dlg)) return "对话框关掉了";
      }
      // 「选择文件夹」对话框（输入框是控件 1152）：只用地址栏，不按确定
      if (GetDlgCtrlID(ed) == ID_FILENAME_EDIT) return addr == IntPtr.Zero ? "地址栏还没准备好，再点一次试试" : "地址栏跳转没生效";
      string old = GetText(ed);
      if (old == null) return "读不到文件名框（对方可能是管理员权限程序）";
      if (!SetText(ed, folder)) return "改不了文件名框（对方可能是管理员权限程序）";
      IntPtr r;
      SendMessageTimeout(dlg, WM_COMMAND, (IntPtr)IDOK, GetDlgItem(dlg, IDOK), SMTO_ABORTIFHUNG, 3000, out r);
      bool arrived = WaitArrive(dlg, folder, 1500);
      if (!IsWindow(dlg)) return "对话框关掉了";
      SetText(ed, old);   // 另存为不能丢文件名
      System.Threading.Thread.Sleep(60);
      if (IsWindow(dlg) && GetText(ed) != old) SetText(ed, old);
      how = "文件名框";
      return arrived ? null : "已发出跳转，但没确认到地址栏变化";
    }

    // 把窗口带回前台（我们不是前台程序，借当前前台线程的输入状态）
    public static void Front(IntPtr h) {
      try {
        if (IsIconic(h)) ShowWindow(h, 9);
        IntPtr fg = GetForegroundWindow(); int pid;
        uint ft = GetWindowThreadProcessId(fg, out pid), me = GetCurrentThreadId();
        bool att = ft != 0 && ft != me && AttachThreadInput(me, ft, true);
        BringWindowToTop(h); SetForegroundWindow(h);
        if (att) AttachThreadInput(me, ft, false);
        if (GetForegroundWindow() != h) SwitchToThisWindow(h, true);   // 备用：Alt+Tab 用的同一个办法
      } catch { }
    }
  }

  // 盯前台窗口：先激活了文件对话框、接着激活资源管理器，就让对话框跳到资源管理器的文件夹并回到前台。
  public class DialogJumpWatcher {
    const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObj, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc f, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);

    WinEventProc proc;      // 存在字段里，防止被回收
    IntPtr hook;
    IntPtr dialog;          // 最近一个前台的文件对话框（之后没切到别的程序）
    IntPtr pendingExplorer;
    Timer timer;
    public Action<string> Log;
    public bool Verbose;    // 每次前台变化都记日志（排查用）
    public bool Running { get { return hook != IntPtr.Zero; } }

    // 切换途中会经过的窗口：任务栏、桌面、Alt+Tab 界面等，不算「切到了别的程序」
    static readonly string[] Passing = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "MultitaskingViewFrame",
      "TaskSwitcherWnd", "TaskListThumbnailWnd", "ForegroundStaging", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow", "NotifyIconOverflowWindow", "" };

    public void Start() {
      if (hook != IntPtr.Zero) return;
      proc = OnEvent;
      hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
      timer = new Timer { Interval = 60 };
      timer.Tick += (o, e) => { timer.Stop(); var ex = pendingExplorer; pendingExplorer = IntPtr.Zero; DoJump(ex); };
      IntPtr fg = DialogJump.GetForegroundWindow();
      if (DialogJump.ClassOf(fg) == "#32770") dialog = fg;
      Say("开始" + (hook == IntPtr.Zero ? "（挂钩失败）" : ""));
    }

    public void Stop() {
      if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
      if (timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
      dialog = IntPtr.Zero; pendingExplorer = IntPtr.Zero;
    }

    void Say(string s) { if (Log != null) try { Log(DateTime.Now.ToString("HH:mm:ss.fff ") + s); } catch { } }

    void OnEvent(IntPtr hk, uint ev, IntPtr hwnd, int idObj, int idChild, uint thread, uint time) {
      try {
        if (hwnd == IntPtr.Zero || idObj != 0) return;
        if (Verbose) Say("前台 → " + DialogJump.ClassOf(hwnd) + " " + hwnd);
        // 对话框刚弹出时里面的控件可能还没建好，先记下所有 #32770，真要跳时再确认是不是文件对话框
        if (DialogJump.ClassOf(hwnd) == "#32770") { if (dialog != hwnd) Say("记住对话框 " + hwnd); dialog = hwnd; return; }
        if (DialogJump.IsExplorer(hwnd)) {
          if (dialog != IntPtr.Zero && DialogJump.IsWindow(dialog) && timer != null) { pendingExplorer = hwnd; timer.Stop(); timer.Start(); }
          return;
        }
        string cls = DialogJump.ClassOf(hwnd);
        if (Array.IndexOf(Passing, cls) >= 0) return;
        if (dialog != IntPtr.Zero) Say("切到别的窗口（" + cls + "），不再跳");
        dialog = IntPtr.Zero;
      } catch (Exception ex) { Say("出错 " + ex.Message); }
    }

    void DoJump(IntPtr explorer) {
      try {
        IntPtr dlg = dialog;
        if (explorer == IntPtr.Zero || dlg == IntPtr.Zero) return;
        if (!DialogJump.IsWindow(dlg) || !DialogJump.IsWindowVisible(dlg)) { dialog = IntPtr.Zero; return; }
        if (!DialogJump.IsFileDialog(dlg)) { Say("上一个对话框不是文件对话框，不跳"); return; }
        if (DialogJump.GetForegroundWindow() != explorer) { Say("资源管理器已不在前台，不跳"); return; }
        string path = DialogJump.ExplorerPath(explorer);
        if (path == null) { Say("这个资源管理器窗口不是普通文件夹（此电脑、库等），不跳"); return; }
        string err = null;
        if (DialogJump.SamePath(DialogJump.AddressOf(dlg), path)) Say("对话框已经在 " + path);
        else { string how; err = DialogJump.Jump(dlg, path, out how); Say("跳到 " + path + "：" + (err ?? "成功（" + how + "）")); }
        if (DialogJump.IsWindow(dlg)) DialogJump.Front(dlg);
      } catch (Exception ex) { Say("出错 " + ex.Message); }
    }
  }

  public class DialogJumpModule : ModuleBase, ISelfTestModule {
    public override string Id { get { return "dialogjump"; } }
    public override string Name { get { return "对话框跳到当前文件夹"; } }
    public override string Description { get { return "弹出「打开 / 另存为 / 选择文件夹」对话框时，点一下已经打开的资源管理器窗口（点空白处就行），对话框就切到那个文件夹并回到前面，另存为的文件名不变。Listary 的 Quick Switch 也有这个功能，两个只开一个"; } }
    public override bool DefaultOn { get { return false; } }
    public override int Order { get { return 460; } }

    DialogJumpWatcher w;
    public override void Start(App app) { base.Start(app); w = new DialogJumpWatcher(); w.Start(); }
    public override void Stop() { if (w != null) { w.Stop(); w = null; } }

    public void SelfTest(string dir, Action<string, Func<string>> check) {
      check("路径：普通文件夹", () => { Need(DialogJump.NormPath(dir) == dir, "应原样返回"); return null; });
      check("路径：file:// 地址", () => {
        string sub = Path.Combine(dir, "a b"); Directory.CreateDirectory(sub);
        string got = DialogJump.NormPath(new Uri(sub).AbsoluteUri);
        Need(DialogJump.SamePath(got, sub), "得到 " + got); return null; });
      check("路径：此电脑、不存在的文件夹不跳", () => {
        Need(DialogJump.NormPath("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}") == null, "此电脑没被排除");
        Need(DialogJump.NormPath(Path.Combine(dir, "没有这个")) == null, "不存在的被当成路径");
        Need(DialogJump.NormPath("") == null && DialogJump.NormPath(null) == null, "空的"); return null; });
      check("地址栏文字", () => {
        Need(DialogJump.ParseAddress("地址: D:\\工作") == "D:\\工作", "中文");
        Need(DialogJump.ParseAddress("Address: C:\\Users") == "C:\\Users", "英文");
        Need(DialogJump.SamePath("D:\\工作\\", "d:\\工作"), "比较"); return null; });
      check("普通窗口不算文件对话框", () => {
        using (var f = new Form { ShowInTaskbar = false }) {
          f.Controls.Add(new TextBox()); var h = f.Handle;
          Need(!DialogJump.IsFileDialog(h), "普通窗口被认成对话框");
          Need(!DialogJump.IsFileDialog(IntPtr.Zero), "空句柄");
          Need(!DialogJump.IsExplorer(h), "普通窗口被认成资源管理器");
          Need(DialogJump.Jump(h, dir) != null, "对普通窗口跳转应该失败");
        }
        return null; });
      check("挂钩开关", () => {
        var x = new DialogJumpWatcher(); x.Start(); bool ok = x.Running; x.Stop(); x.Stop(); x.Start(); x.Stop();
        Need(!x.Running, "停不掉"); return ok ? "挂上了" : "这个会话里挂不上（无桌面），已跳过";
      });
    }
    static void Need(bool ok, string msg) { if (!ok) throw new Exception(msg); }
  }
}
