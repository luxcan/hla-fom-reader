using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualBasic.FileIO;

namespace HLAFomReader.App.Infrastructure;

/// <summary>
/// Moves a registry database the user chose to replace into the Windows Recycle Bin, so a wrong
/// choice can still be undone.
/// </summary>
public static class RecycleBin {
    /// <summary>
    /// The files that make up the database at <paramref name="path"/> and exist on disk: the file
    /// itself and SQLite's <c>-wal</c> and <c>-shm</c> sidecars, which belong to it and would be
    /// replayed into a new database created at the same path.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    public static IReadOnlyList<string> DatabaseFiles(string path) {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A database path is required.", nameof(path));

        return new[] { path, path + "-wal", path + "-shm" }.Where(File.Exists).ToList();
    }

    /// <summary>
    /// Whether Windows keeps what is deleted from the drive <paramref name="path"/> is on. A network
    /// share or a USB stick has no Recycle Bin, and there Windows deletes for good without saying so.
    /// </summary>
    public static bool Covers(string path) {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        return root is { Length: > 0 } && !root.StartsWith(@"\\", StringComparison.Ordinal)
               && new DriveInfo(root).DriveType == DriveType.Fixed;
    }

    /// <summary>Moves every file of the database at <paramref name="path"/> to the Recycle Bin.</summary>
    /// <exception cref="IOException">A file is in use or could not be moved.</exception>
    /// <exception cref="UnauthorizedAccessException">A file may not be moved by this user.</exception>
    public static void SendDatabase(string path) {
        foreach (var file in DatabaseFiles(path))
            FileSystem.DeleteFile(file, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
