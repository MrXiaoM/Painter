using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Painter;

namespace Facial.Views;

// 不依赖启动工作目录或系统最近文件列表。工程、画材、视频和导出互不抢目录。
internal sealed class FileLocations
{
    readonly string path = Path.Combine(Store.Root, "locations.json");
    readonly Dictionary<string, string> last = [];

    internal FileLocations()
    {
        try
        {
            if (File.Exists(path)) last = Store.Read<Dictionary<string, string>>(path);
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    internal string Initial(string kind) => last.TryGetValue(kind, out var folder) &&
        !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder) && Directory.Exists(folder) ? folder : AppContext.BaseDirectory;

    internal void Remember(string kind, string file)
    {
        var folder = Path.GetDirectoryName(file);
        if (folder == null || !Directory.Exists(folder) || last.GetValueOrDefault(kind) == folder) return;
        last[kind] = folder;
        try
        {
            Directory.CreateDirectory(Store.Root);
            Store.Save(path, last);
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    public bool Pick(Window owner, FileDialog dialog, string kind)
    {
        dialog.InitialDirectory = Initial(kind);
        dialog.RestoreDirectory = true;
        dialog.AddToRecent = false;
        if (dialog.ShowDialog(owner) != true) return false;
        Remember(kind, dialog.FileName);
        return true;
    }
}
