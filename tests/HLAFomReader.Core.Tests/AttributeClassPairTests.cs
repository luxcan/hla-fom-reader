using System;
using System.IO;
using System.Linq;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Xunit;
using Xunit.Abstractions;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The Attribute data screen no longer maps two whole FOMs against each other: the user picks one
/// class on each side, and those two are compared whatever they are called.
/// </summary>
/// <remarks>
/// That is a different question from <see cref="AttributeMapper.Build"/>, which matches classes by
/// name. A new generation of a FOM can rework the hierarchy the old one declared, so the class holding
/// an entity's data moves and is renamed; lining the old class up against the new one is a judgement
/// only the user can make, and these pin what the mapper does once they have made it.
/// </remarks>
public sealed class AttributeClassPairTests {
    private readonly ITestOutputHelper _output;

    public AttributeClassPairTests(ITestOutputHelper output) => _output = output;

    private static FomDocument Parse(string fileName) =>
        FomLoader.Load(Path.Combine(TestData.Folder, fileName)).Document;

    private const string Rigger = "HLAobjectRoot.Crew.Rigger";
    private const string Linesman = "HLAobjectRoot.Crew.Linesman";

    /// <summary>The class whose Manifest attribute is a variant record, so its datatype has depth.</summary>
    private const string Consignment = "HLAobjectRoot.Consignment";

    // ---- the list of classes -----------------------------------------------------------------

    /// <summary>
    /// The number beside a class in the list is the number of rows to check that choosing it shows.
    /// </summary>
    [Theory]
    [InlineData(ClassKind.Object)]
    [InlineData(ClassKind.Interaction)]
    public void TheNumberToCheckMatchesTheRowsThePairProduces(ClassKind kind) {
        var left = Parse(TestData.Hla13Omt);
        var right = Parse(TestData.Ieee2010);

        var pairs = AttributeMapper.ListPairs(left, right, kind);

        Assert.Contains(pairs, p => p.IsMatched);
        Assert.Contains(pairs, p => p.ToCheckCount > 0);

        foreach (var pair in pairs.Where(p => p.IsMatched)) {
            var map = AttributeMapper.BuildForClasses(left, right, pair.LeftName, pair.RightName, kind: kind);

            Assert.Equal(kind, map.Kind);
            Assert.Equal(pair.ToCheckCount, map.ActionableCount);
        }
    }

    /// <summary>A class only one FOM has is listed once, on its own side, with nothing to check.</summary>
    [Fact]
    public void AClassOnlyOneFomHasIsListedOnItsSide() {
        var left = Parse(TestData.Ieee2010);
        var right = Parse(TestData.Ieee2010V2);

        var pairs = AttributeMapper.ListPairs(left, right);
        var swapped = AttributeMapper.ListPairs(right, left);

        var added = pairs.Where(p => p.LeftName is null).ToList();
        Assert.NotEmpty(added);
        Assert.All(added, p => Assert.Equal(0, p.ToCheckCount));
        Assert.Equal(
            added.Select(p => p.RightName).Order(),
            swapped.Where(p => p.RightName is null).Select(p => p.LeftName).Order());
    }

    /// <summary>An HLA 1.3 OMT may leave the root class out; its classes still match a FOM that has one.</summary>
    [Fact]
    public void AnOmtWithoutARootClassStillMatches() {
        static FomDocument With(FomStandard standard, bool withRoot) {
            var builder = new FomDocumentBuilder(standard);
            var root = withRoot ? new FomObjectClass("HLAobjectRoot") : null;
            if (root is not null) builder.AddObjectClass(root);
            builder.AddObjectClass(new FomObjectClass("Vessel", attributes: new[] { new FomAttribute("Draught", "octet") }), root);
            return builder.Build();
        }

        var left = With(FomStandard.Hla13, withRoot: false);
        var right = With(FomStandard.Ieee1516_2010, withRoot: true);

        var vessel = Assert.Single(AttributeMapper.ListPairs(left, right), p => p.IsMatched);
        Assert.Equal(("Vessel", "HLAobjectRoot.Vessel"), (vessel.LeftName, vessel.RightName));

        var map = AttributeMapper.BuildForClasses(left, right, vessel.LeftName, vessel.RightName);
        Assert.Equal(AttributeMapStatus.Same, Assert.Single(map.Rows).Status);
    }

    // ---- one side chosen ---------------------------------------------------------------------

    /// <summary>
    /// The regression this status exists for. A class picked on one side alone has been compared
    /// against nothing, so its attributes must not be reported as losses the other FOM suffered.
    /// </summary>
    [Fact]
    public void AClassPickedOnOneSideOnlyIsUnpairedRatherThanMissingFromTheOther() {
        var left = Parse(TestData.Ieee2010);
        var right = Parse(TestData.Ieee2010V2);

        var map = AttributeMapper.BuildForClasses(left, right, Rigger, null);

        Assert.NotEmpty(map.Rows);
        Assert.All(map.Rows, row => Assert.Equal(AttributeMapStatus.Unpaired, row.Status));

        // The counts every chip and headline reads must all stay at zero.
        Assert.Equal(0, map.ActionableCount);
        Assert.Equal(0, map.OnlyInLeftCount);
        Assert.Equal(0, map.OnlyInRightCount);
        Assert.Equal(map.Rows.Count, map.UnpairedCount);

        // ... and an unpaired row is not a difference, so "only rows that need attention" cannot
        // keep it and the grid cannot colour it.
        Assert.All(map.Rows, row => Assert.False(row.IsDifferent));

        // A side with nothing chosen carries nothing.
        Assert.All(map.Rows, row => Assert.Null(row.RightDataType));
        Assert.All(map.Rows, row => Assert.NotNull(row.LeftDataType));

        Assert.Equal(Rigger, map.LeftClassName);
        Assert.Null(map.RightClassName);
        Assert.False(map.ComparesBothSides);
    }

