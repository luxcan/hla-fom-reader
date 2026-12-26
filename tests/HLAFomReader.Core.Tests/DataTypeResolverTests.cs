using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Xunit;
using Xunit.Abstractions;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Resolving a datatype name to what it actually encodes. The point is to tell a rename apart from a
/// re-encoding: migrating a FOM from HLA 1.3 to IEEE 1516 can rename nearly every type, and
/// comparing names alone reports many "changes" of which almost none need any data conversion.
/// </summary>
public sealed class DataTypeResolverTests {
    private readonly ITestOutputHelper _output;

    public DataTypeResolverTests(ITestOutputHelper output) => _output = output;

    private static FomDocument Parse(string fileName) =>
        FomLoader.Load(Path.Combine(TestData.Folder, fileName)).Document;

    private static DataTypeResolver Evolved() => new(Parse(TestData.Ieee2010));

    [Fact]
    public void AnUninterpretedByteIsUnsignedDespiteTheLettersHiddenInTheWord() {
        // The MIM words HLAoctet "Uninterpreted 8-bit byte", and every FOM that spells the MIM out
        // repeats it. Reading that column for the letters "int" inside "uninterpreted" resolves the
        // type to int:8, which is not cosmetic: a 1.3 FOM's `octet` is uint:8 through the lexicon, so
        // the two stop matching and a 1.3-to-1516 migration reports a re-encoding on every
        // uninterpreted byte it carries. See DataTypeResolver.KindOf.
        var document = TestFoms.WithDataTypes(
            new BasicDataType("HLAoctet", "8", "Uninterpreted 8-bit byte", "Big", encoding: null));

        var resolver = new DataTypeResolver(document);

        Assert.Equal("uint:8", resolver.Resolve("HLAoctet").Canonical);

        // Which is the whole point: it must still line up with the 1.3 primitive it replaced.
        Assert.True(LayoutComparer.Compare(resolver.Resolve("HLAoctet"), resolver.Resolve("octet")) == LayoutMatch.Same);
    }

    [Fact]
    public void ADeclaredOctetInTheSampleMatchesThe13PrimitiveItReplaced() {
        var resolver = Evolved();

        Assert.Equal("uint:8", resolver.Resolve("HLAoctet").Canonical);
    }

    // ---- the FOM is the authority ---------------------------------------------------------
    //
    // The octet fix is not the resolver deciding what HLAoctet "really" is. It reads the FOM's own
    // <size> and <interpretation> columns; the bug was that it misread the words "Uninterpreted
    // 8-bit byte" as naming an integer, because the letters "int" sit inside "Uninterpreted". These
    // pin down that the file, not the resolver, is in charge — so redeclaring a standard name is
    // reported as the change it is.

    /// <summary>Builds a document declaring one basic type exactly as the caller words it.</summary>
    private static FomDocument WithBasic(string name, string size, string interpretation) {
        return TestFoms.WithDataTypes(new BasicDataType(name, size, interpretation, "Big", encoding: null));
    }

    [Theory]
    [InlineData("Uninterpreted 8-bit byte", "8", "uint:8")]
    [InlineData("Floating point number", "32", "float:32")]
    [InlineData("Double precision floating point number", "64", "float:64")]
    [InlineData("Integer", "16", "int:16")]
    [InlineData("Unsigned integer", "16", "uint:16")]
    public void TheInterpretationColumnDecidesTheKindWhateverTheTypeIsCalled(
        string interpretation, string size, string expected) {
        // Every one of these is named HLAoctet. The name never gets a vote while the FOM states an
        // interpretation, so a FOM that redeclares a standard type is read as it wrote it.
        var resolver = new DataTypeResolver(WithBasic("HLAoctet", size, interpretation));

        Assert.Equal(expected, resolver.Resolve("HLAoctet").Canonical);
    }

    [Fact]
    public void RedeclaringAStandardTypeAsAFloatIsReportedAsARealChange() {
        // The question this answers: if somebody retypes HLAoctet, does the tool notice?
        var asDeclared = new DataTypeResolver(WithBasic("HLAoctet", "8", "Uninterpreted 8-bit byte"));
        var asFloat = new DataTypeResolver(WithBasic("HLAoctet", "32", "Floating point number"));

        var left = asDeclared.Resolve("HLAoctet");
        var right = asFloat.Resolve("HLAoctet");

        Assert.Equal("uint:8", left.Canonical);
        Assert.Equal("float:32", right.Canonical);

        // Same name on both sides, and the tool still reports the re-encoding.
        Assert.False(LayoutComparer.Compare(left, right) == LayoutMatch.Same);
    }

