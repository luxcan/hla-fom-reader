using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HLAFomReader.Core;
using HLAFomReader.Core.Comparison;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// Explains one row of a comparison in plain words: what differs, and what each FOM sends.
/// </summary>
public sealed class CompareDetailBuilder {
    private const int FieldsShown = 12;
    private const int ValuesShown = 6;
    private const int NamesShown = 3;

    /// <summary>How deep a type is searched for a field that the other FOM sends on its own.</summary>
    private const int SearchDepth = 4;

    private readonly CompareSide _left;
    private readonly CompareSide _right;
    private readonly AttributeDataMap _map;

    public CompareDetailBuilder(CompareSide left, CompareSide right, AttributeDataMap map) {
        _left = left;
        _right = right;
        _map = map;
    }

    private string Member => _map.Kind == ClassKind.Object ? "attribute" : "parameter";
    private string Class => _map.Kind == ClassKind.Object ? "class" : "interaction";

    /// <summary>Explains one attribute or parameter.</summary>
    public CompareDetail Describe(AttributeMapRow row) {
        var left = ReadSide(_left, row.LeftDataType, row.LeftLayout, row.LeftDeclaredIn);
        var right = ReadSide(_right, row.RightDataType, row.RightLayout, row.RightDeclaredIn);

        var sides = new List<CompareDetailSide>(2);
        if (left is not null) sides.Add(ShowSide(left, right, row.Status));
        if (right is not null) sides.Add(ShowSide(right, left, row.Status));

        return new CompareDetail {
            Status = CompareWording.Result(row),
            Tone = CompareWording.Tone(row),
            Name = row.AttributeName,
            Explanation = Explain(row, left, right),
            Sides = sides,
            LeadsWithOtherDetails = CompareWording.HasSameLayout(row),
            OtherDetails = row.OtherDifferences.Select(CompareWording.Line).ToList(),
            Confirmation = row.OpenPair is { } pair ? AskAbout(pair, row.Confirmation) : null,
        };
    }

    private ConfirmationPrompt AskAbout(LayoutPairKey pair, LayoutConfirmation? answer) {
        var title = answer is null
            ? "Checked It Yourself?"
            : $"You marked this as {(answer.IsSame ? "the same" : "different")} on "
              + $"{answer.ConfirmedUtc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture)}.";

        var covers = pair switch {
            { Member.Length: > 0 } => $"The files give no type, so your answer covers only this {Member}, in every {Class} that has it.",
            _ when pair.LeftType == pair.RightType => $"Your answer covers every attribute and parameter that uses {pair.LeftType} in both FOMs.",
            _ => $"Your answer covers every attribute and parameter that uses {pair.LeftType} in {_left.Name} and {pair.RightType} in {_right.Name}.",
        };

        return new ConfirmationPrompt(pair, title, covers, answer is not null);
    }

    /// <summary>Shows a type opened from the panel.</summary>
    public static CompareDetail DescribeType(TypeLink link, string backTo) {
        var type = link.Side.Types.Explain(link.TypeName);
        var layout = link.Side.Types.Resolve(link.TypeName);
        var isEnumeration = type.Table == DataTypeTable.Enumerated;

        var facts = new[] {
            LayoutText.Kind(type),
            type.Table is DataTypeTable.FixedRecord or DataTypeTable.VariantRecord or DataTypeTable.Array ? "" : LayoutText.Size(layout),
            isEnumeration ? "" : LayoutText.Range(layout),
        };

        return new CompareDetail {
            Status = $"Type in {link.Side.FullName}",
            Tone = CompareTone.Muted,
            Name = link.TypeName,
            Explanation = LayoutText.Capitalise(string.Join(", ", facts.Where(f => f.Length > 0))) + ".",
            BackTo = backTo,
            Sides = new[] {
                new CompareDetailSide {
                    Heading = isEnumeration ? "Values" : "What It Holds",
                    About = type.HasMembers ? "" : "A single value.",
                    Fields = type.Members.Select(member => ShowMember(link.Side, member, isHighlighted: false)).ToList(),
                },
            },
        };
    }

