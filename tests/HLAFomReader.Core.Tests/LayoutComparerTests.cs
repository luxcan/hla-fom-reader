using System.Linq;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Whether two datatypes are the same on the wire, including the answer "the files do not say".
/// </summary>
public sealed class LayoutComparerTests {
    private static DataTypeSignature Scalar(string canonical, int? bits, string? endian = null) => new() {
        Shape = DataTypeShape.Scalar,
        Canonical = canonical,
        Bits = bits,
        Endian = endian,
        SourceName = canonical,
    };

    private static DataTypeSignature Unsized(string name) => new() {
        Shape = DataTypeShape.Enumerated,
        Canonical = $"enum:?({name})",
        SourceName = name,
    };

    private static DataTypeSignature Array(DataTypeSignature element, string? count) => new() {
        Shape = DataTypeShape.Array,
        Canonical = $"array({element.Canonical},{count})",
        SourceName = "Array",
        Parts = new[] { element },
        Count = FomCardinality.Parse(count),
    };

    private static DataTypeSignature Record(params DataTypeSignature[] parts) => new() {
        Shape = DataTypeShape.Record,
        Canonical = $"record({string.Join(",", parts.Select(p => p.Canonical))})",
        SourceName = "Record",
        Parts = parts,
    };

    private static readonly DataTypeSignature s_byte = Scalar("uint:8", 8);
    private static readonly DataTypeSignature s_short = Scalar("int:16", 16);
    private static readonly DataTypeSignature s_long = Scalar("int:32", 32);

    private static void Expect(LayoutMatch expected, DataTypeSignature? a, DataTypeSignature? b) {
        Assert.Equal(expected, LayoutComparer.Compare(a, b));
        Assert.Equal(expected, LayoutComparer.Compare(b, a));
    }

    [Fact]
    public void SingleValuesCompareByKindAndSize() {
        Expect(LayoutMatch.Same, s_short, Scalar("int:16", 16));
        Expect(LayoutMatch.Different, s_short, s_long);
    }

    /// <summary>HLA 1.3 never states the size of an enumeration, so nothing can be claimed against a sized one.</summary>
    [Fact]
    public void AnEnumerationWithNoSizeCannotBeConfirmed() {
        Expect(LayoutMatch.Unconfirmed, Unsized("DamageEnum"), s_long);
        Expect(LayoutMatch.Unconfirmed, Unsized("DamageEnum"), Unsized("OtherEnum"));
        Expect(LayoutMatch.Same, Unsized("DamageEnum"), Unsized("DamageEnum"));
    }

    [Fact]
    public void AMissingTypeCannotBeConfirmed() {
        Expect(LayoutMatch.Unconfirmed, null, s_long);
        Expect(LayoutMatch.Unconfirmed, DataTypeSignature.Unresolved("Lost"), DataTypeSignature.Unresolved("Lost"));
    }

    [Fact]
    public void ByteOrderCountsOnlyWhenBothFilesStateIt() {
        Expect(LayoutMatch.Different, Scalar("int:32", 32, "BE"), Scalar("int:32", 32, "LE"));
        Expect(LayoutMatch.Same, Scalar("int:32", 32, "BE"), s_long);
        Expect(LayoutMatch.Same, Scalar("uint:8", 8, "BE"), Scalar("uint:8", 8, "LE"));
    }

    [Theory]
    [InlineData("11", "11", LayoutMatch.Same)]
    [InlineData("11", "12", LayoutMatch.Different)]
    [InlineData("11", "Dynamic", LayoutMatch.Different)]
    [InlineData("0+", "Dynamic", LayoutMatch.Same)]
    [InlineData("1+", "[1..2147483647]", LayoutMatch.Same)]
    [InlineData("11", null, LayoutMatch.Unconfirmed)]
    [InlineData("0-1", "Dynamic", LayoutMatch.Unconfirmed)]
    [InlineData("[3..3]", "3", LayoutMatch.Same)]
    [InlineData("3,4", "3,4", LayoutMatch.Same)]
    public void ArraysCompareByHowManyItemsTheyHold(string left, string? right, LayoutMatch expected) =>
        Expect(expected, Array(s_byte, left), Array(s_byte, right));

    [Fact]
    public void OneValueAgainstSeveralIsAQuestionUnlessTheItemsDiffer() {
        Expect(LayoutMatch.Unconfirmed, s_byte, Array(s_byte, "Dynamic"));
        Expect(LayoutMatch.Different, s_long, Array(s_byte, "Dynamic"));
    }

    /// <summary>One field known to differ settles a record, whatever else in it is unclear.</summary>
    [Fact]
    public void TheWorstFieldSpeaksForTheRecord() {
        Expect(LayoutMatch.Same, Record(s_byte, s_long), Record(s_byte, s_long));
        Expect(LayoutMatch.Unconfirmed, Record(Unsized("Kind"), s_long), Record(s_byte, s_long));
        Expect(LayoutMatch.Different, Record(Unsized("Kind"), s_long), Record(s_byte, s_short));
        Expect(LayoutMatch.Different, Record(s_byte, s_long), Record(s_byte, s_long, s_byte));
    }

    [Fact]
    public void ARecordOfOneFieldIsThatField() => Expect(LayoutMatch.Same, Record(s_long), s_long);

    [Theory]
    [InlineData("uint:8", "char:8", LayoutMatch.Same)]
    [InlineData("uint:8", "bool:8", LayoutMatch.Same)]
    [InlineData("uint:32", "int:32", LayoutMatch.Different)]
    [InlineData("int:32", "float:32", LayoutMatch.Different)]
    [InlineData("scalar:32", "int:32", LayoutMatch.Unconfirmed)]
    public void ValuesOfOneSizeCompareByHowTheirBitsAreRead(string left, string right, LayoutMatch expected) {
        var bits = int.Parse(left.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture);
        Expect(expected, Scalar(left, bits), Scalar(right, bits));
    }

