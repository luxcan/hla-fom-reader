using System.Diagnostics;
using System.IO;

namespace HLAFomReader.App.Infrastructure;

/// <summary>Shows where a file is, in File Explorer.</summary>
public static class FileLocation {
    /// <summary>Opens the folder with the file selected, or the folder alone when the file has gone.</summary>
    /// <returns>False when the folder is not there either.</returns>
    public static bool Show(string path) {
        var folder = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return false;

        var argument = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{folder}\"";
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", argument) { UseShellExecute = true });
        return true;
    }
}
