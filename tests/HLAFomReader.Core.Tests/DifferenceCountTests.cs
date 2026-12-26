using System;
using System.IO;
using System.Linq;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// tests/TestData/README.md documents exactly twelve authored changes between v1 and v2 of the
/// made-up harbour model. Expanded to leaf elements that is eight additions, two removals and six
/// modifications. These tests pin those numbers so a regression in matching or in the rollup shows
/// up immediately.
/// </summary>
public sealed class DifferenceCountTests {
    /// <summary>
    /// These tests pin exhaustive counts, so they ask for <see cref="ComparisonDepth.Full"/>
    /// explicitly rather than riding on the default — which is deliberately shallower.
    /// </summary>
    private static ComparisonResult CompareSamples(string left, string right, ComparisonOptions? options = null) {
        options ??= new ComparisonOptions();
        options.Depth = ComparisonDepth.Full;

        return new FomComparer().Compare(
            FomLoader.Load(Path.Combine(TestData.Folder, left)).Document,
            FomLoader.Load(Path.Combine(TestData.Folder, right)).Document,
            options);
    }

    [Fact]
    public void EvolvedV1VsV2ReportsExactlyTheAuthoredLeafChanges() {
        var result = CompareSamples(TestData.Ieee2010, TestData.Ieee2010V2);

        Assert.Equal(8, result.AddedCount);
        Assert.Equal(2, result.RemovedCount);
        Assert.Equal(6, result.ModifiedCount);
        Assert.Equal(16, result.TotalDifferences);
    }

    [Fact]
    public void ContainersOnThePathToAChangeAreShownButNotCounted() {
        var result = CompareSamples(TestData.Ieee2010, TestData.Ieee2010V2);

        // Crew itself is untouched; only its subclasses changed (and Foreman joined them).
        var crew = result.Root.DescendantsAndSelf()
            .Single(n => n.Path == "objects/HLAobjectRoot.Crew");

        Assert.Equal(DiffKind.Modified, crew.Kind);   // visible in the tree
        Assert.False(crew.HasOwnChange);              // but not itself a difference
        Assert.DoesNotContain(crew.Properties, p => p.IsDifferent);

        // The attribute that really changed does carry an own change.
        var linesHandled = result.Root.DescendantsAndSelf()
            .Single(n => n.Path == "objects/HLAobjectRoot.Crew.Linesman/LinesHandled");

        Assert.True(linesHandled.HasOwnChange);
        Assert.Contains(linesHandled.Properties,
            p => p.Property.Contains("ransport", StringComparison.Ordinal) && p.IsDifferent);
    }

    [Fact]
    public void EachAuthoredChangeAppearsExactlyOnceInTheDiff() {
        var result = CompareSamples(TestData.Ieee2010, TestData.Ieee2010V2);
        var paths = result.Differences().Select(d => d.Path).ToList();

        Assert.Equal(paths.Count, paths.Distinct().Count());

        Assert.Contains("objects/HLAobjectRoot.Crew.Foreman", paths);
        Assert.Contains("objects/HLAobjectRoot.Vessel/VisitCount", paths);
        Assert.Contains("objects/HLAobjectRoot.Crew.Rigger/YearsAtSea", paths);
        Assert.Contains("interactions/HLAinteractionRoot.PortMessage.TugAssignment", paths);
        Assert.Contains("interactions/HLAinteractionRoot.PortMessage.IncidentReport/Urgency", paths);
        Assert.Contains("switches/conveyProducingFederate", paths);
    }

    [Fact]
    public void SkippingDatatypesRemovesTheDatatypeDifferencesAndNothingElse() {
        var withTypes = CompareSamples(TestData.Ieee2010, TestData.Ieee2010V2);
        var withoutTypes = CompareSamples(TestData.Ieee2010, TestData.Ieee2010V2,
            new ComparisonOptions { IgnoreDataTypes = true });

        // v2 adds one enumerator and changes one array cardinality.
        Assert.Equal(withTypes.AddedCount - 1, withoutTypes.AddedCount);
        Assert.Equal(withTypes.ModifiedCount - 1, withoutTypes.ModifiedCount);
        Assert.Equal(withTypes.RemovedCount, withoutTypes.RemovedCount);
    }

    [Fact]
    public void The1516_2000SampleDiffersFromEvolvedOnlyInTheVersionSpecificTables() {
        var result = CompareSamples(TestData.Ieee2000, TestData.Ieee2010);

        Assert.True(result.IsCrossStandard);

        // The class and interaction trees are the same federation, so nothing there should move.
        var classSections = result.Root.Children
            .Where(c => c.Path is "objects" or "interactions")
            .ToList();

        // Both trees must be there, or the checks below would pass on nothing.
        Assert.Equal(2, classSections.Count);

        Assert.All(classSections, section => {
            Assert.Equal(0, section.AddedCount);
            Assert.Equal(0, section.RemovedCount);
        });
    }
}