    // ---- names inside records and variants, and encodings -----------------------------------------

    private static DataTypeSignature Resolve(FomDataType type) {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        builder.AddDataType(type);
        return new DataTypeResolver(builder.Build()).Resolve(type.Name);
    }

    private static DataTypeSignature Fields(params (string Name, string Type)[] fields) =>
        Resolve(new FixedRecordDataType("Pair", encoding: null, include: null,
            fields: fields.Select(f => new RecordField(f.Name, f.Type, null, null, null, null, null))));

    /// <summary>Reading a longitude as a latitude is a real difference, though the two are the same size.</summary>
    [Fact]
    public void FieldsThatSwapPlacesAreADifference() {
        var before = Fields(("Lat", "HLAfloat64BE"), ("Lon", "HLAfloat64BE"));

        Expect(LayoutMatch.Different, before, Fields(("Lon", "HLAfloat64BE"), ("Lat", "HLAfloat64BE")));
        Expect(LayoutMatch.Same, before, Fields(("Latitude", "HLAfloat64BE"), ("Longitude", "HLAfloat64BE")));
    }

    private static DataTypeSignature Choice(params (string Enumerator, string Type)[] alternatives) =>
        Resolve(new VariantRecordDataType("Choice", "Kind", "HLAoctet", encoding: null,
            alternatives: alternatives.Select(a => new VariantAlternative(a.Enumerator, a.Enumerator, a.Type))));

    /// <summary>What a variant puts on the wire depends on which value chooses which type, not on listing order.</summary>
    [Fact]
    public void AlternativesAreMatchedByWhatChoosesThem() {
        var before = Choice(("Red", "HLAinteger32BE"), ("Blue", "HLAfloat32BE"));

        Expect(LayoutMatch.Same, before, Choice(("Blue", "HLAfloat32BE"), ("Red", "HLAinteger32BE")));
        Expect(LayoutMatch.Different, before, Choice(("Blue", "HLAinteger32BE"), ("Red", "HLAfloat32BE")));
        Expect(LayoutMatch.Unconfirmed, before, Choice(("One", "HLAinteger32BE"), ("Two", "HLAfloat32BE")));
        Expect(LayoutMatch.Same, Choice(("Red", "NA")), Choice(("Red", "NA")));
    }

    [Theory]
    [InlineData("HLAvariableArray", "HLAvariableArray", LayoutMatch.Same)]
    [InlineData("HLAvariableArray", null, LayoutMatch.Same)]
    [InlineData("HLAvariableArray", "HLAfixedArray", LayoutMatch.Different)]
    [InlineData("HLAvariableArray", "RPRlengthlessArray", LayoutMatch.Unconfirmed)]
    public void ArraysThatNameDifferentEncodingsAreNotTheSame(string left, string? right, LayoutMatch expected) =>
        Expect(expected,
            Resolve(new ArrayDataType("List", "HLAoctet", "Dynamic", left)),
            Resolve(new ArrayDataType("List", "HLAoctet", "Dynamic", right)));

    [Fact]
    public void AnArrayOfThreeIsARecordOfThree() {
        Expect(LayoutMatch.Same, Array(s_long, "3"), Record(s_long, s_long, s_long));
        Expect(LayoutMatch.Different, Array(s_long, "3"), Record(s_long, s_long, s_short));
    }

    // ---- counts stated beside a field -----------------------------------------------------------

    private static FomDocument WithRecord(string? fieldCount) {
        var builder = new FomDocumentBuilder(FomStandard.Hla13);
        builder.AddDataType(new FixedRecordDataType("Marking", encoding: null, include: null, fields: new[] {
            Field("Encoding", null),
            Field("Letters", fieldCount),
        }));
        return builder.Build();

        static RecordField Field(string name, string? count) => new(name, "octet", count, null, null, null, null);
    }

    /// <summary>An HLA 1.3 OMT gives a field's count beside it, and the count is part of the layout.</summary>
    [Theory]
    [InlineData("11", "record(uint:8,array(uint:8,11))")]
    [InlineData("1", "record(uint:8,uint:8)")]
    [InlineData(null, "record(uint:8,uint:8)")]
    public void TheCountOfAFieldIsPartOfTheRecord(string? count, string expected) =>
        Assert.Equal(expected, new DataTypeResolver(WithRecord(count)).Resolve("Marking").Canonical);

    [Fact]
    public void ACountMayNameWhatItDependsOn() {
        var resolver = new DataTypeResolver(WithRecord(null));

        Expect(LayoutMatch.Same,
            resolver.Resolve("octet", FomCardinality.Parse("0+ (NumberOfRecords)")),
            resolver.Resolve("octet", FomCardinality.Parse("Dynamic")));
    }

    // ---- other details ---------------------------------------------------------------------------

    /// <summary>The two standards spell the same sharing and ownership differently.</summary>
    [Theory]
    [InlineData("IR", "PublishSubscribe")]
    [InlineData("PS", "PublishSubscribe")]
    [InlineData("Publish", "Publish")]
    [InlineData("R", "Subscribe")]
    [InlineData("N", "Neither")]
    [InlineData("NA", null)]
    [InlineData(null, null)]
    public void SharingFoldsAcrossTheStandards(string? written, string? expected) =>
        Assert.Equal(expected, OmtNormalizer.NormalizeSharing(written));

    [Theory]
    [InlineData("TA", "DivestAcquire")]
    [InlineData("N", "NoTransfer")]
    [InlineData("N/A", null)]
    public void OwnershipFoldsAcrossTheStandards(string written, string? expected) =>
        Assert.Equal(expected, OmtNormalizer.NormalizeOwnership(written));
}
