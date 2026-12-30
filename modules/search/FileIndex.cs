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

  // ================================================================ 文件名索引（全局搜索用）
  //  只存名字、上级、修改时间，不读文件内容。普通权限逐个文件夹扫（Listary/Everything 读 NTFS 总表要管理员权限）。
  //  扫完存缓存，下次启动先用缓存、后台再重扫一遍；运行中靠 FileSystemWatcher 把新建、修改、删除、改名同步进来（Apply）。
  //  删掉的项名字记成 ""（不挪位置，上级编号不变），重扫时才真正去掉；显示前还会再查一下文件在不在。
  public class FileIndex {
    public readonly List<string> Roots;
    readonly List<string> names = new List<string>();
    readonly List<int> parents = new List<int>();
    readonly List<long> mtimes = new List<long>();
    readonly List<bool> dirs = new List<bool>();
    readonly List<string> inis = new List<string>();              // 拼音首字母串；名字没汉字时为 null
    readonly Dictionary<int, string> dirPath = new Dictionary<int, string>();          // 文件夹 → 完整路径
    readonly Dictionary<string, int> dirIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    public readonly object Sync = new object();
    public int Count { get { lock (Sync) return names.Count; } }
    public DateTime Built;

    public static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "node_modules", "__pycache__", "venv", "site-packages", "$RECYCLE.BIN", "System Volume Information", "WebView2", "EBWebView",
      "Cache", "Code Cache", "GPUCache", "CacheStorage", "Service Worker", "obj", "bin\\Debug", "Temp", "tmp" };

    public FileIndex(IEnumerable<string> roots) { Roots = new List<string>(roots); }

    int Add(string name, int parent, long mtime, bool dir, string full) {
      names.Add(name); parents.Add(parent); mtimes.Add(mtime); dirs.Add(dir);
      inis.Add(Pinyin.HasHan(name) ? Pinyin.Initials(name) : null);
      int i = names.Count - 1;
      if (dir) { dirPath[i] = full; dirIdx[full] = i; }
      return i;
    }

    // ---- 扫描（后台线程调用）；progress 每扫完一批报一次数量
    public void Scan(Func<bool> cancel) {
      foreach (var root in Roots) {
        if (!Directory.Exists(root)) continue;
        int ri; lock (Sync) ri = dirIdx.ContainsKey(root) ? dirIdx[root] : Add(root.TrimEnd('\\'), -1, 0, true, root.TrimEnd('\\'));
        ScanDir(ri, cancel);
        if (cancel()) return;
      }
      Built = DateTime.Now;
    }
    public void ScanDir(int start, Func<bool> cancel) {
      var stack = new Stack<int>(); stack.Push(start);
      while (stack.Count > 0) {
        if (cancel()) return;
        int d = stack.Pop(); string dp; lock (Sync) dp = dirPath[d];
        FileSystemInfo[] items;
        try { items = new DirectoryInfo(dp).GetFileSystemInfos(); } catch { continue; }
        lock (Sync) {
          foreach (var fi in items) {
            FileAttributes a; try { a = fi.Attributes; } catch { continue; }
            if ((a & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
            bool isDir = (a & FileAttributes.Directory) != 0;
            string full = dp + "\\" + fi.Name;
            if (isDir) {
              if ((a & FileAttributes.ReparsePoint) != 0 || fi.Name.StartsWith(".") || SkipDirs.Contains(fi.Name) || dirIdx.ContainsKey(full)) continue;
              stack.Push(Add(fi.Name, d, Ticks(fi), true, full));
            } else Add(fi.Name, d, Ticks(fi), false, full);
          }
        }
      }
    }
    static long Ticks(FileSystemInfo f) { try { return f.LastWriteTimeUtc.Ticks; } catch { return 0; } }

    // ---- 运行中的变化（FileSystemWatcher 攒一批再来）：added 新建 / 改名后的新名字，changed 内容改了，deleted 删除 / 改名前的旧名字
    //      一次线性扫一遍索引（5 万项几毫秒）；同一个路径重复来也没关系
    public void Apply(ICollection<string> added, ICollection<string> changed, ICollection<string> deleted) {
      var want = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // "上级编号|名字" → 1 删 2 改 4 新
      Action<IEnumerable<string>, int> put = (list, flag) => {
        foreach (var full in list) {
          string parent, name; try { parent = Path.GetDirectoryName(full); name = Path.GetFileName(full); } catch { continue; }
          int p; if (parent == null || string.IsNullOrEmpty(name) || !dirIdx.TryGetValue(parent, out p)) continue;   // 上级不在索引里（被跳过的）
          string k = p + "|" + name; int old; want.TryGetValue(k, out old); want[k] = old | flag;
        }
      };
      var newDirs = new List<int>();
      lock (Sync) {
        put(deleted, 1); put(changed, 2); put(added, 4);
        if (want.Count == 0) return;
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var deadDirs = new HashSet<int>();
        for (int i = 0; i < names.Count; i++) {
          if (names[i].Length == 0) continue;
          if (parents[i] >= 0 && deadDirs.Contains(parents[i])) { Kill(i, deadDirs); continue; }   // 删掉的文件夹里面的（子项总在上级后面）
          if (parents[i] < 0) continue;
          string k = parents[i] + "|" + names[i]; int f;
          if (!want.TryGetValue(k, out f)) continue;
          string full = dirPath[parents[i]] + "\\" + names[i];
          bool exists = dirs[i] ? Directory.Exists(full) : File.Exists(full);
          if (!exists) { Kill(i, deadDirs); continue; }
          found.Add(k);
          if ((f & 6) != 0) { try { mtimes[i] = (dirs[i] ? Directory.GetLastWriteTimeUtc(full) : File.GetLastWriteTimeUtc(full)).Ticks; } catch { } }
        }
        foreach (var kv in want) {
          if ((kv.Value & 6) == 0 || found.Contains(kv.Key)) continue;   // 只删的、已经在的不用加
          int bar = kv.Key.IndexOf('|'); int p = int.Parse(kv.Key.Substring(0, bar)); string name = kv.Key.Substring(bar + 1);
          if (names[p].Length == 0 || name.StartsWith(".")) continue;
          string full = dirPath[p] + "\\" + name;
          FileAttributes at; try { at = File.GetAttributes(full); } catch { continue; }   // 已经不在了
          if ((at & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
          bool isDir = (at & FileAttributes.Directory) != 0;
          if (isDir && ((at & FileAttributes.ReparsePoint) != 0 || SkipDirs.Contains(name) || dirIdx.ContainsKey(full))) continue;
          long t = 0; try { t = (isDir ? Directory.GetLastWriteTimeUtc(full) : File.GetLastWriteTimeUtc(full)).Ticks; } catch { }
          int i = Add(name, p, t, isDir, full);
          if (isDir) newDirs.Add(i);
        }
      }
      foreach (int d in newDirs) ScanDir(d, () => false);   // 新文件夹（或改了名的文件夹）：把里面的也扫进来
    }
    void Kill(int i, HashSet<int> deadDirs) {
      if (dirs[i]) { deadDirs.Add(i); string full; if (dirPath.TryGetValue(i, out full)) dirIdx.Remove(full); }
      names[i] = ""; inis[i] = null;
    }

    // ---- 缓存
    const string Magic = "QAIX2";
    public void Save(string file) {
      string tmp = file + ".tmp";
      using (var w = new BinaryWriter(File.Create(tmp), Encoding.UTF8)) {
        lock (Sync) {
          w.Write(Magic); w.Write(string.Join("|", Roots.ToArray())); w.Write(Built.ToBinary()); w.Write(names.Count);
          for (int i = 0; i < names.Count; i++) { w.Write(names[i]); w.Write(parents[i]); w.Write(mtimes[i]); w.Write(dirs[i]); }
        }
      }
      if (File.Exists(file)) File.Delete(file);
      File.Move(tmp, file);
    }
    public static FileIndex Load(string file, List<string> roots) {
      using (var r = new BinaryReader(File.OpenRead(file), Encoding.UTF8)) {
        if (r.ReadString() != Magic) return null;
        if (r.ReadString() != string.Join("|", roots.ToArray())) return null;   // 范围改了：重扫
        var x = new FileIndex(roots); x.Built = DateTime.FromBinary(r.ReadInt64());
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) {
          string name = r.ReadString(); int p = r.ReadInt32(); long t = r.ReadInt64(); bool d = r.ReadBoolean();
          if (name.Length == 0 || (p >= 0 && !x.dirPath.ContainsKey(p))) { x.Add("", p, t, false, null); continue; }   // 已删除的占位
          string full = p < 0 ? name : (d ? x.dirPath[p] + "\\" + name : null);
          x.Add(name, p, t, d, full);
        }
        return x;
      }
    }

    public string FullPath(int i) { lock (Sync) return parents[i] < 0 ? names[i] : dirPath[parents[i]] + "\\" + names[i]; }

    // ---- 搜索：空格分开的每个词都要命中；最后一个词必须命中名字（或它的拼音首字母），前面的词可以命中上级路径
    public class Hit { public string Path; public bool Dir; public long MTime; public int Score; }
    public List<Hit> Search(string query, int max, Dictionary<string, long> recent, Func<bool> cancel) {
      var terms = new List<string>();
      foreach (var t in query.ToLowerInvariant().Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries)) terms.Add(t);
      var res = new List<KeyValuePair<int, int>>();   // (score, idx)
      if (terms.Count == 0) return new List<Hit>();
      string last = terms[terms.Count - 1];
      bool pyOk = last.Length >= 2 && IsAlnum(last);
      long now = DateTime.UtcNow.Ticks;
      lock (Sync) {
        int n = names.Count;
        for (int i = 0; i < n; i++) {
          if ((i & 0xFFF) == 0 && cancel()) return null;
          if (parents[i] < 0) continue;   // 根本身
          string nm = names[i];
          if (nm.Length == 0) continue;   // 已删除
          int sc = NameScore(nm, inis[i], last, pyOk);
          if (sc <= 0) continue;
          if (terms.Count > 1) {   // 其他词：名字或上级路径里有就行
            string pp = dirPath[parents[i]]; bool all = true;
            for (int k = 0; k < terms.Count - 1 && all; k++) {
              string t = terms[k];
              if (nm.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) { sc += 10; continue; }
              if (pp.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) { sc += 5; continue; }
              if (IsAlnum(t) && t.Length >= 2 && inis[i] != null && Pinyin.Find(nm, inis[i], t) >= 0) { sc += 3; continue; }
              all = false;
            }
            if (!all) continue;
          }
          if (dirs[i]) sc += 6;
          long age = now - mtimes[i];
          if (age < TimeSpan.TicksPerDay * 7) sc += 15; else if (age < TimeSpan.TicksPerDay * 30) sc += 8;
          sc -= Math.Min(20, nm.Length / 4);   // 名字短的更像要找的
          res.Add(new KeyValuePair<int, int>(sc, i));
        }
      }
      // 最近打开过的往前排
      if (recent != null && recent.Count > 0)
        for (int k = 0; k < res.Count; k++) {
          string p = FullPath(res[k].Value); long t;
          if (recent.TryGetValue(p, out t)) res[k] = new KeyValuePair<int, int>(res[k].Key + (now - t < TimeSpan.TicksPerDay * 7 ? 60 : 40), res[k].Value);
        }
      res.Sort((a, b) => b.Key.CompareTo(a.Key));
      var hits = new List<Hit>(); int checkedN = 0;
      foreach (var kv in res) {
        if (hits.Count >= max || checkedN > max * 5) break;
        string p = FullPath(kv.Value); bool d; lock (Sync) d = dirs[kv.Value];
        checkedN++;
        if (d ? !Directory.Exists(p) : !File.Exists(p)) continue;   // 已经删了 / 改名了
        long mt; lock (Sync) mt = mtimes[kv.Value];
        hits.Add(new Hit { Path = p, Dir = d, MTime = mt, Score = kv.Key });
      }
      return hits;
    }
    static bool IsAlnum(string s) { foreach (char c in s) if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false; return true; }
    static bool Sep(char c) { return c == ' ' || c == '_' || c == '-' || c == '.' || c == '(' || c == '（' || c == '[' || c == '【' || c == '+' || c == '、'; }

    // 名字和词的匹配分：完全相同 > 开头 > 词首 > 中间 > 拼音首字母
    static int NameScore(string nm, string ini, string t, bool pyOk) {
      int p = nm.IndexOf(t, StringComparison.OrdinalIgnoreCase);
      if (p >= 0) {
        string stem = Path.GetFileNameWithoutExtension(nm);
        if (string.Equals(stem, t, StringComparison.OrdinalIgnoreCase) || string.Equals(nm, t, StringComparison.OrdinalIgnoreCase)) return 100;
        if (p == 0) return 70;
        if (Sep(nm[p - 1]) || (Pinyin.IsHan(nm[p]) != Pinyin.IsHan(nm[p - 1]))) return 50;
        return 35;
      }
      if (pyOk && ini != null) {
        int q = Pinyin.Find(nm, ini, t);
        if (q >= 0) return q == 0 || Sep(nm[q - 1]) ? 30 : 20;
      }
      return 0;
    }
  }

}
