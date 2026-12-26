using System;
using System.IO;
using System.Windows;
using HLAFomReader.App.Infrastructure;
using Microsoft.Win32;

namespace HLAFomReader.App.Views;

/// <summary>The two questions about a registry file that both the first window and Settings ask.</summary>
public static class RegistryFileDialogs {
    private const string Filter =
        "Registry File (*.db)|*.db|"
        + "Other Registry Files (*.db;*.sqlite;*.sqlite3)|*.db;*.sqlite;*.sqlite3|"
        + "All Files (*.*)|*.*";

    /// <summary>Asks for a registry file that exists.</summary>
    /// <param name="near">A path whose folder the dialog opens in.</param>
    /// <returns>Its path, or null when the user backed out.</returns>
    public static string? ChooseExisting(Window? owner, string near) {
        var dialog = new OpenFileDialog {
            Title = "Open a Registry File",
            Filter = Filter,
            InitialDirectory = FolderOf(near),
            CheckFileExists = true,
            CheckPathExists = true,
        };

        return ModalScrim.ShowModal(dialog, owner) == true ? dialog.FileName : null;
    }

    /// <summary>Asks where a new registry file should go.</summary>
    /// <param name="suggested">The path the dialog opens on.</param>
    /// <returns>Its path, with nothing there yet unless the user agreed to replace it, or null when they backed out.</returns>
    public static string? ChooseNew(Window? owner, string suggested) {
        var dialog = new SaveFileDialog {
            Title = "Create a Registry File",
            Filter = Filter,
            InitialDirectory = FolderOf(suggested),
            FileName = Path.GetFileName(suggested),
            DefaultExt = "db",
            AddExtension = true,
            OverwritePrompt = true,
        };

        return ModalScrim.ShowModal(dialog, owner) == true ? dialog.FileName : null;
    }

    /// <summary>
    /// Moves whatever is at <paramref name="path"/> to the Recycle Bin. Without that, "new" would open
    /// the old file, with its own FOMs and password.
    /// </summary>
    /// <returns>False when the old file is still there, because it could not be moved or the user kept it.</returns>
    public static bool MakeRoomFor(Window? owner, string path) {
        if (File.Exists(path) && !RecycleBin.Covers(path)
            && !MessageWindow.Show(owner, new Message($"Delete the Old {Path.GetFileName(path)}?",
                "This drive has no Recycle Bin, so the old file and every FOM in it cannot be brought back.",
                "Delete", "Cancel", IsDestructive: true)))
            return false;

        try {
            RecycleBin.SendDatabase(path);
            return true;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) {
            MessageWindow.Show(owner, new Message("The Old File Could Not Be Replaced",
                $"{Path.GetFileName(path)} may be open in another program. Close it and try again, or choose another name.",
                Details: ErrorDetails.Of(ex)));
            return false;
        }
    }

    private static string FolderOf(string path) =>
        Path.GetDirectoryName(path) is { Length: > 0 } folder && Directory.Exists(folder) ? folder : "";
}