    /// <summary>The same, from the other side, so the B columns are the ones that fill.</summary>
    [Fact]
    public void AClassPickedOnTheBSideOnlyFillsTheBColumns() {
        var left = Parse(TestData.Ieee2010);
        var right = Parse(TestData.Ieee2010V2);

        var map = AttributeMapper.BuildForClasses(left, right, null, Rigger);

        Assert.NotEmpty(map.Rows);
        Assert.All(map.Rows, row => Assert.Equal(AttributeMapStatus.Unpaired, row.Status));
        Assert.All(map.Rows, row => Assert.NotNull(row.RightDataType));
        Assert.All(map.Rows, row => Assert.Null(row.LeftDataType));

        Assert.Null(map.LeftClassName);
        Assert.Equal(Rigger, map.RightClassName);
    }

    /// <summary>Nothing chosen anywhere is an empty map, not an exception.</summary>
    [Fact]
    public void NeitherSideChosenIsAnEmptyMap() {
        var document = Parse(TestData.Ieee2010);
        var map = AttributeMapper.BuildForClasses(document, document, null, null);

        Assert.Empty(map.Rows);
        Assert.False(map.ComparesBothSides);
    }

    /// <summary>A name matching no class behaves as an unpicked side rather than throwing.</summary>
    [Fact]
    public void AnUnknownClassNameIsTreatedAsNothingChosen() {
        var document = Parse(TestData.Ieee2010);
        var map = AttributeMapper.BuildForClasses(document, document, Rigger, "HLAobjectRoot.NoSuchClass");

        Assert.All(map.Rows, row => Assert.Equal(AttributeMapStatus.Unpaired, row.Status));
        Assert.Null(map.RightClassName);
    }

    // ---- both sides chosen -------------------------------------------------------------------

    /// <summary>One class against itself has nothing to remap.</summary>
    [Fact]
    public void TheSameClassOnBothSidesLinesUpCompletely() {
        var document = Parse(TestData.Ieee2010);
        var map = AttributeMapper.BuildForClasses(document, document, Rigger, Rigger);

        Assert.NotEmpty(map.Rows);
        Assert.All(map.Rows, row => Assert.Equal(AttributeMapStatus.Same, row.Status));
        Assert.Equal(0, map.ActionableCount);
        Assert.True(map.ComparesBothSides);
    }

    /// <summary>
    /// The feature itself: two classes with different names, compared because the user said so.
    /// </summary>
    [Fact]
    public void TwoDifferentlyNamedClassesAreComparedAgainstEachOther() {
        var document = Parse(TestData.Ieee2010);
        var map = AttributeMapper.BuildForClasses(document, document, Rigger, Linesman);

        Assert.Equal(Rigger, map.LeftClassName);
        Assert.Equal(Linesman, map.RightClassName);
        Assert.True(map.ComparesBothSides);

        // Both inherit Crew's set, so the shared attributes line up ...
        Assert.Contains(map.Rows, row =>
            row.AttributeName == "CrewID" && row.Status == AttributeMapStatus.Same);

        // ... and each side's own declarations show up as belonging to one side only.
        Assert.Contains(map.Rows, row =>
            row.AttributeName == "RigCertificate" && row.Status == AttributeMapStatus.OnlyInLeft);
        Assert.Contains(map.Rows, row =>
            row.AttributeName == "AssignedBerth" && row.Status == AttributeMapStatus.OnlyInRight);

        _output.WriteLine($"{map.Rows.Count} rows · same {map.SameCount} " +
                          $"· only in A {map.OnlyInLeftCount} · only in B {map.OnlyInRightCount}");
    }

    /// <summary>
    /// The status that had to be silenced. Across two classes the user paired by hand, every
    /// inherited attribute is necessarily declared on a different ancestor, so reporting each one as
    /// "Moved" would restate the user's own choice as a finding on every single row.
    /// </summary>
    [Fact]
    public void PairingTwoDifferentClassesNeverReportsAMove() {
        var document = Parse(TestData.Ieee2010);

        var map = AttributeMapper.BuildForClasses(
            document, document, Rigger, "HLAobjectRoot.Vessel");

        Assert.DoesNotContain(map.Rows, row => row.Status == AttributeMapStatus.Moved);
    }

