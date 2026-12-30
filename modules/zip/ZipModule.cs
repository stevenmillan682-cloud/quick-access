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

  // 压缩包：收到的 zip 会看里面的文件名（供关注规则用）；列表里的 zip 可一键解压（不会覆盖任何文件）
  public class ZipModule : ModuleBase, IRowActionModule {
    public override string Id { get { return "zip"; } }
    public override string Name { get { return "压缩包"; } }
    public override string Description { get { return "检查 zip 里的文件名（用于关注规则）；列表里的 zip 可一键解压到对应项目文件夹。rar、7z 需要另装 7-Zip，暂不支持"; } }
    public override int Order { get { return 400; } }

    public void AddActions(Row row, string tab, List<RowAction> actions) {
      if (row.Path == null || row.Kind == RowKind.Case) return;
      string path = row.Path, ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
      if (ext == ".rar" || ext == ".7z") {
        actions.Add(new RowAction { Id = "zip-na", Button = false, MenuText = "解压（rar/7z 需要安装 7-Zip）", Enabled = false });
        return;
      }
      if (ext != ".zip") return;
      CaseInfo c = row.Recv != null ? row.Recv.Case : null;
      string here = System.IO.Path.GetDirectoryName(path);
      if (c != null)   // 收到的 zip：解压到猜到的项目文件夹
        actions.Add(new RowAction { Id = "zip", Glyph = "", Fallback = "解", Tip = "解压到 " + c.Label, MenuText = "解压到 " + c.Label, Run = () => App.ExtractZip(path, c.Key) });
      else             // 其他 zip：解压到它所在的文件夹
        actions.Add(new RowAction { Id = "zip", Glyph = "", Fallback = "解", Tip = "解压到当前文件夹", MenuText = "解压到当前文件夹", Run = () => App.ExtractZip(path, here) });
      actions.Add(new RowAction { Id = "zip-other", Button = false, MenuText = "解压到其他文件夹…", Run = () => {
        using (var d = new FolderBrowserDialog()) { d.Description = "解压到哪个文件夹"; if (d.ShowDialog(App.Panel) == DialogResult.OK) App.ExtractZip(path, d.SelectedPath); }
      } });
    }
  }

}
