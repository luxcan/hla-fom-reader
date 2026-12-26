using System;
using System.Collections.Generic;
using System.Linq;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Reporting;

/// <summary>
/// Renders one FOM's class trees as a two-sheet Excel workbook: object classes on the first tab,
/// interaction classes on the second.
/// </summary>
/// <remarks>
/// <para>
/// Each sheet lays the tree out as a staircase. A class's name is written in the column matching
/// its depth — <c>HLAobjectRoot</c> in <b>Level 1</b>, <c>Vessel</c> in <b>Level 2</b>,
/// <c>ContainerShip</c> in <b>Level 3</b> — and every cell to its left and right stays blank.
/// Read down a single column and you have every class at that depth; read across a row and you
/// have one class's ancestry. That is the layout people already draw by hand when planning a
/// remap, which is the point of exporting it.
/// </para>
/// <para>
/// A name is then merged down the block of rows its descendants occupy, so a parent is written
/// once against its whole family rather than once above a column of blanks. That is the other half
/// of the hand-drawn layout, and it is what makes the sheet readable at the depths real FOMs reach:
/// with <c>ObjectRoot</c> spanning every row beneath it and each branch spanning its own, the
/// blocks in a column *are* the families, instead of something the eye has to reconstruct from
/// indentation. A leaf spans one row and is left alone.
/// </para>
/// <para>
/// The trade is narrower than merging usually costs, because the merges are confined to the
/// staircase columns. Sorting a range that takes in those columns is refused — Excel will not sort
/// across merged cells of differing heights — but sorting the fact columns on their own still
/// works, and so does filtering, including on the numeric <b>Level</b> column. What is no longer
/// possible is a sort of the whole used range, and that one destroyed the sheet: depth-first order
/// is the only thing recording which class sits under which, so re-sorting scattered the names
/// across the level columns and left a hierarchy nothing could put back.
/// </para>
/// <para>
/// Rows come out in the same depth-first order the app's tree shows, so a printed sheet and the
/// screen can be read side by side.
/// </para>
/// <para>
/// The two hierarchy sheets are always written. A caller may also hand over a
/// <see cref="ClassExportSelection"/>, in which case <see cref="ClassMemberExporter"/> adds a tab
/// of attributes and a tab of parameters for the classes it names. Those are an addition, never a
/// filter: the hierarchy is the shape of the whole model, and a picture of part of a tree with the
/// rest cut away is not a smaller true picture, it is a false one.
/// </para>
/// <para>
/// What a caller can trim is the top of the tree and the furniture, through
/// <see cref="HierarchySheetOptions"/>: start at a deeper level (most FOMs have one root that every
/// reader already knows), give parents no row of their own, or drop columns. Every class at or
/// below the first level shown still appears, so the sheet stays the whole shape below that line.
/// </para>
/// </remarks>
public static class ClassHierarchyExporter {
    /// <summary>Caption of the first tab.</summary>
    public const string ObjectSheetName = "Object Class Hierarchy";

    /// <summary>Caption of the second tab.</summary>
    public const string InteractionSheetName = "Interaction Class Hierarchy";

    /// <summary>Shown in place of rows when a FOM declares no classes of that kind at all.</summary>
    private const string NothingDeclared = "This FOM declares no classes of this kind.";

    /// <summary>Writes the workbook for <paramref name="document"/> to <paramref name="path"/>.</summary>
    /// <param name="document">The FOM to render. Only a null value is an exception.</param>
    /// <param name="path">Destination <c>.xlsx</c> file, replaced if it exists.</param>
    /// <param name="palette">
    /// Colours for the header band and the grid, so the sheet can follow the theme the app is
    /// wearing. Null takes <see cref="XlsxPalette.Default"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> or <paramref name="path"/> is null.</exception>
    /// <exception cref="System.IO.IOException">The file could not be written.</exception>
    public static void Export(FomDocument document, string path, XlsxPalette? palette = null) =>
        Export(document, path, ClassExportSelection.None, HierarchySheetOptions.Default, palette);

