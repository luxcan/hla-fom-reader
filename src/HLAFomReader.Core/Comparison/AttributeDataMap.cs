using System;
using System.Collections.Generic;
using System.Linq;

namespace HLAFomReader.Core.Comparison;

/// <summary>How one attribute lines up between two FOMs, from a data point of view.</summary>
public enum AttributeMapStatus {
    /// <summary>Present on both sides, same datatype. Nothing to remap.</summary>
    Same = 0,

    /// <summary>
    /// Present on both sides and the <b>encoding genuinely differs</b> — the two datatype names
    /// resolve, through each FOM's own datatype tables, to different structural forms, so values
    /// have to be converted. A mere change of datatype name is <see cref="Renamed"/>, not this.
    /// </summary>
    DataTypeChanged = 1,

    /// <summary>
    /// Present on both sides with different datatype <em>names</em> that resolve to the <b>same</b>
    /// encoding. Nothing to convert: the bytes on the wire are identical and the mapping is
    /// one-to-one, so this is informational rather than work.
    /// </summary>
    /// <remarks>
    /// This is the bulk of a real generational migration. A FOM moving from HLA 1.3 to IEEE 1516
    /// can rename <c>short</c> to <c>HLAinteger16BE</c>, <c>long</c> to <c>HLAinteger32BE</c>
    /// and <c>double</c> to <c>DraughtMetres</c> — a large share of the rows on a FOM pair, none
    /// of which move a single bit. Separating them out is what lets the handful that really re-encode be seen.
    /// </remarks>
    Renamed = 5,

    /// <summary>
    /// Present on both sides with the same datatype, but declared on a different class in the
    /// hierarchy. Nothing to convert: inheritance means the attribute is still available on this
    /// class, so this is informational rather than work.
    /// </summary>
    Moved = 2,

    /// <summary>In FOM A only. Data for it has nowhere to go.</summary>
    OnlyInLeft = 3,

    /// <summary>In FOM B only. Nothing in A feeds it.</summary>
    OnlyInRight = 4,

    /// <summary>
    /// No comparison has been made, because only one side has a class chosen. The attribute is
    /// reported as that side carries it, with the other side's columns blank.
    /// </summary>
    /// <remarks>
    /// This is the absence of a verdict rather than a verdict, and keeping it out of
    /// <see cref="OnlyInLeft"/> is what stops the screen lying to a user halfway through choosing.
    /// Picking ContainerShip on A alone would otherwise report its dozens of inherited attributes as things
    /// FOM B has lost, count them in <see cref="AttributeDataMap.ActionableCount"/>, and light up
    /// the "Only in A" chip — an assertion about FOM B that nothing has yet been compared against.
    /// So it draws no status pill, counts towards nothing, and is not work.
    /// </remarks>
    Unpaired = 6,

    /// <summary>
    /// Present on both sides, but a type, size or count is missing or unclear in one of the files, so
    /// neither <see cref="Same"/> nor <see cref="DataTypeChanged"/> can be claimed.
    /// </summary>
    Unconfirmed = 7,
}

/// <summary>One attribute of one object class, or one parameter of one interaction, as it exists on each side.</summary>
public sealed class AttributeMapRow {
    /// <summary>
    /// The class the row belongs to: FOM A's, or FOM B's on a row only the B side has.
    /// </summary>
    /// <remarks>
    /// On a whole-FOM map this is the one class both sides matched on. On a class-pair map the two
    /// classes may be named differently, and the pair is then a property of
    /// <see cref="AttributeDataMap.LeftClassName"/> and <see cref="AttributeDataMap.RightClassName"/>
    /// rather than of the row — repeating a single name here would say the two sides agreed on it.
    /// </remarks>
    public required string ClassName { get; init; }

    /// <summary>The attribute name as FOM A spells it, or FOM B's when only B carries it.</summary>
    public required string AttributeName { get; init; }