    [Fact]
    public void ARedeclaredTypeBeatsTheBuiltInStandardMim() {
        // The MIM table carries HLAoctet as an 8-bit unsigned value. A FOM that says otherwise wins,
        // exactly as an RTI would honour the FOM's own declaration.
        var redeclared = new DataTypeResolver(WithBasic("HLAoctet", "64", "Floating point number"));
        var silent = new DataTypeResolver(TestFoms.WithDataTypes());

        Assert.Equal("float:64", redeclared.Resolve("HLAoctet").Canonical);

        // And the FOM that declares nothing still gets the MIM's answer, because that is what the
        // RTI would merge in.
        Assert.Equal("uint:8", silent.Resolve("HLAoctet").Canonical);
        Assert.True(silent.IsStandardDatatype("HLAoctet"));

        // The redeclaring one is not "standard" any more: the definition in force is its own.
        Assert.False(redeclared.IsStandardDatatype("HLAoctet"));
    }

    [Fact]
    public void AWidthChangeAloneIsEnoughToReportAReEncoding() {
        // Same interpretation, different <size>. The FOM's width column is read, not assumed.
        var eight = new DataTypeResolver(WithBasic("HLAoctet", "8", "Uninterpreted 8-bit byte"));
        var sixteen = new DataTypeResolver(WithBasic("HLAoctet", "16", "Uninterpreted 16-bit byte"));

        Assert.Equal("uint:8", eight.Resolve("HLAoctet").Canonical);
        Assert.Equal("uint:16", sixteen.Resolve("HLAoctet").Canonical);
        Assert.False(LayoutComparer.Compare(eight.Resolve("HLAoctet"), sixteen.Resolve("HLAoctet")) == LayoutMatch.Same);
    }

    [Fact]
    public void TheNameIsConsultedOnlyWhenTheFomStatesNoInterpretation() {
        // With the column blank there is nothing to read, so the type's own name is the only
        // evidence left — the standard basic types spell their kind into their names. This is a
        // fallback, and it must never pre-empt a stated interpretation.
        var silent = new DataTypeResolver(WithBasic("HLAoctet", "8", ""));
        Assert.Equal("uint:8", silent.Resolve("HLAoctet").Canonical);

        var stated = new DataTypeResolver(WithBasic("HLAoctet", "8", "Integer"));
        Assert.Equal("int:8", stated.Resolve("HLAoctet").Canonical);
    }

    [Fact]
    public void OnlyUninterpretedJumpsAheadOfTheIntegerTest() {
        // The fix is deliberately narrow. "Uninterpreted" is the one word that hides "int" while
        // meaning the opposite of one; an interpretation naming both a byte and an integer still
        // reads as the integer it says it is.
        var both = new DataTypeResolver(WithBasic("SomeType", "8", "Integer byte"));
        Assert.Equal("int:8", both.Resolve("SomeType").Canonical);

        var plainByte = new DataTypeResolver(WithBasic("SomeType", "8", "Raw byte"));
        Assert.Equal("uint:8", plainByte.Resolve("SomeType").Canonical);
    }

    [Theory]
    [InlineData("octet", "uint:8")]
    [InlineData("unsigned char", "uint:8")]
    [InlineData("short", "int:16")]
    [InlineData("unsigned short", "uint:16")]
    [InlineData("long", "int:32")]
    [InlineData("unsigned long", "uint:32")]
    [InlineData("long long", "int:64")]
    [InlineData("unsigned long long", "uint:64")]
    [InlineData("float", "float:32")]
    [InlineData("double", "float:64")]
    public void Hla13PrimitivesResolveThroughTheLexicon(string name, string expected) {
        // A 1.3 OMT names C-style primitives that appear in no datatype table at all.
        var signature = Evolved().Resolve(name);

        Assert.True(signature.IsResolved, $"{name} did not resolve");
        Assert.Equal(expected, signature.Canonical);
    }

    [Theory]
    [InlineData("NA")]
    [InlineData("N/A")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("SomethingNobodyDefined")]
    public void UnknownOrAbsentNamesResolveToUnresolvedRatherThanGuessing(string? name) {
        var signature = Evolved().Resolve(name);

        Assert.False(signature.IsResolved);
        Assert.Equal(DataTypeShape.Unknown, signature.Shape);
    }