    /// <summary>
    /// Writes the workbook, with a tab of members for each class <paramref name="selection"/> names.
    /// </summary>
    /// <param name="document">The FOM to render.</param>
    /// <param name="path">Destination <c>.xlsx</c> file, replaced if it exists.</param>
    /// <param name="selection">
    /// Classes whose members are wanted as well. <see cref="ClassExportSelection.None"/> — or an
    /// empty selection — gives exactly the two-sheet workbook this export has always produced.
    /// </param>
    /// <param name="palette">Colours for the header band and the grid. Null takes <see cref="XlsxPalette.Default"/>.</param>
    /// <exception cref="ArgumentNullException">Any of <paramref name="document"/>, <paramref name="path"/> or <paramref name="selection"/> is null.</exception>
    /// <exception cref="System.IO.IOException">The file could not be written.</exception>
    public static void Export(
        FomDocument document, string path, ClassExportSelection selection, XlsxPalette? palette = null) =>
        Export(document, path, selection, HierarchySheetOptions.Default, palette);

    /// <summary>
    /// Writes the workbook with the hierarchy sheets shaped by <paramref name="hierarchy"/>, and a
    /// tab of members for each class <paramref name="selection"/> names.
    /// </summary>
    /// <param name="document">The FOM to render.</param>
    /// <param name="path">Destination <c>.xlsx</c> file, replaced if it exists.</param>
    /// <param name="selection">Classes whose members are wanted as well.</param>
    /// <param name="hierarchy">Which levels, rows and columns the hierarchy sheets show.</param>
    /// <param name="palette">Colours for the header band and the grid. Null takes <see cref="XlsxPalette.Default"/>.</param>
    /// <exception cref="ArgumentNullException">Any argument but <paramref name="palette"/> is null.</exception>
    /// <exception cref="System.IO.IOException">The file could not be written.</exception>
    public static void Export(
        FomDocument document, string path, ClassExportSelection selection, HierarchySheetOptions hierarchy,
        XlsxPalette? palette = null) {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(hierarchy);

        XlsxWriter.Write(path, BuildSheets(document, selection, hierarchy), palette);
    }

    /// <summary>
    /// Builds the two hierarchy sheets without writing them, so the layout can be asserted directly.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public static IReadOnlyList<XlsxSheet> BuildSheets(FomDocument document) =>
        BuildSheets(document, HierarchySheetOptions.Default);

    /// <summary>
    /// Builds the two hierarchy sheets, shaped by <paramref name="hierarchy"/>, without writing them.
    /// </summary>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    public static IReadOnlyList<XlsxSheet> BuildSheets(FomDocument document, HierarchySheetOptions hierarchy) {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(hierarchy);

