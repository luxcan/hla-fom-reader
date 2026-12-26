using System;

namespace HLAFomReader.Core.Reporting;

/// <summary>
/// How much of each class tree a hierarchy sheet shows, and which columns it carries.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Default"/> is the whole tree with every column: the sheet this export produced before
/// there were options. The export window chooses its own starting point.
/// </para>
/// <para>
/// Leaving levels or parent rows out never changes a number on the sheet. The <c>Level</c> column
/// keeps each class's depth in the FOM, and the inherited counts still count what an omitted
/// ancestor contributes, because that is what a federate subscribing to the class sees.
/// </para>
/// </remarks>
public sealed class HierarchySheetOptions {
    private readonly int _firstLevel = 1;

    /// <summary>The whole tree, with every column.</summary>
    public static HierarchySheetOptions Default { get; } = new();

    /// <summary>
    /// The shallowest level shown. Classes above it get no row, and their <c>Level</c> columns are
    /// left out; 1 shows the roots (<c>HLAobjectRoot</c>, <c>HLAinteractionRoot</c>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int FirstLevel {
        get => _firstLevel;
        init {
            if (value < 1)
                throw new ArgumentOutOfRangeException(nameof(FirstLevel), value, "Levels start at 1.");

            _firstLevel = value;
        }
    }

    /// <summary>
    /// False to give a class that has subclasses no row of its own. Its name stays in its level
    /// column, merged down beside its subclasses, so the grouping is still read off the sheet.
    /// </summary>
    public bool IncludeParentRows { get; init; } = true;

    /// <summary>Whether the sheet has a <c>Qualified Name</c> column.</summary>
    public bool IncludeQualifiedName { get; init; } = true;

    /// <summary>Whether the sheet has a <c>Sharing</c> column.</summary>
    public bool IncludeSharing { get; init; } = true;

    /// <summary>Whether the sheet has the numeric <c>Level</c> column.</summary>
    public bool IncludeLevel { get; init; } = true;

    /// <summary>Whether the sheet has the declared, inherited and total member counts.</summary>
    public bool IncludeMemberCounts { get; init; } = true;
}
