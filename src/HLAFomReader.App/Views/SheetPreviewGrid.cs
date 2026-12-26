using System.Windows;
using System.Windows.Controls;
using HLAFomReader.App.ViewModels;

namespace HLAFomReader.App.Views;

/// <summary>
/// Draws a <see cref="SheetPreview"/> as a read-only grid, with merged cells spanning their rows
/// and columns the way Excel shows them. A DataGrid cannot span cells, hence this control.
/// </summary>
public sealed class SheetPreviewGrid : ScrollViewer {
    /// <summary>Identifies the <see cref="Sheet"/> property.</summary>
    public static readonly DependencyProperty SheetProperty = DependencyProperty.Register(
        nameof(Sheet), typeof(SheetPreview), typeof(SheetPreviewGrid),
        new PropertyMetadata(null, (owner, _) => ((SheetPreviewGrid)owner).Rebuild()));

    /// <summary>Builds an empty grid that scrolls both ways.</summary>
    public SheetPreviewGrid() {
        // An implicit style applies only to the exact type it names, so this subclass would get
        // WPF's own ScrollViewer look (a white corner and light scroll bars in the dark theme).
        // Taking the theme's ScrollViewer style by reference keeps it in step with the theme.
        SetResourceReference(StyleProperty, typeof(ScrollViewer));

        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        SetResourceReference(BackgroundProperty, "SurfaceBackground");
        SetResourceReference(BorderBrushProperty, "ControlBorder");
        BorderThickness = new Thickness(1);
    }

    /// <summary>The sheet to draw.</summary>
    public SheetPreview? Sheet {
        get => (SheetPreview?)GetValue(SheetProperty);
        set => SetValue(SheetProperty, value);
    }

    private void Rebuild() {
        var sheet = Sheet ?? SheetPreview.Empty;
        var grid = new Grid();

        foreach (var _ in sheet.Columns)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var row = 0; row <= sheet.RowCount; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var column = 0; column < sheet.Columns.Count; column++)
            grid.Children.Add(HeaderCell(sheet.Columns[column], column));

        foreach (var cell in sheet.Cells)
            grid.Children.Add(BodyCell(cell));

        Content = grid;
    }

    private static Border HeaderCell(string text, int column) {
        var label = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

        var border = Frame(label);
        border.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBackground");
        Grid.SetColumn(border, column);
        return border;
    }

    private static Border BodyCell(SheetPreviewCell cell) {
        var label = new TextBlock { Text = cell.Text };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

        // Merged cells are top-aligned in the workbook, so the name sits on the block's first row.
        var border = Frame(label);
        Grid.SetRow(border, cell.Row + 1);
        Grid.SetColumn(border, cell.Column);
        Grid.SetRowSpan(border, cell.RowSpan);
        Grid.SetColumnSpan(border, cell.ColumnSpan);
        return border;
    }

    private static Border Frame(TextBlock label) {
        label.VerticalAlignment = VerticalAlignment.Top;
        var border = new Border {
            Child = label,
            Padding = new Thickness(10, 6, 14, 6),
            BorderThickness = new Thickness(0, 0, 1, 1),
        };
        border.SetResourceReference(Border.BorderBrushProperty, "Divider");
        return border;
    }
}