        return new[] {
            BuildObjectSheet(document, hierarchy),
            BuildInteractionSheet(document, hierarchy),
        };
    }

    /// <summary>
    /// Builds every sheet the workbook will hold: the two hierarchies, then whatever member sheets
    /// <paramref name="selection"/> earns.
    /// </summary>
    /// <returns>
    /// Two sheets for an empty selection, and up to four otherwise. Tab order is hierarchies first:
    /// the workbook opens on the shape of the model, and the detail sits behind it.
    /// </returns>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    public static IReadOnlyList<XlsxSheet> BuildSheets(FomDocument document, ClassExportSelection selection) =>
        BuildSheets(document, selection, HierarchySheetOptions.Default);

    /// <summary>
    /// Builds every sheet the workbook will hold, with the hierarchy sheets shaped by
    /// <paramref name="hierarchy"/>. The member sheets are not affected by it.
    /// </summary>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    public static IReadOnlyList<XlsxSheet> BuildSheets(
        FomDocument document, ClassExportSelection selection, HierarchySheetOptions hierarchy) {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(hierarchy);

        var sheets = new List<XlsxSheet>(BuildSheets(document, hierarchy));
        sheets.AddRange(ClassMemberExporter.BuildSheets(document, selection));

        return sheets;
    }

    // ------------------------------------------------------------------- the two trees

    private static XlsxSheet BuildObjectSheet(FomDocument document, HierarchySheetOptions options) =>
        BuildSheet(
            ObjectSheetName, "Attributes", ClassWalk.Objects(document), options,
            cls => cls.Sharing,
            cls => MemberCounts(cls.EffectiveAttributes(), member => member.DeclaredBy, cls));

    private static XlsxSheet BuildInteractionSheet(FomDocument document, HierarchySheetOptions options) =>
        BuildSheet(
            InteractionSheetName, "Parameters", ClassWalk.Interactions(document), options,
            cls => cls.Sharing,
            cls => MemberCounts(cls.EffectiveParameters(), member => member.DeclaredBy, cls));

    /// <summary>
    /// One hierarchy sheet: the classes at <see cref="HierarchySheetOptions.FirstLevel"/> and deeper,
    /// in the walk's depth-first order, with a parent's name merged down beside its descendants.
    /// </summary>
    /// <remarks>
    /// Dropping the levels above the first one keeps the walk's order, and with it the property the
    /// merges rest on: a class is followed by exactly its descendants. A parent left without a row
    /// of its own lends its name to the first row of its block instead, so the block still reads as
    /// a family.
    /// </remarks>
    private static XlsxSheet BuildSheet<T>(
        string sheetName,
        string memberKind,
        IReadOnlyList<ClassPath<T>> walk,
        HierarchySheetOptions options,
        Func<T, string?> sharingOf,
        Func<T, (int Own, int Inherited)> countsOf)
        where T : FomNode {
        var classes = walk.Where(path => path.Level >= options.FirstLevel).ToList();
        var deepest = classes.Count == 0 ? options.FirstLevel : classes.Max(path => path.Level);
        var sheet = NewSheet(sheetName, options.FirstLevel, deepest, memberKind, options);

        if (walk.Count == 0) {
            sheet.Rows.Add(new[] { XlsxCell.Str(NothingDeclared) });
            return sheet;
        }

        if (classes.Count == 0) {
            sheet.Rows.Add(new[] { XlsxCell.Str($"No class in this FOM is at Level {options.FirstLevel} or deeper.") });
            return sheet;
        }

        var levels = classes.Select(path => path.Level).ToList();
        var layout = HierarchyLayout.Plan(levels, options.IncludeParentRows);

        for (var i = 0; i < classes.Count; i++) {
            if (layout.RowOf[i] is null) continue;

            var cls = classes[i].Class;
            var (own, inherited) = countsOf(cls);
            sheet.Rows.Add(BodyRow(
                options, deepest, classes[i].Level, cls.Name, layout.LabelsFor(layout.RowOf[i]!.Value, classes),
                cls.QualifiedName, sharingOf(cls), own, inherited));
        }

        // Body rows start under the header, and Excel counts from one.
        const int FirstBodyRow = 2;
        foreach (var block in layout.Blocks) {
            var column = levels[block.Class] - options.FirstLevel + 1;
            sheet.Merges.Add(new XlsxMerge(FirstBodyRow + block.FirstRow, column, FirstBodyRow + block.LastRow, column));
        }

        return sheet;
    }

    // ------------------------------------------------------------------- shared shape

    /// <summary>A sheet with the staircase columns, then whichever fact and count columns are wanted.</summary>
    private static XlsxSheet NewSheet(
        string name, int firstLevel, int deepest, string memberKind, HierarchySheetOptions options) {
        var sheet = new XlsxSheet(name);
        var header = new List<XlsxCell>(deepest - firstLevel + 7);

        for (var level = firstLevel; level <= deepest; level++) {
            header.Add(XlsxCell.Head("Level " + level));

            // Deeper columns are narrower: names get longer with depth, but so does the run of
            // blank cells before them, and a wide sheet stops fitting on a page.
            sheet.ColumnWidths.Add(level == firstLevel ? 22 : 24);
        }

        if (options.IncludeQualifiedName) {
            header.Add(XlsxCell.Head("Full Name"));
            sheet.ColumnWidths.Add(46);
        }

        if (options.IncludeSharing) {
            header.Add(XlsxCell.Head("Sharing"));
            sheet.ColumnWidths.Add(17);
        }

        if (options.IncludeLevel) {
            header.Add(XlsxCell.Head("Level"));
            sheet.ColumnWidths.Add(7);
        }

        if (options.IncludeMemberCounts) {
            header.Add(XlsxCell.Head(memberKind + " Declared"));
            header.Add(XlsxCell.Head(memberKind + " Inherited"));
            header.Add(XlsxCell.Head(memberKind + " Total"));
            sheet.ColumnWidths.Add(18);
            sheet.ColumnWidths.Add(18);
            sheet.ColumnWidths.Add(14);
        }

        sheet.Rows.Add(header);
        return sheet;
    }

    private static IReadOnlyList<XlsxCell> BodyRow(
        HierarchySheetOptions options, int deepest, int level, string name,
        IReadOnlyDictionary<int, string> parentLabels,
        string qualifiedName, string? sharing, int own, int inherited) {
        var cells = new List<XlsxCell>(deepest - options.FirstLevel + 7);

        // Node rather than Str: this cell is the anchor of a merge whenever the class has children,
        // and Excel would otherwise drop the name to the bottom of the block. A parent left without
        // a row of its own is written the same way, at the top of its block.
        //
        // Both kinds of blank are painted white rather than left unfilled. An unfilled cell has no
        // colour of its own and takes whatever Excel puts behind it, so under Office's dark theme
        // the empty half of the staircase came out a dark field with the named cells punched out
        // of it.
        //
        // They part company over the border, and which side of the name a blank falls on decides
        // it. Everything to the left lies under an ancestor's merged block, and Excel builds a
        // merged range's outline out of the borders of the cells it covers, so those have to stay
        // ruled or the blocks open at the bottom. Everything to the right belongs to no block at
        // all: ruling it draws an empty box around nothing.
        for (var column = options.FirstLevel; column <= deepest; column++) {
            if (column == level) cells.Add(XlsxCell.Node(name));
            else if (column < level) cells.Add(parentLabels.TryGetValue(column, out var label) ? XlsxCell.Node(label) : XlsxCell.Paper);
            else cells.Add(XlsxCell.Open);
        }

        if (options.IncludeQualifiedName) cells.Add(XlsxCell.Str(qualifiedName));
        if (options.IncludeSharing) cells.Add(XlsxCell.Str(sharing));
        if (options.IncludeLevel) cells.Add(XlsxCell.Num(level));

        if (options.IncludeMemberCounts) {
            cells.Add(XlsxCell.Num(own));
            cells.Add(XlsxCell.Num(inherited));
            cells.Add(XlsxCell.Num(own + inherited));
        }

        return cells;
    }

    /// <summary>
    /// Tallies a class's effective members into the declared/inherited split the sheet reports.
    /// </summary>
    /// <remarks>
    /// Counted off the same list the member sheets write out rather than recomputed, so the totals
    /// beside a class cannot disagree with the rows exported for it — or with the FOM detail screen,
    /// which applies the same rule. A sheet that disagrees with the screen it came from is worse
    /// than no sheet, and one that disagrees with itself is worse again.
    /// </remarks>
    private static (int Own, int Inherited) MemberCounts<TMember, TOwner>(
        IReadOnlyList<TMember> effective, Func<TMember, TOwner> declaredBy, TOwner self) where TOwner : class {
        var own = effective.Count(member => ReferenceEquals(declaredBy(member), self));
        return (own, effective.Count - own);
    }
}
