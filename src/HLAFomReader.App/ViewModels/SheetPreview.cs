using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HLAFomReader.Core.Reporting;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// The top of a sheet as the window shows it: the header names the columns, and each body cell
/// carries the rows and columns it spans, so merged cells show as one cell the way Excel shows them.
/// </summary>
/// <param name="Columns">The header row's text, one entry per column.</param>
/// <param name="RowCount">How many body rows the preview has.</param>
/// <param name="Cells">The body cells, minus those a merge covers.</param>
public sealed record SheetPreview(IReadOnlyList<string> Columns, int RowCount, IReadOnlyList<SheetPreviewCell> Cells) {
    /// <summary>A preview with no columns and no rows.</summary>
    public static SheetPreview Empty { get; } = new(Array.Empty<string>(), 0, Array.Empty<SheetPreviewCell>());

    /// <summary>
    /// Takes the header and up to <paramref name="rowLimit"/> body rows of <paramref name="sheet"/>,
    /// whose first row is its header. A merge that runs past the limit is cut at the last row shown.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="sheet"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rowLimit"/> is below 0.</exception>
    public static SheetPreview From(XlsxSheet sheet, int rowLimit) {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentOutOfRangeException.ThrowIfNegative(rowLimit);
        if (sheet.Rows.Count == 0) return Empty;

        var columns = sheet.Rows[0].Select(CellText).ToList();
        var body = sheet.Rows.Skip(1).Take(rowLimit).ToList();

        // Merges count rows and columns from 1, header included; the preview counts body rows from 0.
        var mergeAt = new Dictionary<(int Row, int Column), XlsxMerge>();
        var covered = new HashSet<(int Row, int Column)>();
        foreach (var merge in sheet.Merges) {
            var top = merge.FirstRow - 2;
            if (top < 0 || top >= body.Count) continue;

            mergeAt[(top, merge.FirstColumn - 1)] = merge;
            for (var row = top; row <= Math.Min(merge.LastRow - 2, body.Count - 1); row++)
                for (var column = merge.FirstColumn - 1; column < merge.LastColumn; column++)
                    if (row != top || column != merge.FirstColumn - 1) covered.Add((row, column));
        }

        var cells = new List<SheetPreviewCell>();
        for (var row = 0; row < body.Count; row++) {
            for (var column = 0; column < columns.Count; column++) {
                if (covered.Contains((row, column))) continue;

                var text = column < body[row].Count ? CellText(body[row][column]) : "";
                var (rowSpan, columnSpan) = mergeAt.TryGetValue((row, column), out var merge)
                    ? (Math.Min(merge.LastRow - 2, body.Count - 1) - row + 1, merge.LastColumn - merge.FirstColumn + 1)
                    : (1, 1);

                cells.Add(new SheetPreviewCell(row, column, rowSpan, columnSpan, text));
            }
        }

        return new SheetPreview(columns, body.Count, cells);
    }

    /// <summary>The cell that starts at <paramref name="row"/> and <paramref name="column"/>, or null where a merge covers it.</summary>
    public SheetPreviewCell? CellAt(int row, int column) =>
        Cells.FirstOrDefault(cell => cell.Row == row && cell.Column == column);

    private static string CellText(XlsxCell cell) =>
        cell.Text ?? (cell.Number is { } number ? number.ToString(CultureInfo.CurrentCulture) : "");
}

/// <summary>One body cell of a <see cref="SheetPreview"/>, counted from 0.</summary>
public sealed record SheetPreviewCell(int Row, int Column, int RowSpan, int ColumnSpan, string Text);