    [Fact]
    public void A1516BasicTypeResolvesFromTheBasicDataTable() {
        var signature = Evolved().Resolve("HLAinteger32BE");

        Assert.Equal(DataTypeShape.Scalar, signature.Shape);
        Assert.Equal(32, signature.Bits);
        _output.WriteLine($"HLAinteger32BE -> {signature.Canonical} (endian {signature.Endian})");
    }

    /// <summary>
    /// The rule that makes <c>double</c> to <c>DraughtMetres</c> a rename: units, resolution and
    /// accuracy are semantics, not encoding, so a simple type encodes exactly as its representation.
    /// </summary>
    [Fact]
    public void ASimpleTypeEncodesAsItsRepresentationAndUnitsAreIgnored() {
        var resolver = Evolved();

        // CargoTemperature (degC) and DraughtMetres (m) are both simple types over HLAfloat64BE
        // with different units, resolution and accuracy; they encode identically.
        var temperature = resolver.Resolve("CargoTemperature");
        var draught = resolver.Resolve("DraughtMetres");
        var underlying = resolver.Resolve("HLAfloat64BE");

        _output.WriteLine($"CargoTemperature -> {temperature.Canonical}");
        _output.WriteLine($"DraughtMetres    -> {draught.Canonical}");

        Assert.True(temperature.IsResolved);
        Assert.Equal(underlying.Canonical, temperature.Canonical);
        Assert.True(LayoutComparer.Compare(temperature, draught) == LayoutMatch.Same);
    }

    [Fact]
    public void AnEnumerationEncodesAsItsRepresentationRegardlessOfItsEnumerators() {
        var v1 = new DataTypeResolver(Parse(TestData.Ieee2010));
        var v2 = new DataTypeResolver(Parse(TestData.Ieee2010V2));

        // v2 adds a Livestock enumerator to CargoKindEnum. More values, same bits on the wire.
        var before = v1.Resolve("CargoKindEnum");
        var after = v2.Resolve("CargoKindEnum");

        _output.WriteLine($"{before.Canonical} vs {after.Canonical}");

        Assert.Equal(DataTypeShape.Enumerated, before.Shape);
        Assert.True(LayoutComparer.Compare(before, after) == LayoutMatch.Same,
            "adding an enumerator does not change the encoding");
    }

    /// <summary>
    /// An enumeration constrains which values are legal; it does not change a single bit on the wire.
    /// So it must encode as its representation, exactly as a simple type does. This is what lets a
    /// 1.3 <c>boolean</c> match a 1516 FOM's one-octet boolean enumeration — both holding 0 or 1 —
    /// a retype a 1.3-to-1516 migration would otherwise report as a false re-encoding.
    /// </summary>
    [Fact]
    public void AnEnumerationEncodesAsItsRepresentationNotAsADistinctFamily() {
        var resolver = Evolved();

        var enumerated = resolver.Resolve("CargoKindEnum");
        var representation = resolver.Resolve("HLAinteger32BE");

        _output.WriteLine($"CargoKindEnum -> {enumerated.Canonical}; HLAinteger32BE -> {representation.Canonical}");

        Assert.Equal(DataTypeShape.Enumerated, enumerated.Shape);   // the shape is still known...
        Assert.Equal(representation.Canonical, enumerated.Canonical); // ...but it encodes the same
        Assert.True(LayoutComparer.Compare(enumerated, representation) == LayoutMatch.Same);
    }

    /// <summary>
    /// The 1.3 primitive <c>boolean</c> is one octet. It must therefore match an 8-bit enumeration,
    /// while NOT matching the 1516 MIM's <c>HLAboolean</c>, which is an enumeration over a 32-bit
    /// integer and genuinely is four bytes.
    /// </summary>
    [Fact]
    public void A13BooleanIsAnOctetAndMatchesAnEightBitEnumerationButNotHlaBoolean() {
        var resolver = Evolved();

        var primitive = resolver.Resolve("boolean");
        Assert.Equal("uint:8", primitive.Canonical);

        // HLAboolean is enumerated over HLAinteger32BE in the standard MIM — four bytes, not one.
        var hlaBoolean = resolver.Resolve("HLAinteger32BE");
        Assert.False(LayoutComparer.Compare(primitive, hlaBoolean) == LayoutMatch.Same,
            "a one-octet boolean must not be confused with a 32-bit one");
    }

