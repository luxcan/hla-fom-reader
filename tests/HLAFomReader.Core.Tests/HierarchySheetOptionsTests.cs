using System;
using System.Collections.Generic;
using System.Linq;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The hierarchy sheet options: where the tree starts, whether parents get a row of their own,
/// and which columns the sheet has.
/// </summary>
public sealed class HierarchySheetOptionsTests {
    // ObjectRoot (1) > Vessel (2) > ContainerShip (3), Tug (3); ObjectRoot > Other (2).
    private static FomDocument Tree() {
        var root = new FomObjectClass("ObjectRoot");
        var middle = new FomObjectClass("Vessel", attributes: new[] { new FomAttribute("CallSign") });

        return TestFoms.ObjectTree(
            (root, null),
            (middle, root),
            (new FomObjectClass("ContainerShip", attributes: new[] { new FomAttribute("Speed") }), middle),
            (new FomObjectClass("Tug"), middle),
            (new FomObjectClass("Other"), root));
    }

    private static XlsxSheet ObjectSheet(HierarchySheetOptions options) =>
        ClassHierarchyExporter.BuildSheets(Tree(), options)[0];

    private static List<string> Header(XlsxSheet sheet) => sheet.Rows[0].Select(Text).ToList();

    private static List<List<string>> Body(XlsxSheet sheet) =>
        sheet.Rows.Skip(1).Select(row => row.Select(Text).ToList()).ToList();

