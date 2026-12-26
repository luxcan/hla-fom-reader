using System;
using System.Collections.Generic;
using System.Linq;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Comparison;

/// <summary>
/// Compares two resolved datatypes part by part, and says so when the files leave the answer open.
/// </summary>
/// <remarks>
/// Comparing <see cref="DataTypeSignature.Canonical"/> alone can only say equal or not equal, and an
/// HLA 1.3 enumeration never states its size. Read that way, every record holding one looks changed.
/// </remarks>
public static class LayoutComparer {
    /// <summary>Compares two layouts. A missing one is <see cref="LayoutMatch.Unconfirmed"/>.</summary>
    public static LayoutMatch Compare(DataTypeSignature? left, DataTypeSignature? right) {
        if (left is null || right is null) return LayoutMatch.Unconfirmed;

        left = Unwrap(left);
        right = Unwrap(right);

        if (!left.IsResolved || !right.IsResolved) {
            // Both files say outright that no type applies. That is agreement, unlike a type left out.
            return SaysNoTypeApplies(left) && SaysNoTypeApplies(right) ? LayoutMatch.Same : LayoutMatch.Unconfirmed;
        }

        if (left.Shape == DataTypeShape.Array || right.Shape == DataTypeShape.Array) return CompareArrays(left, right);
        if (IsSingleValue(left) && IsSingleValue(right)) return CompareSingleValues(left, right);
        if (left.Shape != right.Shape) return LayoutMatch.Different;

        return Worst(CompareEncodings(left, right),
            left.Shape == DataTypeShape.Variant ? CompareVariants(left, right) : CompareRecords(left, right));
    }

    /// <summary>A record of one field puts exactly that field on the wire.</summary>
    private static DataTypeSignature Unwrap(DataTypeSignature type) {
        while (type is { Shape: DataTypeShape.Record, Parts.Count: 1 }) type = type.Parts[0];
        return type;
    }

    private static bool SaysNoTypeApplies(DataTypeSignature type) =>
        !type.IsResolved && OmtNormalizer.IsNotApplicable(type.SourceName);

    // ---- single values -------------------------------------------------------------------------

    private static bool IsSingleValue(DataTypeSignature type) =>
        type.Shape is DataTypeShape.Scalar or DataTypeShape.Enumerated;

    private static LayoutMatch CompareSingleValues(DataTypeSignature left, DataTypeSignature right) {
        // The same unsized enumeration on both sides lands here too: one name, one meaning.
        if (string.Equals(left.Canonical, right.Canonical, StringComparison.Ordinal)) return CompareByteOrder(left, right);

        if (left.Bits is null || right.Bits is null) return LayoutMatch.Unconfirmed;
        if (left.Bits != right.Bits) return LayoutMatch.Different;

        var (a, b) = (FamilyOf(left), FamilyOf(right));
        if (a is null || b is null) return LayoutMatch.Unconfirmed;

        return a == b ? CompareByteOrder(left, right) : LayoutMatch.Different;
    }

    /// <summary>
    /// How the bits are read. A character code and a true-or-false value are unsigned numbers. Null when
    /// the FOM declares a basic type without saying what it holds.
    /// </summary>
    private static string? FamilyOf(DataTypeSignature type) => type.Canonical.Split(':')[0] switch {
        "uint" or "char" or "bool" => "uint",
        "int" => "int",
        "float" => "float",
        _ => null,
    };

    /// <summary>A byte order only one side states says nothing against the other.</summary>
    private static LayoutMatch CompareByteOrder(DataTypeSignature left, DataTypeSignature right) =>
        left.Endian is not null && right.Endian is not null && left.Endian != right.Endian && left.Bits != 8
            ? LayoutMatch.Different
            : LayoutMatch.Same;

    // ---- records and variant records -----------------------------------------------------------

    private static LayoutMatch CompareRecords(DataTypeSignature left, DataTypeSignature right) {
        if (left.Parts.Count != right.Parts.Count) return LayoutMatch.Different;

        // The same fields in another order put, say, a longitude where a latitude is expected. That the
        // two are the same size makes it easier to miss, not harmless.
        if (HoldsTheSameLabels(left, right) && !left.Labels.SequenceEqual(right.Labels, StringComparer.Ordinal))
            return LayoutMatch.Different;

        return WorstOf(left.Parts.Zip(right.Parts, Compare));
    }

