using System;
using System.Collections.Generic;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Reporting;

/// <summary>
/// Where each class of a hierarchy sheet goes: which body row it gets, if any, and which cells are
/// merged into the block that reads as its family.
/// </summary>
/// <remarks>
/// <para>
/// The merges are what turn the staircase into the table people draw by hand. Without them a
/// parent's name sits on its own row with a column of blanks running underneath it, and which
/// children belong to which parent has to be worked out by eye from the indentation. Merged, the
/// name is written once against the whole run of its descendants: read down a level column and the
/// blocks are the families.
/// </para>
/// <para>
/// That a block is a rectangle at all is a property of the walk. Depth-first pre-order puts a class
/// immediately before its descendants and nothing else, so its subtree is exactly the classes that
/// follow until one appears at its own depth or shallower. Leaving out the levels above the first
/// one shown keeps that order.
/// </para>
/// <para>
/// A parent left without a row of its own still has a block: it starts at its first descendant's
/// row, where its name is written. Blocks never overlap: two classes at the same depth hold
/// disjoint runs, and a deeper class writes into a different column. A block of one row is not
/// merged, since a one-cell merge changes nothing and Excel still has to carry it.
/// </para>
/// </remarks>
internal sealed class HierarchyLayout {
    private readonly Dictionary<int, List<int>> _labelsByRow = new();

    private HierarchyLayout(int?[] rowOf) => RowOf = rowOf;

    /// <summary>The body row (from 0) of each class, or null for a parent given no row of its own.</summary>
    public int?[] RowOf { get; }

    /// <summary>The merged blocks, one per class whose descendants span more than one row.</summary>
    public List<MergeBlock> Blocks { get; } = new();

    /// <summary>Plans the rows and blocks for classes at <paramref name="levels"/>, in walk order.</summary>
    /// <param name="levels">The depth of each class, in depth-first pre-order.</param>
    /// <param name="includeParentRows">False to give a class with subclasses no row of its own.</param>
    public static HierarchyLayout Plan(IReadOnlyList<int> levels, bool includeParentRows) {
        var count = levels.Count;
        var rowOf = new int?[count];
        var next = 0;

        for (var i = 0; i < count; i++) {
            if (includeParentRows || !HasChildren(levels, i)) rowOf[i] = next++;
        }

        var layout = new HierarchyLayout(rowOf);

        for (var i = 0; i < count; i++) {
            if (!HasChildren(levels, i)) continue;

            var last = i;
            while (last + 1 < count && levels[last + 1] > levels[i]) last++;

            // The last descendant is a leaf, so it always has a row; so has the first descendant
            // with one, which is never past it.
            var firstRow = rowOf[i] ?? FirstRowAfter(rowOf, i);
            var lastRow = rowOf[last]!.Value;

            if (rowOf[i] is null) layout.AddLabel(firstRow, i);
            if (lastRow > firstRow) layout.Blocks.Add(new MergeBlock(i, firstRow, lastRow));
        }

        return layout;
    }

    /// <summary>
    /// The names of the parents without a row of their own that are written on body row
    /// <paramref name="row"/>, by level.
    /// </summary>
    public IReadOnlyDictionary<int, string> LabelsFor<T>(int row, IReadOnlyList<ClassPath<T>> classes)
        where T : FomNode {
        var labels = new Dictionary<int, string>();
        if (_labelsByRow.TryGetValue(row, out var parents)) {
            foreach (var parent in parents)
                labels[classes[parent].Level] = classes[parent].Class.Name;
        }

        return labels;
    }

    private void AddLabel(int row, int parent) {
        if (!_labelsByRow.TryGetValue(row, out var parents))
            _labelsByRow[row] = parents = new List<int>();

        parents.Add(parent);
    }

    private static bool HasChildren(IReadOnlyList<int> levels, int i) =>
        i + 1 < levels.Count && levels[i + 1] > levels[i];

    private static int FirstRowAfter(int?[] rowOf, int i) {
        for (var k = i + 1; k < rowOf.Length; k++) {
            if (rowOf[k] is { } row) return row;
        }

        // Unreachable: a class with children is followed by a leaf, and every leaf has a row.
        throw new InvalidOperationException("A parent class has no descendant with a row.");
    }
}

/// <summary>One merged block: the class it belongs to, and its first and last body rows.</summary>
internal readonly record struct MergeBlock(int Class, int FirstRow, int LastRow);