    // ---- reading one side ----------------------------------------------------------------------

    /// <summary>One FOM's version of the member, with the fields worth listing.</summary>
    private sealed record Half(
        CompareSide Side, string? DataType, DataTypeSignature? Layout, string DeclaredIn, DataTypeDetail Type,
        IReadOnlyList<DataTypeDetailMember> Fields) {
        public bool HasType => DataType is not null && !OmtNormalizer.IsNotApplicable(DataType);
    }

    private static Half? ReadSide(CompareSide side, string? dataType, DataTypeSignature? layout, string? declaredIn) {
        if (declaredIn is null) return null;

        var type = side.Types.Explain(dataType);
        return new Half(side, dataType, layout, declaredIn, type, FieldsOf(type));
    }

    /// <summary>The fields of a record, or of the record an array repeats.</summary>
    private static IReadOnlyList<DataTypeDetailMember> FieldsOf(DataTypeDetail type) {
        if (type.Table == DataTypeTable.Array && type.Members.Count == 1 && type.Members[0].Type is { } element)
            type = element;

        return type.Members
            .Where(m => m.Role is DataTypeMemberRole.Field or DataTypeMemberRole.Alternative)
            .ToList();
    }

    private static CompareDetailSide ShowSide(Half half, Half? other, AttributeMapStatus status) {
        var compares = other is { Fields.Count: > 0 }
                       && status is AttributeMapStatus.DataTypeChanged or AttributeMapStatus.Unconfirmed;

        IReadOnlyList<DataTypeDetailMember> listed = half.Fields;
        var limit = FieldsShown;
        var noun = ("field", "fields");

        if (half.Type.Table == DataTypeTable.Enumerated) {
            listed = half.Type.Members.Where(m => m.Role == DataTypeMemberRole.Enumerator).ToList();
            limit = ValuesShown;
            noun = ("value", "values");
        }

        var hidden = listed.Count - limit;
        var about = new[] {
            half.HasType ? LayoutText.Kind(half.Type) : "",
            half.HasType && half.Fields.Count == 0 ? LayoutText.Size(half.Layout) : LayoutText.Repeats(half.Layout, half.Type),
            $"declared in {half.DeclaredIn}",
        };

        return new CompareDetailSide {
            Heading = half.Side.FullName,
            TypeName = half.HasType ? half.DataType : "No type given",
            TypeLink = half.HasType ? LinkTo(half.Side, half.Type) : null,

            // An array says so twice otherwise: once as its kind and once as its size.
            About = LayoutText.Capitalise(string.Join(", ", about.Where(a => a.Length > 0).Distinct())),
            Fields = listed.Take(limit)
                .Select(m => ShowMember(half.Side, m,
                    compares && m.Role != DataTypeMemberRole.Enumerator
                             && LayoutComparer.Compare(m.Layout, Find(other!.Fields, m.Name)?.Layout) != LayoutMatch.Same))
                .ToList(),
            More = hidden > 0 ? $"and {hidden} more {CountText.Noun(hidden, noun.Item1, noun.Item2)}" : "",
        };
    }

    private static CompareField ShowMember(CompareSide side, DataTypeDetailMember member, bool isHighlighted) {
        if (member.Role == DataTypeMemberRole.Enumerator)
            return new CompareField(member.Name, LayoutText.Value(member), isHighlighted, null);

        // A representation or an element is named after its own type, so its role is the better label.
        var name = member.Role switch {
            DataTypeMemberRole.Representation => "Stored As",
            DataTypeMemberRole.Element => "Each Item",
            DataTypeMemberRole.Discriminant => "Chosen By",
            _ => member.Name,
        };

        var value = member.Role is DataTypeMemberRole.Field or DataTypeMemberRole.Alternative
            ? LayoutText.Capitalise(LayoutText.Size(member.Layout))
            : member.Type?.Name ?? "";

        return new CompareField(name, value, isHighlighted, member.Type is null ? null : LinkTo(side, member.Type));
    }