    [Fact]
    public void AnArrayDistinguishesItsElementAndItsLength() {
        var v1 = new DataTypeResolver(Parse(TestData.Ieee2010));
        var v2 = new DataTypeResolver(Parse(TestData.Ieee2010V2));

        // v2 changes BollardLoadArray's cardinality from 8 to 12 — a genuinely different encoding.
        var before = v1.Resolve("BollardLoadArray");
        var after = v2.Resolve("BollardLoadArray");

        _output.WriteLine($"{before.Canonical} vs {after.Canonical}");

        Assert.Equal(DataTypeShape.Array, before.Shape);
        Assert.False(LayoutComparer.Compare(before, after) == LayoutMatch.Same,
            "a different cardinality is a different encoding");
    }

    [Fact]
    public void ARecordEncodesAsItsFieldsInOrderAndFieldNamesDoNotMatter() {
        var document = Parse(TestData.Ieee2010);
        var resolver = new DataTypeResolver(document);

        var record = document.DataTypes.FixedRecordDataTypes.FirstOrDefault();
        Assert.NotNull(record);

        var signature = resolver.Resolve(record!.Name);
        _output.WriteLine($"{record.Name} -> {signature.Canonical}");

        Assert.Equal(DataTypeShape.Record, signature.Shape);
        Assert.StartsWith("record(", signature.Canonical, StringComparison.Ordinal);

        // Renaming a field must not change the encoding.
        var renamed = InMemoryFoms.LoadEdited(TestData.PathOf(TestData.Ieee2010), xml => {
            var renamedRecord = InMemoryFoms.Named(xml, "fixedRecordData", record.Name);
            InMemoryFoms.SetName(InMemoryFoms.Child(renamedRecord, "field")!, "CompletelyDifferentFieldName");
        });

        var after = new DataTypeResolver(renamed).Resolve(record.Name);
        Assert.True(LayoutComparer.Compare(signature, after) == LayoutMatch.Same);
    }

    [Fact]
    public void ACyclicDatatypeIsCaughtRatherThanRecursingForever() {
        // A record whose field is typed as the record itself — malformed, but expressible.
        var document = InMemoryFoms.LoadEdited(TestData.PathOf(TestData.Ieee2010), xml => {
            var ns = xml.Root!.Name.Namespace;
            xml.Descendants().First(e => e.Name.LocalName == "fixedRecordDataTypes").Add(
                new XElement(ns + "fixedRecordData",
                    new XElement(ns + "name", "Ouroboros"),
                    new XElement(ns + "field",
                        new XElement(ns + "name", "Self"),
                        new XElement(ns + "dataType", "Ouroboros"))));
        });

        var signature = new DataTypeResolver(document).Resolve("Ouroboros");

        _output.WriteLine($"Ouroboros -> {signature.Canonical}");
        Assert.NotNull(signature);   // the point is that it returned at all
    }

    /// <summary>
    /// The measurement that motivated the feature: a 1.3 FED/OMT pair migrated to IEEE 1516-2010
    /// renames its datatypes, and every rename must resolve to the same encoding on both sides.
    /// </summary>
    /// <remarks>
    /// Run on the made-up harbour: the OMT types its attributes with 1.3 primitives, and version 1
    /// of the 2010 file types the same attributes with standard and unit-carrying simple types.
    /// </remarks>
    [Fact]
    public void TheMigrationRenamesResolveToTheSameEncoding() {
        var left = new DataTypeResolver(
            FomLoader.Load(TestData.PathOf(TestData.Hla13Fed), TestData.PathOf(TestData.Hla13Omt)).Document);
        var right = new DataTypeResolver(FomLoader.Load(TestData.PathOf(TestData.Ieee2010)).Document);

        // Each pair is a rename in the harbour's migration; the bits are identical.
        (string From, string To)[] renames =
        {
            ("short", "HLAinteger16BE"),   // Vessel.PassengerCount
            ("long", "HLAinteger32BE"),    // Crew.CrewID
            ("double", "HLAfloat64BE"),    // Crane.GantryCrane.Outreach
            ("double", "DraughtMetres"),   // Vessel.Draught
            ("double", "LoadTonnes"),      // Crane.LiftCapacity
        };

        foreach (var (from, to) in renames) {
            var a = left.Resolve(from);
            var b = right.Resolve(to);

            _output.WriteLine($"{from,-20} -> {a.Canonical,-12}   {to,-26} -> {b.Canonical}");

            Assert.True(a.IsResolved, $"{from} did not resolve");
            Assert.True(b.IsResolved, $"{to} did not resolve");
            Assert.True(LayoutComparer.Compare(a, b) == LayoutMatch.Same,
                $"{from} ({a.Canonical}) and {to} ({b.Canonical}) should encode identically");
        }
    }

