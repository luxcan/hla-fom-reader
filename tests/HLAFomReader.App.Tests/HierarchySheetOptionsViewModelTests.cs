using System.Collections.Generic;
using System.Linq;
using HLAFomReader.App.ViewModels;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>The export window's hierarchy choices and the preview they drive.</summary>
public sealed class HierarchySheetOptionsViewModelTests {
    private static FomDocument Harbour() => TestDocuments.Harbour();

    private static string? Text(SheetPreview preview, int row, int column) => preview.CellAt(row, column)?.Text;

    [Fact]
    public void TheTreeStartsAtLevel1ByDefault() {
        var model = new HierarchySheetOptionsViewModel(Harbour());

        Assert.Equal(1, model.FirstLevel.Level);
        Assert.Equal(new[] { "Level 1 (the whole tree)", "Level 2", "Level 3" }, model.FirstLevelChoices.Select(c => c.Label));
        Assert.Equal("Level 2", model.FirstLevelChoices[1].ToString());

        var options = model.ToOptions();
        Assert.Equal(1, options.FirstLevel);
        Assert.True(options.IncludeParentRows);
        Assert.True(options.IncludeQualifiedName && options.IncludeSharing && options.IncludeLevel && options.IncludeMemberCounts);
    }

    [Fact]
    public void ThePreviewIsTheSheetTheExportWillWrite() {
        var model = new HierarchySheetOptionsViewModel(Harbour());
        model.FirstLevel = model.FirstLevelChoices[1];

        Assert.Equal("Level 2", model.Preview.Columns[0]);
        Assert.Equal(3, model.Preview.RowCount);
        Assert.Equal("3 of 4 classes get a row. Counts still include inherited attributes.",
            model.PreviewNote);
    }

    [Fact]
    public void ThePreviewShowsTheSheetsMergedCells() {
        var model = new HierarchySheetOptionsViewModel(Harbour());
        model.FirstLevel = model.FirstLevelChoices[1];

        // Level 2: Vessel spans its own row and ContainerShip's; Crane stands alone.
        var vessel = model.Preview.CellAt(0, 0)!;
        Assert.Equal(("Vessel", 2), (vessel.Text, vessel.RowSpan));
        Assert.Null(model.Preview.CellAt(1, 0));
        Assert.Equal(1, model.Preview.CellAt(2, 0)!.RowSpan);

        // Level 1: the root spans every row, Vessel the two below it.
        model.FirstLevel = model.FirstLevelChoices[0];
        Assert.Equal(4, model.Preview.CellAt(0, 0)!.RowSpan);
        Assert.Equal(2, model.Preview.CellAt(1, 1)!.RowSpan);
        Assert.Null(model.Preview.CellAt(3, 0));
    }

    [Fact]
    public void APreviewCutsAMergeAtItsLastRow() {
        var sheet = new XlsxSheet("Sheet");
        sheet.Rows.Add(new List<XlsxCell> { XlsxCell.Head("Level 1"), XlsxCell.Head("Level 2") });
        for (var i = 0; i < 4; i++)
            sheet.Rows.Add(new List<XlsxCell> { XlsxCell.Str(i == 0 ? "Root" : null), XlsxCell.Str($"Child {i}") });
        sheet.Merges.Add(new XlsxMerge(2, 1, 5, 1));

        var preview = SheetPreview.From(sheet, rowLimit: 2);

        Assert.Equal(2, preview.RowCount);
        Assert.Equal(2, preview.CellAt(0, 0)!.RowSpan);
        Assert.Equal("Child 1", preview.CellAt(1, 1)!.Text);
    }

    [Fact]
    public void ChangingAChoiceUpdatesThePreview() {
        var model = new HierarchySheetOptionsViewModel(Harbour());
        model.FirstLevel = model.FirstLevelChoices[1];

        model.IncludeParentRows = false;
        model.IncludeSharing = false;

        Assert.Equal(2, model.Preview.RowCount);
        Assert.DoesNotContain("Sharing", model.Preview.Columns);
        Assert.Equal("Vessel", Text(model.Preview, 0, 0));
        Assert.Equal("ContainerShip", Text(model.Preview, 0, 1));
        Assert.Equal("2 of 4 classes get a row. Counts still include inherited attributes.",
            model.PreviewNote);

        model.FirstLevel = model.FirstLevelChoices[0];
        Assert.Equal("Level 1", model.Preview.Columns[0]);
        Assert.Equal("HLAobjectRoot", Text(model.Preview, 0, 0));
    }

    [Fact]
    public void ThePreviewCanShowTheInteractionSheet() {
        var model = new HierarchySheetOptionsViewModel(Harbour());

        model.FirstLevel = model.FirstLevelChoices[1];
        model.IsPreviewingInteractions = true;

        Assert.Equal("Parameter Counts", model.CountsLabel);
        Assert.Contains("Parameters Declared", model.Preview.Columns);
        Assert.Equal("BerthRequest", Text(model.Preview, 0, 0));
    }

    [Fact]
    public void TheNoteCountsTheRows() {
        var model = new HierarchySheetOptionsViewModel(Harbour());
        Assert.Equal("All 4 classes are included.", model.PreviewNote);

        model.FirstLevel = model.FirstLevelChoices[2];
        model.IncludeMemberCounts = false;
        Assert.Equal("1 of 4 classes gets a row.", model.PreviewNote);

        model.IsPreviewingInteractions = true;
        Assert.Equal("No interaction is this deep, so the sheet would be empty.", model.PreviewNote);
    }

    [Fact]
    public void TheExportDialogCarriesTheChoices() {
        var model = new ExportSelectionViewModel(Harbour(), "Harbour");

        model.Hierarchy.IncludeLevel = false;

        HierarchySheetOptions options = model.Hierarchy.ToOptions();
        Assert.False(options.IncludeLevel);
        Assert.Equal(1, options.FirstLevel);
    }
}
