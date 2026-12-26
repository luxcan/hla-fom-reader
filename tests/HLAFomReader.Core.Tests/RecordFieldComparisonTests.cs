using System.Linq;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The HLA 1.3 value description of a record field: cardinality, units, resolution, accuracy and
/// accuracy condition, which the OMT complex datatype table states per field.
/// </summary>
/// <remarks>
/// The library keeps these as properties of their own rather than folding them into the field's
/// semantics, so the comparer has to compare them itself or a change to one goes unreported.
/// </remarks>
public sealed class RecordFieldComparisonTests {
    /// <summary>An HLA 1.3 document whose only content is one record with one field in <paramref name="units"/>.</summary>
    private static FomDocument Hla13Record(string units) {
        var field = new RecordField("Altitude", "float", cardinality: "1", units: units,
            resolution: "0.1", accuracy: "perfect", accuracyCondition: "always");

        var builder = new FomDocumentBuilder(FomStandard.Hla13);
        builder.AddDataType(new FixedRecordDataType("Position", encoding: null, include: null, fields: new[] { field }));
        return builder.Build();
    }

    private static ComparisonResult Compare(FomDocument left, FomDocument right) =>
        new FomComparer().Compare(left, right, new ComparisonOptions { Depth = ComparisonDepth.Full });

    [Fact]
    public void AFieldWhoseUnitsChangedIsOneDifference() {
        var result = Compare(Hla13Record("m"), Hla13Record("ft"));

        Assert.Equal(1, result.TotalDifferences);

        var changed = Assert.Single(result.Root.DescendantsAndSelf().SelectMany(n => n.Properties), p => p.IsDifferent);
        Assert.Equal("Units", changed.Property);
        Assert.Equal("m", changed.LeftValue);
        Assert.Equal("ft", changed.RightValue);

        // Within one standard the field can state its units on both sides, so this is authored.
        Assert.Null(changed.Reason);
    }

    [Fact]
    public void FieldsWithTheSameValueDescriptionAreIdentical() {
        var result = Compare(Hla13Record("m"), Hla13Record("m"));

        Assert.True(result.AreIdentical);
    }
}