    private static string Text(XlsxCell cell) =>
        cell.Text ?? (cell.Number is { } number ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");

    [Fact]
    public void TheDefaultIsTheWholeTreeWithEveryColumn() {
        var before = ClassHierarchyExporter.BuildSheets(Tree())[0];
        var after = ObjectSheet(new HierarchySheetOptions());

        Assert.Equal(Header(before), Header(after));
        Assert.Equal(Body(before), Body(after));
        Assert.Equal(before.Merges, after.Merges);
        Assert.Equal(before.ColumnWidths, after.ColumnWidths);
    }

    [Fact]
    public void StartingAtLevel2LeavesOutTheRootRowAndItsColumn() {
        var sheet = ObjectSheet(new HierarchySheetOptions { FirstLevel = 2 });

        Assert.Equal(new[] { "Level 2", "Level 3", "Full Name", "Sharing", "Level",
            "Attributes Declared", "Attributes Inherited", "Attributes Total" }, Header(sheet));

        var body = Body(sheet);
        Assert.Equal(new[] { "Vessel", "ContainerShip", "Tug", "Other" },
            body.Select(row => row[0].Length > 0 ? row[0] : row[1]));

        // The Level column keeps the depth in the FOM, not the position on the sheet.
        Assert.Equal(new[] { "2", "3", "3", "2" }, body.Select(row => row[4]));

        // Vessel's block now sits in the first column, over its own row and its two subclasses.
        Assert.Equal(new XlsxMerge(2, 1, 4, 1), Assert.Single(sheet.Merges));
    }

    [Fact]
    public void StartingBelowAClassKeepsWhatItsAncestorsContribute() {
        var whole = Body(ObjectSheet(HierarchySheetOptions.Default));
        var trimmed = Body(ObjectSheet(new HierarchySheetOptions { FirstLevel = 3 }));

        // ContainerShip inherits CallSign from Vessel, which is no longer on the sheet.
        var containerShipWhole = whole.Single(row => row.Contains("ContainerShip"));
        var containerShipTrimmed = trimmed.Single(row => row.Contains("ContainerShip"));
        Assert.Equal(containerShipWhole.TakeLast(3), containerShipTrimmed.TakeLast(3));
        Assert.Equal(new[] { "1", "1", "2" }, containerShipTrimmed.TakeLast(3));
    }

    [Fact]
    public void LeavingOutParentRowsWritesEachParentBesideItsFirstSubclass() {
        var sheet = ObjectSheet(new HierarchySheetOptions { IncludeParentRows = false });
        var body = Body(sheet);

        // Only the leaves get rows.
        Assert.Equal(3, body.Count);
        Assert.Equal(new[] { "ObjectRoot", "Vessel", "ContainerShip" }, body[0].Take(3));
        Assert.Equal(new[] { "", "", "Tug" }, body[1].Take(3));
        Assert.Equal(new[] { "", "Other", "" }, body[2].Take(3));

        // ObjectRoot spans all three rows; Vessel spans its two subclasses.
        Assert.Equal(
            new[] { new XlsxMerge(2, 1, 4, 1), new XlsxMerge(2, 2, 3, 2) },
            sheet.Merges.OrderBy(m => m.FirstColumn));
    }

    [Fact]
    public void LevelAndParentOptionsCombine() {
        var sheet = ObjectSheet(new HierarchySheetOptions { FirstLevel = 2, IncludeParentRows = false });
        var body = Body(sheet);

        Assert.Equal(new[] { "Vessel", "ContainerShip" }, body[0].Take(2));
        Assert.Equal(new[] { "", "Tug" }, body[1].Take(2));
        Assert.Equal(new[] { "Other", "" }, body[2].Take(2));
        Assert.Equal(new XlsxMerge(2, 1, 3, 1), Assert.Single(sheet.Merges));
    }

    [Fact]
    public void ColumnsCanBeLeftOut() {
        var sheet = ObjectSheet(new HierarchySheetOptions {
            FirstLevel = 2,
            IncludeQualifiedName = false,
            IncludeSharing = false,
            IncludeLevel = false,
            IncludeMemberCounts = false,
        });

        Assert.Equal(new[] { "Level 2", "Level 3" }, Header(sheet));
        Assert.All(sheet.Rows, row => Assert.Equal(2, row.Count));
        Assert.Equal(2, sheet.ColumnWidths.Count);
    }

    [Fact]
    public void StartingBelowTheDeepestClassSaysTheSheetIsEmpty() {
        var sheet = ObjectSheet(new HierarchySheetOptions { FirstLevel = 5 });

        var only = Assert.Single(Body(sheet));
        Assert.Equal("No class in this FOM is at Level 5 or deeper.", only[0]);
        Assert.Empty(sheet.Merges);
    }

    [Theory]
    [InlineData(1, true, 5)]
    [InlineData(2, true, 4)]
    [InlineData(3, true, 2)]
    [InlineData(2, false, 4)]
    [InlineData(4, true, 0)]
    public void TheSheetNamesEveryClassFromItsFirstLevelDown(int firstLevel, bool parentRows, int expected) {
        var options = new HierarchySheetOptions { FirstLevel = firstLevel, IncludeParentRows = parentRows };

        // Every class on the sheet is named in a level column, whether or not it has a row of its own.
        var named = Body(ObjectSheet(options))
            .SelectMany(row => row.Take(LevelColumns(options)))
            .Count(cell => cell.Length > 0 && !cell.StartsWith("No class", StringComparison.Ordinal));

        Assert.Equal(expected, named);
    }

    /// <summary>How many level columns the sheet has: one per level from the first to the deepest (3).</summary>
    private static int LevelColumns(HierarchySheetOptions options) => Math.Max(0, 3 - options.FirstLevel + 1);

    [Fact]
    public void ALevelBelowOneIsRefused() {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HierarchySheetOptions { FirstLevel = 0 });
    }

    [Fact]
    public void MemberSheetsAreNotAffected() {
        var selection = new ClassExportSelection(new[] { "ContainerShip" }, null);

        var whole = ClassHierarchyExporter.BuildSheets(Tree(), selection, HierarchySheetOptions.Default);
        var trimmed = ClassHierarchyExporter.BuildSheets(Tree(), selection,
            new HierarchySheetOptions { FirstLevel = 3, IncludeParentRows = false, IncludeSharing = false });

        Assert.Equal(whole.Count, trimmed.Count);
        Assert.Equal(Body(whole[2]), Body(trimmed[2]));
    }
}