    private static TypeLink? LinkTo(CompareSide side, DataTypeDetail type) =>
        type.Table is DataTypeTable.None or DataTypeTable.Primitive ? null : new TypeLink(side, type.Name);

    private static DataTypeDetailMember? Find(IEnumerable<DataTypeDetailMember> members, string name) =>
        members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal));

    // ---- the explanation -----------------------------------------------------------------------

    private string Explain(AttributeMapRow row, Half? left, Half? right) => row.Status switch {
        _ when row.Confirmation is not null =>
            "The FOM files do not say enough to compare this, so the result is the one you gave.",
        AttributeMapStatus.Unpaired =>
            $"Choose {(_map.Kind == ClassKind.Object ? "a class" : "an interaction")} in the other FOM to compare this {Member}.",
        AttributeMapStatus.OnlyInLeft => ExplainOneSided(row, left!, _right),
        AttributeMapStatus.OnlyInRight => ExplainOneSided(row, right!, _left),
        AttributeMapStatus.DataTypeChanged => ExplainDifferent(left!, right!),
        AttributeMapStatus.Unconfirmed => ExplainUnconfirmed(left!, right!),
        _ => ExplainSame(row, left!, right!),
    };

    private string ExplainSame(AttributeMapRow row, Half left, Half right) {
        if (left.DataType is not null && right.DataType is not null && !left.HasType && !right.HasType)
            return "Both FOMs say that no type applies.";

        if (LayoutComparer.Compare(left.Layout, right.Layout) != LayoutMatch.Same)
            return "The HLA standard defines this attribute, so there is nothing to check.";

        return row.Status switch {
            AttributeMapStatus.Moved => $"The layout is the same, but it is declared in a different {Class}.",
            AttributeMapStatus.Renamed => "The type name is different, but the data is laid out the same way.",
            _ => "Both FOMs use the same type with the same layout.",
        };
    }

    private static string ExplainUnconfirmed(Half left, Half right) {
        if (!left.HasType && !right.HasType) return "Neither FOM gives this a usable type.";
        if (!left.HasType) return $"{left.Side.Name} gives no type.";
        if (!right.HasType) return $"{right.Side.Name} gives no type.";

        if ((MissingPiece(left) ?? MissingPiece(right)) is { } missing) return missing;

        if (DifferentEncodings(left, right) is { } encodings) return $"{encodings} Check what each one means.";

        return IsArray(left) != IsArray(right)
            ? "One FOM gives a single value and the other several. Check how many values each one sends."
            : "The layout of one of these types is not clear in the FOM file. Check both types yourself.";
    }

    /// <summary>Names the first type in <paramref name="half"/> whose size or definition is missing.</summary>
    private static string? MissingPiece(Half half) {
        return half.Layout is null ? null : Search(half.Layout);

        string? Search(DataTypeSignature layout) {
            if (!layout.IsResolved && (layout.SourceName.Length == 0 || OmtNormalizer.IsNotApplicable(layout.SourceName))) return null;
            if (!layout.IsResolved) return $"{half.Side.Name} does not define {layout.SourceName}.";

            if (layout.Shape is DataTypeShape.Scalar or DataTypeShape.Enumerated && layout.Bits is null)
                return $"{half.Side.Name} does not state the size of {layout.SourceName}.";

            return layout.Parts.Select(Search).FirstOrDefault(found => found is not null);
        }
    }

    /// <summary>Names the two encoding rules when both FOMs state one and they are not the same.</summary>
    private static string? DifferentEncodings(Half left, Half right) =>
        left.Layout?.Encoding is { } a && right.Layout?.Encoding is { } b && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
            ? $"{left.Side.Name} uses the encoding {a} and {right.Side.Name} uses {b}."
            : null;

    private static bool IsArray(Half half) => half.Layout?.Shape == DataTypeShape.Array;

    private static string ExplainDifferent(Half left, Half right) {
        if (left.Fields.Count == 0 || right.Fields.Count == 0) {
            var (a, b) = (LayoutText.Phrase(left.Layout), LayoutText.Phrase(right.Layout));

            if (a == b && DifferentEncodings(left, right) is { } encoding) return encoding;

            return a != b
                ? $"{left.Side.Name} sends {a}. {right.Side.Name} sends {b}."
                : ByteOrder(left.Layout) != ByteOrder(right.Layout)
                    ? "The size is the same, but the bytes are sent in the opposite order."
                    : "Both look alike from the outside, but what they hold differs. Open both types to see how.";
        }

        var onlyLeft = left.Fields.Where(f => Find(right.Fields, f.Name) is null).Select(f => f.Name).ToList();
        var onlyRight = right.Fields.Where(f => Find(left.Fields, f.Name) is null).Select(f => f.Name).ToList();

        if (onlyLeft.Count > 0 || onlyRight.Count > 0) {
            return string.Join(" ", new[] {
                HasExtra(left, onlyLeft, right),
                HasExtra(right, onlyRight, left),
            }.Where(s => s.Length > 0));
        }

        // Named, not only highlighted: the list of fields may stop before the one that differs.
        var different = left.Fields
            .Where(f => LayoutComparer.Compare(f.Layout, Find(right.Fields, f.Name)!.Layout) == LayoutMatch.Different)
            .Select(f => f.Name)
            .ToList();
        if (different.Count > 0) return $"The fields have the same names, but the layout of {List(different)} is different.";

        if (!left.Fields.Select(f => f.Name).SequenceEqual(right.Fields.Select(f => f.Name)))
            return "The fields have the same names, but they are in a different order.";

        if (DifferentEncodings(left, right) is { } encodings) return encodings;

        return IsArray(left) || IsArray(right)
            ? "The fields are the same, but the two FOMs send a different number of items."
            : "The fields shown are the same, but another part of the layout differs. Check both types yourself.";
    }

    private static string HasExtra(Half owner, IReadOnlyList<string> names, Half other) =>
        names.Count == 0
            ? ""
            : $"{owner.Side.Name} has {List(names)}, which {other.Side.Name} does not.";

    private static string List(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(NamesShown)) + (names.Count > NamesShown ? " and more" : "");

    /// <summary>The byte order of a value, or of each item of an array.</summary>
    private static string? ByteOrder(DataTypeSignature? layout) =>
        layout is { Shape: DataTypeShape.Array, Parts.Count: > 0 } ? ByteOrder(layout.Parts[0]) : layout?.Endian;

    /// <summary>
    /// A member only one FOM has is often still in the other, inside a record or as separate members.
    /// </summary>
    private string ExplainOneSided(AttributeMapRow row, Half owner, CompareSide other) {
        var fromLeft = ReferenceEquals(owner.Side, _left);
        var unmatchedThere = _map.Rows
            .Where(r => r.Status == (fromLeft ? AttributeMapStatus.OnlyInRight : AttributeMapStatus.OnlyInLeft))
            .ToList();

        // Those it could have moved into come first, but one both FOMs have can hold it as well.
        var holder = unmatchedThere.Concat(_map.Rows.Except(unmatchedThere)).FirstOrDefault(r =>
            (fromLeft ? r.RightDataType : r.LeftDataType) is { } type
            && Holds(other.Types.Explain(type), row.AttributeName, 0));
        if (holder is not null) return $"{other.Name} has a field with this name inside {holder.AttributeName}.";

        var separate = unmatchedThere.Where(r => Holds(owner.Type, r.AttributeName, 0)).Select(r => r.AttributeName).ToList();
        if (separate.Count > 0) {
            return $"It holds {CountText.Noun(separate.Count, "a field", "fields")} that {other.Name} sends separately: "
                   + $"{string.Join(", ", separate)}.";
        }

        return $"The {other.Name} {Class} has no {Member} with this name.";
    }

    private static bool Holds(DataTypeDetail type, string fieldName, int depth) {
        if (depth >= SearchDepth) return false;

        return type.Members.Any(m =>
            (m.Role is DataTypeMemberRole.Field or DataTypeMemberRole.Alternative
             && string.Equals(m.Name, fieldName, StringComparison.Ordinal))
            || (m.Type is not null && Holds(m.Type, fieldName, depth + 1)));
    }
}
