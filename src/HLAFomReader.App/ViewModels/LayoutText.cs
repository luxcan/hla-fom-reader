using System.Globalization;
using System.Numerics;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.ViewModels;

/// <summary>Puts a datatype's layout into words.</summary>
public static class LayoutText {
    private const string UnknownKind = "value";

    /// <summary>A few words for a column, such as <c>16-bit unsigned</c> or <c>11 × 8-bit</c>.</summary>
    public static string Size(DataTypeSignature? layout) {
        if (layout is not { IsResolved: true }) return "size not stated";

        return layout.Shape switch {
            DataTypeShape.Record => "record",
            DataTypeShape.Variant => "variant record",
            DataTypeShape.Array when layout.Parts.Count == 0 => "text",
            DataTypeShape.Array => ArraySize(layout),
            _ => layout.Bits is { } bits ? $"{Number(bits)}-bit {KindOf(layout)}" : "size not stated",
        };
    }

    /// <summary>The same as part of a sentence, such as <c>one 16-bit unsigned value</c>.</summary>
    public static string Phrase(DataTypeSignature? layout) {
        if (layout is not { IsResolved: true }) return "data of unknown size";

        switch (layout.Shape) {
            case DataTypeShape.Record:
                return "a record";
            case DataTypeShape.Variant:
                return "a variant record";
            case DataTypeShape.Array when layout.Parts.Count == 0:
                return "text";
            case DataTypeShape.Array:
                var items = FixedCount(layout) == 1 ? "1 item" : $"{HowMany(layout)} items";
                return IsSingleValue(layout.Parts[0]) && layout.Parts[0].Bits is { } itemBits
                    ? $"{items} of {Number(itemBits)} bits each"
                    : $"an array of {items}";
            default:
                return layout.Bits is null ? "data of unknown size"
                    : KindOf(layout) == UnknownKind ? $"one {Size(layout)}"
                    : $"one {Size(layout)} value";
        }
    }

    /// <summary>
    /// How many of <paramref name="declared"/> are sent, when a count beside the member makes it
    /// more than one; empty otherwise.
    /// </summary>
    public static string Repeats(DataTypeSignature? layout, DataTypeDetail declared) {
        if (layout is not { Shape: DataTypeShape.Array, Count: not null } || declared.Shape == DataTypeShape.Array) return "";

        return $"sent {HowMany(layout)} times";
    }

    /// <summary>What kind of type it is, or empty for one the HLA 1.3 standard itself provides.</summary>
    public static string Kind(DataTypeDetail type) => type.Table switch {
        DataTypeTable.Basic => "basic type",
        DataTypeTable.Simple => "simple type",
        DataTypeTable.Enumerated => "enumeration",
        DataTypeTable.Array => "array",
        DataTypeTable.FixedRecord => "record",
        DataTypeTable.VariantRecord => "variant record",
        DataTypeTable.None => "not defined in this FOM",
        _ => "",
    };

    /// <summary>The span of a whole number, or empty for any other type.</summary>
    public static string Range(DataTypeSignature layout) {
        if (layout is not { Shape: DataTypeShape.Scalar, Bits: { } bits }) return "";

        var span = BigInteger.One << bits;
        return KindOf(layout) switch {
            "unsigned" => $"0 to {Grouped(span - 1)}",
            "signed" => $"{Grouped(-(span / 2))} to {Grouped(span / 2 - 1)}",
            _ => "",
        };
    }

    /// <summary>An enumerator's value, marked when it was worked out rather than read.</summary>
    public static string Value(DataTypeDetailMember enumerator) => enumerator.Value is not { } value ? ""
        : enumerator.IsComputed ? $"{value} (computed)" : value;

    /// <summary>The order a value's bytes are sent in, or empty when it is not stated.</summary>
    public static string ByteOrder(DataTypeSignature? layout) => layout?.Endian switch {
        "BE" when layout.Bits > 8 => "Big endian",
        "LE" when layout.Bits > 8 => "Little endian",
        _ => "",
    };

    /// <summary>Starts a sentence or a line of its own.</summary>
    public static string Capitalise(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    private static string ArraySize(DataTypeSignature array) {
        if (!IsSingleValue(array.Parts[0]) || array.Parts[0].Bits is not { } bits) return "array";

        return FixedCount(array) is { } count
            ? $"{Number(count)} × {Number(bits)}-bit"
            : $"{HowMany(array)} {Number(bits)}-bit values";
    }

    private static int? FixedCount(DataTypeSignature array) =>
        array.Count is { Minimum: { } minimum } count && count.Maximum == minimum ? minimum : null;

    /// <summary>The count as words that go before "items" or "times".</summary>
    private static string HowMany(DataTypeSignature array) => array.Count switch {
        // Files write "no limit" as the largest number there is, as well as leaving it open.
        { Minimum: { } from, Maximum: { } to } when from == to => Number(from),
        { Minimum: { } from, Maximum: { } to } when to != int.MaxValue => $"{Number(from)} to {Number(to)}",
        { Minimum: { } from } when from > 0 => $"{Number(from)} or more",
        { Kind: FomCardinalityKind.Unrecognized, Text: { } text } => text.Trim(),
        null or { Kind: FomCardinalityKind.Unspecified } => "an unstated number of",
        _ => "any number of",
    };

    private static bool IsSingleValue(DataTypeSignature layout) =>
        layout.Shape is DataTypeShape.Scalar or DataTypeShape.Enumerated;

    private static string KindOf(DataTypeSignature layout) => layout.Canonical.Split(':')[0] switch {
        "float" => "floating point",
        "int" => "signed",
        "uint" => "unsigned",
        "char" => "character",
        _ => UnknownKind,
    };

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Grouped(BigInteger value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
