using System;
using System.IO;
using HLAFomReader.App.ViewModels;

namespace HLAFomReader.App.Infrastructure;

/// <summary>Asks where to save a workbook and writes it there. Shared by the screens that export.</summary>
public static class ExcelExport {
    /// <param name="dialogs">Asks for the file name, and whether to try again.</param>
    /// <param name="suggestedName">The file name the save dialog opens with.</param>
    /// <param name="write">Writes the workbook to the path it is given.</param>
    /// <returns>What to tell the user when it was saved, or null when it was not.</returns>
    public static Notice? Save(IDialogService dialogs, string suggestedName, Action<string> write) {
        var path = dialogs.SaveFile("Export to Excel", "Excel Workbook (*.xlsx)|*.xlsx|All Files (*.*)|*.*", suggestedName, "xlsx");
        if (string.IsNullOrWhiteSpace(path)) return null;

        while (true) {
            try {
                write(path);
                return new Notice($"{Path.GetFileName(path)} was saved", "Open Folder", () => FileLocation.Show(path));
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // Excel holding the previous copy open is the usual reason, and closing it is all it takes.
                if (!dialogs.AskAfterError("The File Could Not Be Saved",
                        $"If {Path.GetFileName(path)} is open in Excel, close it and try again. If not, choose Cancel and save it somewhere else.",
                        "Try Again", ErrorDetails.Of(ex)))
                    return null;
            }
        }
    }
}