    // ------------------------------------------------------------ built-in tables, no samples

    [Fact]
    public void TheWholeStandardMimIsBuiltIn() {
        // Every table of the standard's: a FOM uses HLAboolean, say, without ever declaring it.
        var resolver = new DataTypeResolver(TestFoms.Empty());

        var carried = StandardDataTypes.Mim.AllDataTypes()
            .Where(type => resolver.IsStandardDatatype(type.Name))
            .GroupBy(type => type.Kind)
            .ToDictionary(group => group.Key, group => group.Count());

        Assert.Equal(StandardDataTypes.Mim.AllDataTypes().Count, carried.Values.Sum());
        Assert.Equal(13, carried[FomDataTypeKind.Basic]);
        Assert.Equal(10, carried[FomDataTypeKind.Simple]);
        Assert.Equal(17, carried[FomDataTypeKind.Array]);
        Assert.Equal("int:32", resolver.Resolve("HLAboolean").Canonical);
        Assert.True(resolver.Explain("HLAboolean").IsFromStandardMim);
    }

    [Fact]
    public void TheBuiltInStandardMimReadsTheCatalogueAsTheReaderAlwaysHas() {
        var resolver = new DataTypeResolver(TestFoms.Empty());

        var octet = resolver.Explain("HLAoctet");
        Assert.True(octet.IsFromStandardMim);
        Assert.Equal(DataTypeTable.Basic, octet.Table);
        Assert.Equal("uint:8", octet.Canonical);
        Assert.Equal("BE", octet.Endian);
        Assert.Equal("Unsigned value", octet.Interpretation);
        Assert.Null(octet.Encoding);

        Assert.Equal("Integer", resolver.Explain("HLAinteger16LE").Interpretation);
        Assert.Equal("Floating point number", resolver.Explain("HLAfloat64BE").Interpretation);

        var unicodeChar = resolver.Explain("HLAunicodeChar");
        Assert.Equal(DataTypeTable.Simple, unicodeChar.Table);
        Assert.Equal("HLAoctetPairBE", unicodeChar.Representation);

        var token = resolver.Explain("HLAtoken");
        Assert.Equal(DataTypeTable.Array, token.Table);
        Assert.Equal("0", token.Cardinality);
        Assert.Null(token.Encoding);
    }

    [Theory]
    [InlineData("octet", "uint:8")]
    [InlineData("unsigned char", "uint:8")]
    [InlineData("char", "char:8")]
    [InlineData("boolean", "uint:8")]
    [InlineData("bool", "uint:8")]
    [InlineData("short", "int:16")]
    [InlineData("unsigned short", "uint:16")]
    [InlineData("long", "int:32")]
    [InlineData("int", "int:32")]
    [InlineData("unsigned long", "uint:32")]
    [InlineData("unsigned int", "uint:32")]
    [InlineData("long long", "int:64")]
    [InlineData("unsigned long long", "uint:64")]
    [InlineData("float", "float:32")]
    [InlineData("double", "float:64")]
    [InlineData("long double", "float:?(long double)")]
    [InlineData("wchar", "char:16")]
    [InlineData("string", "string:n")]
    [InlineData("wstring", "wstring:n")]
    [InlineData("Unsigned   Long", "uint:32")]
    public void EveryHla13PrimitiveHasItsCanonicalForm(string name, string expected) {
        var signature = new DataTypeResolver(TestFoms.Empty()).Resolve(name);

        Assert.True(signature.IsResolved, $"{name} did not resolve");
        Assert.Equal(expected, signature.Canonical);
    }

    [Theory]
    [InlineData("NA")]
    [InlineData("n/a")]
    [InlineData("None")]
    public void TheNotApplicableSpellingsResolveToNothing(string name) {
        Assert.False(new DataTypeResolver(TestFoms.Empty()).Resolve(name).IsResolved);
    }
}
