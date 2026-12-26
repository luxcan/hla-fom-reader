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
/// The attribute data map answers one question: what data does each class carry, and how is it typed
/// on each side? It works on the EFFECTIVE attribute set, because HLA classes inherit everything
/// their ancestors declare — a subclass that declares nothing still publishes the inherited set.
/// </summary>
public sealed class AttributeMapperTests {
    private readonly ITestOutputHelper _output;

    public AttributeMapperTests(ITestOutputHelper output) => _output = output;

    private static FomDocument Parse(string fileName) =>
        FomLoader.Load(Path.Combine(TestData.Folder, fileName)).Document;

    [Fact]
    public void AnIdenticalPairHasNothingToRemap() {
        var map = AttributeMapper.Build(
            Parse(TestData.Ieee2010),
            Parse(TestData.Ieee2010));

        Assert.NotEmpty(map.Rows);
        Assert.Equal(0, map.ActionableCount);
        Assert.All(map.Rows, r => Assert.Equal(AttributeMapStatus.Same, r.Status));
    }

    /// <summary>
    /// The crux. A subclass that declares nothing still carries everything its ancestors declare, so
    /// the map must list the inherited attributes against it.
    /// </summary>
    [Fact]
    public void InheritedAttributesAreMappedAgainstTheSubclass() {
        var map = AttributeMapper.Build(
            Parse(TestData.Ieee2010),
            Parse(TestData.Ieee2010));

        // Rigger declares its own attributes but also inherits Crew's and HLAobjectRoot's.
        var riggerRows = map.Rows.Where(r => r.ClassName.EndsWith("Rigger", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(riggerRows);
        Assert.Contains(riggerRows, r => r.AttributeName == "CrewID");            // from Crew
        Assert.Contains(riggerRows, r => r.LeftDeclaredIn == "Crew");
        Assert.Contains(riggerRows, r => r.AttributeName.Contains("privilegeToDelete", StringComparison.OrdinalIgnoreCase));

        foreach (var row in riggerRows)
            _output.WriteLine($"{row.AttributeName,-24} declared in {row.LeftDeclaredIn,-16} {row.LeftDataType}");
    }

    [Fact]
    public void ADatatypeChangeIsTheRowThatMeansWork() {
        var map = AttributeMapper.Build(
            Parse(TestData.Ieee2010),
            Parse(TestData.Ieee2010V2));

        foreach (var row in map.Rows.Where(r => r.IsDifferent))
            _output.WriteLine($"{row.Status,-16} {row.QualifiedName,-46} {row.LeftDataType} -> {row.RightDataType}");

        // v2 retypes Vessel.PassengerCount from HLAinteger16BE to HLAinteger32BE.
        var passengerCount = map.Rows.Where(r => r.AttributeName == "PassengerCount").ToList();
        Assert.NotEmpty(passengerCount);
        Assert.All(passengerCount, r => Assert.Equal(AttributeMapStatus.DataTypeChanged, r.Status));
        Assert.All(passengerCount, r => Assert.NotEqual(r.LeftDataType, r.RightDataType));

        // v2 adds Vessel.VisitCount and removes Rigger.YearsAtSea.
        Assert.Contains(map.Rows, r => r.AttributeName == "VisitCount" && r.Status == AttributeMapStatus.OnlyInRight);
        Assert.Contains(map.Rows, r => r.AttributeName == "YearsAtSea" && r.Status == AttributeMapStatus.OnlyInLeft);
    }

    [Fact]
    public void AWholeClassAppearingContributesItsAttributes() {
        var map = AttributeMapper.Build(
            Parse(TestData.Ieee2010),
            Parse(TestData.Ieee2010V2));

        // v2 adds the Foreman class; a remap has to account for every attribute it brings.
        var foreman = map.Rows.Where(r => r.ClassName.Contains("Foreman", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(foreman);
        Assert.Contains(foreman, r => r.AttributeName == "GangsSupervised");
        Assert.Contains(foreman, r => r.Status == AttributeMapStatus.OnlyInRight);
    }

    /// <summary>
    /// A FED has no datatypes at all. Reporting every attribute as "datatype changed" against a 1516
    /// FOM would be untrue, and so would reporting it as the same: the layouts cannot be confirmed.
    /// </summary>
    [Fact]
    public void AFedWithNoDatatypesCannotBeConfirmed() {
        var map = AttributeMapper.Build(
            Parse(TestData.Hla13Fed),
            Parse(TestData.Ieee2010));

        _output.WriteLine(string.Join("\n", map.Advisories));
        _output.WriteLine($"same={map.SameCount} changed={map.DataTypeChangedCount} " +
                          $"onlyA={map.OnlyInLeftCount} onlyB={map.OnlyInRightCount}");

        Assert.NotEmpty(map.Advisories);

        Assert.Equal(0, map.DataTypeChangedCount);
        Assert.True(map.UnconfirmedCount > 0);
        Assert.All(map.Rows.Where(r => r.Status == AttributeMapStatus.Unconfirmed), r => Assert.NotNull(r.Note));
    }

    /// <summary>
    /// With the OMT merged in, both sides have real types — and this is the comparison that is
    /// actually worth acting on.
    /// </summary>
    [Fact]
    public void MergingTheOmtMakesTheDatatypeColumnMeaningful() {
        var merged = FomLoader.Load(
            TestData.PathOf(TestData.Hla13Fed), TestData.PathOf(TestData.Hla13Omt)).Document;

        var map = AttributeMapper.Build(merged, Parse(TestData.Ieee2010));

        var typedBothSides = map.Rows.Count(r =>
            !string.IsNullOrWhiteSpace(r.LeftDataType) && !string.IsNullOrWhiteSpace(r.RightDataType));

        _output.WriteLine($"rows typed on both sides: {typedBothSides} of {map.Rows.Count}");
        Assert.True(typedBothSides > 0, "the merged 1.3 side should carry datatypes");
    }

    [Fact]
    public void RowsAreGroupedByClassSoTheOutputReadsAsAWorksheet() {
        var map = AttributeMapper.Build(
            Parse(TestData.Ieee2010),
            Parse(TestData.Ieee2010V2));

        // Every row for a given class must be contiguous — this is read top to bottom by a human.
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        string? previous = null;

        foreach (var row in map.Rows) {
            if (row.ClassName == previous) continue;

            Assert.True(seen.Add(row.ClassName),
                $"rows for {row.ClassName} are split into more than one block");
            previous = row.ClassName;
        }
    }

    /// <summary>
    /// An attribute that changes which class declares it is still available on the subclass through
    /// inheritance, so there is nothing to convert — but it is worth saying. Verified with a
    /// synthetic move because a real migration between FOM generations may relocate none: every
    /// attribute present on both sides can keep its declaring class.
    /// </summary>
    [Fact]
    public void RelocatingAnAttributeUpOrDownTheHierarchyReportsAsMoved() {
        var left = Parse(TestData.Ieee2010);

        // Same attribute, same datatype, declared one level further down: after Rigger's own
        // attributes, where a class lists what it declares.
        var right = InMemoryFoms.LoadEdited(TestData.PathOf(TestData.Ieee2010), xml => {
            var crew = InMemoryFoms.Named(xml, "objectClass", "Crew");
            var rigger = InMemoryFoms.Named(crew, "objectClass", "Rigger");
            var shiftHours = InMemoryFoms.Named(crew, "attribute", "ShiftHours");

            shiftHours.Remove();

            var lastOwn = rigger.Elements().LastOrDefault(e => e.Name.LocalName == "attribute");
            if (lastOwn is not null) lastOwn.AddAfterSelf(shiftHours);
            else rigger.Elements().First(e => e.Name.LocalName == "name").AddAfterSelf(shiftHours);
        });

        var map = AttributeMapper.Build(left, right);

        var riggerRow = map.Rows.Single(r =>
            r.ClassName.EndsWith("Rigger", StringComparison.Ordinal) && r.AttributeName == "ShiftHours");

        Assert.Equal(AttributeMapStatus.Moved, riggerRow.Status);
        Assert.Equal("Crew", riggerRow.LeftDeclaredIn);
        Assert.Equal("Rigger", riggerRow.RightDeclaredIn);
        Assert.Equal(riggerRow.LeftDataType, riggerRow.RightDataType);

        // Crew itself loses it outright — that side really is a removal.
        var crewRow = map.Rows.Single(r =>
            r.ClassName.EndsWith("Crew", StringComparison.Ordinal) && r.AttributeName == "ShiftHours");
        Assert.Equal(AttributeMapStatus.OnlyInLeft, crewRow.Status);
    }

    [Fact]
    public void TheMapNamesBothSides() {
        var map = AttributeMapper.Build(
            Parse(TestData.Ieee2010),
            Parse(TestData.Ieee2010V2));

        Assert.False(string.IsNullOrWhiteSpace(map.LeftLabel));
        Assert.False(string.IsNullOrWhiteSpace(map.RightLabel));
    }
}