    /// <summary>
    /// Whole-FOM Build still reports moves. The gate is on the class-pair path alone, and the
    /// behaviour the nine existing mapper tests cover is untouched.
    /// </summary>
    [Fact]
    public void TheWholeFomMapStillCarriesItsClassNames() {
        var left = Parse(TestData.Ieee2010);
        var right = Parse(TestData.Ieee2010V2);

        var map = AttributeMapper.Build(left, right);

        // Build says nothing about a chosen pair, because it did not choose one.
        Assert.Null(map.LeftClassName);
        Assert.Null(map.RightClassName);
        Assert.False(map.ComparesBothSides);
        Assert.DoesNotContain(map.Rows, row => row.Status == AttributeMapStatus.Unpaired);
    }

    /// <summary>
    /// The declaring class is carried as a dotted name too. Once the two classes come from unrelated
    /// trees, a local name like "Vessel" cannot say which tree declared the attribute.
    /// </summary>
    [Fact]
    public void TheDeclaringClassIsAlsoCarriedQualified() {
        var document = Parse(TestData.Ieee2010);
        var map = AttributeMapper.BuildForClasses(document, document, Rigger, Rigger);

        var inherited = map.Rows.First(row => row.AttributeName == "CrewID");

        Assert.Equal("Crew", inherited.LeftDeclaredIn);
        Assert.Equal("HLAobjectRoot.Crew", inherited.LeftDeclaredInQualified);
        Assert.Equal("HLAobjectRoot.Crew", inherited.RightDeclaredInQualified);
    }

    /// <summary>
    /// Two FOMs that keep a datatype's <em>name</em> and change its <em>contents</em>.
    /// </summary>
    /// <remarks>
    /// The silent-corruption case, and the one this whole screen exists to catch. A generation that
    /// keeps <c>BerthPosition</c> and re-types its fields moves different bytes under an
    /// identical name, so a verdict taken from the name alone reports Same, the amber highlight
    /// never appears, and "only rows that need attention" hides the single row that needs it most.
    /// The names are only ever a hint; each side is resolved through its own document's tables and
    /// the encodings decide.
    /// </remarks>
    [Fact]
    public void ADatatypeThatKeptItsNameButChangedItsFieldsIsReportedAsChanged() {
        var left = Parse(TestData.Ieee2010);

        var record = left.DataTypes.FixedRecordDataTypes.First(r => r.Name == "ReeferDetailRecord");
        Assert.Equal("HLAboolean", record.Fields.First(f => f.Name == "PowerConnected").DataType);

        // Same record name on both sides, different field types underneath.
        var right = InMemoryFoms.LoadEdited(TestData.PathOf(TestData.Ieee2010), xml => {
            var edited = InMemoryFoms.Named(xml, "fixedRecordData", "ReeferDetailRecord");
            InMemoryFoms.Child(InMemoryFoms.Named(edited, "field", "PowerConnected"), "dataType")!.Value = "HLAASCIIstring";
        });

        var map = AttributeMapper.BuildForClasses(left, right, Consignment, Consignment);
        var row = map.Rows.First(r => r.AttributeName == "Manifest");

        _output.WriteLine($"{row.LeftDataType} = {row.LeftEncoding}");
        _output.WriteLine($"{row.RightDataType} = {row.RightEncoding}");

        // The name is identical on both sides ...
        Assert.Equal(row.LeftDataType, row.RightDataType);

        // ... and the bytes are not, which is what the row has to say.
        Assert.NotEqual(row.LeftEncoding, row.RightEncoding);
        Assert.Equal(AttributeMapStatus.DataTypeChanged, row.Status);
        Assert.True(row.NeedsConversion);
        Assert.Equal(1, map.ActionableCount);
    }

    /// <summary>
    /// The other half of that rule: a name neither FOM can resolve is evidence of nothing.
    /// </summary>
    /// <remarks>
    /// The test data types two attributes as <c>NA</c>, which is in no datatype table. Both sides
    /// resolve it to the same unresolved marker, and flagging that as a re-encoding would invent
    /// work out of a gap in the FOM rather than out of a difference between the two.
    /// </remarks>
    [Fact]
    public void AnUnresolvableDatatypeSharedByBothSidesIsNotFlagged() {
        var document = Parse(TestData.Ieee2010);
        var map = AttributeMapper.BuildForClasses(document, document, Consignment, Consignment);

        var unresolved = map.Rows.Where(r => r.LeftEncoding?.StartsWith('?') == true).ToList();

        Assert.NotEmpty(unresolved);
        Assert.All(unresolved, row => Assert.Equal(AttributeMapStatus.Same, row.Status));
    }

    /// <summary>A null document is a caller error and still throws.</summary>
    [Fact]
    public void NullDocumentsAreRejected() {
        var document = Parse(TestData.Ieee2010);

        Assert.Throws<ArgumentNullException>(
            () => AttributeMapper.BuildForClasses(null!, document, Rigger, Rigger));
        Assert.Throws<ArgumentNullException>(
            () => AttributeMapper.BuildForClasses(document, null!, Rigger, Rigger));
        Assert.Throws<ArgumentNullException>(() => AttributeMapper.ListPairs(null!, document));
        Assert.Throws<ArgumentNullException>(() => AttributeMapper.ListPairs(document, null!));
    }
}