    private static LayoutMatch CompareVariants(DataTypeSignature left, DataTypeSignature right) {
        // The first part is what chooses the alternative; the labels are of the alternatives after it.
        var choice = Compare(left.Parts[0], right.Parts[0]);
        if (left.Parts.Count != right.Parts.Count) return LayoutMatch.Different;

        // The order alternatives are listed in is not on the wire. Which value chooses which one is.
        if (HoldsTheSameLabels(left, right)) {
            return Worst(choice, WorstOf(left.Labels.Select((label, i) =>
                Compare(left.Parts[i + 1], right.Parts[IndexOf(right.Labels, label) + 1]))));
        }

        // Named differently, so which goes with which is a guess even when every one lines up.
        return Worst(LayoutMatch.Unconfirmed,
            Worst(choice, WorstOf(left.Parts.Skip(1).Zip(right.Parts.Skip(1), Compare))));
    }

    private static bool HoldsTheSameLabels(DataTypeSignature left, DataTypeSignature right) =>
        left.Labels.Count == right.Labels.Count
        && left.Labels.Distinct(StringComparer.Ordinal).Count() == left.Labels.Count
        && left.Labels.ToHashSet(StringComparer.Ordinal).SetEquals(right.Labels);

    private static int IndexOf(IReadOnlyList<string> labels, string label) {
        var index = 0;
        while (labels[index] != label) index++;
        return index;
    }

    // ---- arrays --------------------------------------------------------------------------------

    private static LayoutMatch CompareArrays(DataTypeSignature left, DataTypeSignature right) {
        if (left.Shape == right.Shape) {
            // Text states no element, so an array of characters may or may not be the same thing.
            if (left.Parts.Count == 0 || right.Parts.Count == 0) {
                return left.Parts.Count == right.Parts.Count && left.Canonical == right.Canonical
                    ? LayoutMatch.Same
                    : LayoutMatch.Unconfirmed;
            }

            return Worst(CompareEncodings(left, right),
                Worst(Compare(left.Parts[0], right.Parts[0]), CompareCounts(left.Count, right.Count)));
        }

        var array = left.Shape == DataTypeShape.Array ? left : right;
        var other = ReferenceEquals(array, left) ? right : left;

        if (array.Parts.Count == 0) return LayoutMatch.Different;

        // Three numbers in a row are three numbers, whether the FOM calls them an array or a record.
        if (other.Shape == DataTypeShape.Record && FixedCount(array.Count) == other.Parts.Count)
            return WorstOf(other.Parts.Select(part => Compare(array.Parts[0], part)));

        // One value against several: an HLA 1.3 file often leaves the count out, so matching
        // elements are a question for the reader, and different ones are already an answer.
        return Compare(array.Parts[0], other) == LayoutMatch.Different
            ? LayoutMatch.Different
            : LayoutMatch.Unconfirmed;
    }

    private static LayoutMatch CompareCounts(FomCardinality? left, FomCardinality? right) {
        if (left is not { } a || right is not { } b) return LayoutMatch.Unconfirmed;
        if (a.Kind == FomCardinalityKind.Unrecognized && a == b) return LayoutMatch.Same;
        if (!IsStated(a) || !IsStated(b)) return LayoutMatch.Unconfirmed;

        // "0+", "Dynamic" and "[1..100]" all mean the count varies; which counts are legal is not layout.
        return FixedCount(a) == FixedCount(b) ? LayoutMatch.Same : LayoutMatch.Different;
    }

    /// <summary>The one count an array can have, or null when it varies or is not stated.</summary>
    private static int? FixedCount(FomCardinality? count) =>
        count is { Minimum: { } minimum } stated && stated.Maximum == minimum ? minimum : null;

    private static bool IsStated(FomCardinality count) =>
        count.Kind is not (FomCardinalityKind.Unspecified or FomCardinalityKind.Unrecognized);

    // ---- encodings -----------------------------------------------------------------------------

    /// <summary>
    /// The named rule for packing a record or array. Only the two standard array encodings are known to
    /// differ, by a count sent first; what a name of the FOM's own means, the file does not say.
    /// </summary>
    private static LayoutMatch CompareEncodings(DataTypeSignature left, DataTypeSignature right) {
        if (left.Encoding is not { } a || right.Encoding is not { } b) return LayoutMatch.Same;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return LayoutMatch.Same;

        return IsStandardArray(a) && IsStandardArray(b) ? LayoutMatch.Different : LayoutMatch.Unconfirmed;
    }

    private static bool IsStandardArray(string encoding) =>
        encoding.Equals("HLAfixedArray", StringComparison.OrdinalIgnoreCase)
        || encoding.Equals("HLAvariableArray", StringComparison.OrdinalIgnoreCase);

    private static LayoutMatch WorstOf(IEnumerable<LayoutMatch> matches) =>
        matches.DefaultIfEmpty(LayoutMatch.Same).Max();

    private static LayoutMatch Worst(LayoutMatch a, LayoutMatch b) => a > b ? a : b;
}