    /// <summary>
    /// FOM B's own spelling, when the two sides matched on a normalised name they spell differently
    /// — <c>privilegeToDelete</c> against <c>HLAprivilegeToDeleteObject</c>. Null when they agree.
    /// </summary>
    public string? RightAttributeName { get; init; }

    /// <summary>The class that declares it in FOM A — may be an ancestor, since attributes are inherited.</summary>
    public string? LeftDeclaredIn { get; init; }

    /// <summary>
    /// The dotted name of the declaring class in FOM A.
    /// </summary>
    /// <remarks>
    /// The local name alone is enough on a whole-FOM map, where both sides walk one matched tree.
    /// Once the two classes are chosen independently they may sit in unrelated hierarchies that both
    /// carry a <c>Crane</c>, and only the qualified name says which one declared the attribute.
    /// </remarks>
    public string? LeftDeclaredInQualified { get; init; }

    public string? LeftDataType { get; init; }

    public string? RightDeclaredIn { get; init; }

    /// <summary>The dotted name of the declaring class in FOM B; see <see cref="LeftDeclaredInQualified"/>.</summary>
    public string? RightDeclaredInQualified { get; init; }

    public string? RightDataType { get; init; }

    /// <summary>
    /// What <see cref="LeftDataType"/> actually encodes as, in canonical form — <c>uint:32</c>,
    /// <c>record(float:64,float:64,float:64)</c>, and so on. An unresolvable name is written
    /// <c>?(Name)</c>, so the column always says something rather than going blank on the reader.
    /// Null only when the A side carries no datatype for this attribute at all.
    /// </summary>
    public string? LeftEncoding { get; init; }

    /// <summary>What <see cref="RightDataType"/> encodes as; see <see cref="LeftEncoding"/>.</summary>
    public string? RightEncoding { get; init; }

    public AttributeMapStatus Status { get; init; }

    /// <summary>Why, when the reason is structural — e.g. a FED carrying no datatypes at all.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// True when the two sides were compared and did not agree. An
    /// <see cref="AttributeMapStatus.Unpaired"/> row answers false: nothing was compared, so nothing
    /// can be said to differ.
    /// </summary>
    public bool IsDifferent =>
        Status != AttributeMapStatus.Same && Status != AttributeMapStatus.Unpaired;

    /// <summary>
    /// True when this row is real remapping work: the value survives but its encoding changed, so
    /// somebody has to write a conversion. A rename is deliberately excluded — it costs nothing.
    /// </summary>
    public bool NeedsConversion => Status == AttributeMapStatus.DataTypeChanged;

    /// <summary>The datatype of FOM A's member with the count stated beside it, or null without one.</summary>
    public DataTypeSignature? LeftLayout { get; init; }

    /// <summary>The datatype of FOM B's member with the count stated beside it, or null without one.</summary>
    public DataTypeSignature? RightLayout { get; init; }

    /// <summary>
    /// The two layouts, when the files do not say enough to compare them, whether or not the user has
    /// since said what the answer is. Null for every other row.
    /// </summary>
    public LayoutPairKey? OpenPair { get; init; }

    /// <summary>The user's answer, which <see cref="Status"/> then follows; null when it comes from the files.</summary>
    public LayoutConfirmation? Confirmation { get; init; }

    /// <summary>What else the two FOMs state differently about this member, such as its delivery.</summary>
    public IReadOnlyList<DetailDifference> OtherDifferences { get; init; } = Array.Empty<DetailDifference>();

    /// <summary>
    /// True unless the layout is known to be the same. False for a row that was compared with nothing.
    /// </summary>
    public bool IsToCheck => Status is AttributeMapStatus.DataTypeChanged or AttributeMapStatus.Unconfirmed
        or AttributeMapStatus.OnlyInLeft or AttributeMapStatus.OnlyInRight;

    /// <summary>Fully qualified name of the attribute on the class, for reading and for export.</summary>
    public string QualifiedName => $"{ClassName}.{AttributeName}";
}

