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
/// An HLA 1.3 federation is described by two files and neither is complete: the <c>.fed</c> the RTI
/// loads has the structure but no types, and the <c>.omt</c> has the types but is never loaded.
/// Merging them is the only way to get a whole 1.3 model.
/// </summary>
public sealed class FomMergerTests {
    private readonly ITestOutputHelper _output;

    public FomMergerTests(ITestOutputHelper output) => _output = output;

    private const string UnmatchedCode = FomDiagnosticCodes.PairMismatch;

    private const string MergeSummaryCode = FomDiagnosticCodes.PairMerged;

    private const string Fed = TestData.Hla13Fed;
    private const string Omt = TestData.Hla13Omt;

    private static FomDocument Parse(string fileName) =>
        FomLoader.Load(Path.Combine(TestData.Folder, fileName)).Document;

    private static FomLoadResult MergeSamples() =>
        FomLoader.Load(Path.Combine(TestData.Folder, Fed), Path.Combine(TestData.Folder, Omt));

    [Fact]
    public void TheMergedDocumentKeepsTheFedStructure() {
        var fed = Parse(Fed);
        var merged = MergeSamples().Document;

        Assert.Equal(FomStandard.Hla13, merged.Standard);
        Assert.Equal(fed.AllObjectClasses().Count, merged.AllObjectClasses().Count);
        Assert.Equal(fed.AttributeCount, merged.AttributeCount);
        Assert.Equal(fed.AllInteractionClasses().Count, merged.AllInteractionClasses().Count);
        Assert.Equal(fed.ParameterCount, merged.ParameterCount);

        // The FED root survives, complete with its routing spaces.
        Assert.Contains(merged.AllObjectClasses(), c => c.Name == "ObjectRoot");
        Assert.NotEmpty(merged.RoutingSpaces);
    }

    [Fact]
    public void TheMergedDocumentGainsTheDatatypesTheFedLacked() {
        var fed = Parse(Fed);
        var result = MergeSamples();

        Assert.True(fed.DataTypes.IsEmpty, "a FED has no datatypes to begin with");
        Assert.False(result.Document.DataTypes.IsEmpty, "the merge should have brought the OMT's");

        Assert.NotEmpty(result.Document.DataTypes.FixedRecordDataTypes);
        Assert.NotEmpty(result.Document.DataTypes.EnumeratedDataTypes);
        Assert.Contains(result.Document.AllObjectClasses().SelectMany(c => c.Attributes), a => a.DataType is not null);

        var summary = Assert.Single(result.Diagnostics, d => d.Code == MergeSummaryCode);
        _output.WriteLine(summary.Message);
    }

    [Fact]
    public void EveryAttributeThatTheOmtDescribesEndsUpTyped() {
        var merged = MergeSamples().Document;

        var attributes = merged.AllObjectClasses()
            .SelectMany(c => c.Attributes)
            // The FED root's privilegeToDelete has no OMT counterpart by design.
            .Where(a => !a.Name.Contains("privilegeToDelete", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(attributes);
        Assert.All(attributes, a => Assert.False(string.IsNullOrWhiteSpace(a.DataType),
            $"{a.QualifiedName} was not typed by the merge"));
    }

    /// <summary>
    /// The FED is what the RTI actually loads, so where the two files disagree the FED must win.
    /// </summary>
    [Fact]
    public void TheFedWinsOnTransportationAndOrder() {
        var fed = Parse(Fed);
        var merged = MergeSamples().Document;

        foreach (var fedAttribute in fed.AllObjectClasses().SelectMany(c => c.Attributes)
                     .Where(a => a.Transportation is not null)) {
            var mergedAttribute = merged.AllObjectClasses()
                .SelectMany(c => c.Attributes)
                .Single(a => a.QualifiedName == fedAttribute.QualifiedName);

            Assert.Equal(fedAttribute.Transportation, mergedAttribute.Transportation);
            Assert.Equal(fedAttribute.Order, mergedAttribute.Order);
            Assert.Equal(fedAttribute.RoutingSpace, mergedAttribute.RoutingSpace);
        }
    }

    [Fact]
    public void TheMergedPairIsRicherThanEitherFileAlone() {
        var fed = Parse(Fed);
        var omt = Parse(Omt);
        var merged = MergeSamples().Document;

        var comparer = new FomComparer();
        var options = new ComparisonOptions { Depth = ComparisonDepth.Full };

        // Against the FED, the merge adds the whole datatype world.
        Assert.False(comparer.Compare(fed, merged, options).AreIdentical);

        // Against the OMT, the merge adds the FED's routing spaces and transport/order.
        Assert.False(comparer.Compare(omt, merged, options).AreIdentical);

        Assert.True(merged.DataTypes.AllDataTypes().Count == omt.DataTypes.AllDataTypes().Count);
        Assert.True(merged.RoutingSpaces.Count == fed.RoutingSpaces.Count);
    }

    [Fact]
    public void AMatchedPairReportsNoStructuralMismatches() {
        var result = MergeSamples();
        var unmatched = result.Diagnostics.Where(d => d.Code == UnmatchedCode).ToList();

        foreach (var diagnostic in unmatched)
            _output.WriteLine($"only in {Path.GetFileName(diagnostic.SourceFile)}: {diagnostic.Subject}");

        // The two sample files describe the same federation, so nothing should be left over —
        // and the OMT side especially, because that would mean the pair had drifted apart.
        Assert.DoesNotContain(unmatched, d => string.Equals(Path.GetFileName(d.SourceFile), Omt, StringComparison.OrdinalIgnoreCase));
    }
}