/// <summary>
/// A flat, class-by-attribute view of what the two FOMs carry on the wire.
/// </summary>
/// <remarks>
/// Deliberately not a tree. When the question is "what data moves, and how do I remap it?", the useful
/// shape is one row per attribute a federate could publish or reflect, with the datatype on each side
/// beside it. Attributes are resolved to their <b>effective</b> set — everything inherited from
/// ancestors included — because that is what a federate publishing the class actually deals with,
/// regardless of which ancestor happens to declare it.
/// </remarks>
public sealed class AttributeDataMap {
    public required IReadOnlyList<AttributeMapRow> Rows { get; init; }

    /// <summary>Whether the rows are attributes of an object class or parameters of an interaction.</summary>
    public ClassKind Kind { get; init; }

    /// <summary>What the two classes themselves state differently, such as sharing.</summary>
    public IReadOnlyList<DetailDifference> ClassDifferences { get; init; } = Array.Empty<DetailDifference>();

    public string LeftLabel { get; set; } = "FOM A";
    public string RightLabel { get; set; } = "FOM B";

    /// <summary>
    /// The qualified name of the class chosen on the A side, or null — for a whole-FOM
    /// <see cref="AttributeMapper.Build"/>, or for a class-pair map with nothing chosen on A.
    /// </summary>
    /// <remarks>
    /// Held on the map rather than on every row because with two independently chosen classes this
    /// is one fact per side, not one repeated against each of dozens of attributes where it could
    /// no longer say which side it belonged to.
    /// </remarks>
    public string? LeftClassName { get; init; }

    /// <summary>The qualified name of the class chosen on the B side; see <see cref="LeftClassName"/>.</summary>
    public string? RightClassName { get; init; }

    /// <summary>True when a class was chosen on both sides, so the rows are a real comparison.</summary>
    public bool ComparesBothSides => LeftClassName is not null && RightClassName is not null;

    /// <summary>Notes about fidelity, e.g. one side being a FED with no datatype table.</summary>
    public List<string> Advisories { get; } = new();

    public int SameCount => Rows.Count(r => r.Status == AttributeMapStatus.Same);

    /// <summary>Rows whose encoding genuinely differs. Renames are counted separately.</summary>
    public int DataTypeChangedCount => Rows.Count(r => r.Status == AttributeMapStatus.DataTypeChanged);

    /// <summary>Rows whose datatype name changed while the encoding stayed identical.</summary>
    public int RenamedCount => Rows.Count(r => r.Status == AttributeMapStatus.Renamed);

    /// <summary>Rows where the files do not say enough to decide.</summary>
    public int UnconfirmedCount => Rows.Count(r => r.Status == AttributeMapStatus.Unconfirmed);

    public int MovedCount => Rows.Count(r => r.Status == AttributeMapStatus.Moved);
    public int OnlyInLeftCount => Rows.Count(r => r.Status == AttributeMapStatus.OnlyInLeft);
    public int OnlyInRightCount => Rows.Count(r => r.Status == AttributeMapStatus.OnlyInRight);

    /// <summary>Rows listed from one side because the other has no class chosen yet.</summary>
    public int UnpairedCount => Rows.Count(r => r.Status == AttributeMapStatus.Unpaired);

    /// <summary>
    /// Rows that need a decision when remapping: a real re-encoding, an attribute one side has and
    /// the other does not, or one the files leave open.
    /// </summary>
    /// <remarks>
    /// Renames are excluded on purpose, as are moves. Neither costs the reader anything, and
    /// counting them here would restore exactly the noise the encoding resolution exists to remove.
    /// Unpaired rows are excluded because they are not a finding at all: a class chosen on one side
    /// only has been compared against nothing.
    /// </remarks>
    public int ActionableCount => Rows.Count(r => r.IsToCheck);

    public static AttributeDataMap Empty() => new() { Rows = new List<AttributeMapRow>() };
}
