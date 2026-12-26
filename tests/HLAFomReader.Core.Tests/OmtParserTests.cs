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
/// HLA 1.3 OMT documents (.omt / .omd). Unlike a FED, an OMT carries the attribute table — so a 1.3
/// entry read from one has real datatypes, sharing and descriptions, and compares meaningfully
/// against a 1516 FOM.
/// </summary>
public sealed class OmtParserTests {
    private readonly ITestOutputHelper _output;

    public OmtParserTests(ITestOutputHelper output) => _output = output;

    private static FomDocument ParseSample(string fileName) =>
        FomLoader.Load(Path.Combine(TestData.Folder, fileName)).Document;

    [Fact]
    public void ComparingTheOmtAgainstAnEvolvedFomActuallyComparesDatatypes() {
        var omt = ParseSample(TestData.Hla13Omt);
        var evolved = ParseSample(TestData.Ieee2010);

        var result = new FomComparer().Compare(omt, evolved);

        var dataTypeRows = result.Root.DescendantsAndSelf()
            .SelectMany(n => n.Properties)
            .Where(p => p.Property.Equals("DataType", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(dataTypeRows);

        // Against a FED every DataType row is a format gap; against an OMT they carry real values
        // on both sides and are compared for real.
        Assert.Contains(dataTypeRows, p => p.Reason is null
                                        && !string.IsNullOrWhiteSpace(p.LeftValue)
                                        && !string.IsNullOrWhiteSpace(p.RightValue));

        _output.WriteLine($"+{result.AddedCount} -{result.RemovedCount} ~{result.ModifiedCount}");
        _output.WriteLine($"format gaps: {result.FormatGapPropertyCount}, authored: {result.AuthoredPropertyDifferenceCount}");
    }

    [Fact]
    public void AFedComparedWithItsOwnOmtReportsTheOmtOnlyInformationAsDifferences() {
        var fed = ParseSample(TestData.Hla13Fed);
        var omt = ParseSample(TestData.Hla13Omt);

        var result = new FomComparer().Compare(fed, omt);

        // Same standard on both sides, so nothing here is a cross-standard format gap...
        Assert.Equal(0, result.FormatGapPropertyCount);

        // ...but the OMT genuinely knows things the FED does not, and that is a real difference.
        Assert.False(result.AreIdentical);
        Assert.Contains(
            result.Root.DescendantsAndSelf().SelectMany(n => n.Properties),
            p => p.IsDifferent && p.Property.Equals("DataType", StringComparison.Ordinal));
    }

    /// <summary>
    /// An OMT with an unterminated string in its header — (POCOrgName "Kestrel Bay Port Authority) —
    /// which destroys the parenthesis balance for the rest of the file. Recovery must still yield
    /// the model.
    /// </summary>
    /// <remarks>
    /// The file is made up (<c>tests/TestData/broken</c>) but reproduces the defect as some tools
    /// write it: the missing quote sits before every class, so nothing after it parses as written.
    /// </remarks>
    [Fact]
    public void AnOmtWithAnUnterminatedStringStillYieldsItsClasses() {
        var document = ParseSample(Path.Combine("broken", "Harbour-1.3-unterminated.omt"));

        foreach (var diagnostic in document.Diagnostics.Take(12))
            _output.WriteLine(diagnostic.ToString());

        // Every class, attribute, interaction and parameter in the file comes back.
        Assert.Equal(5, document.AllObjectClasses().Count);
        Assert.Equal(6, document.AttributeCount);
        Assert.Equal(4, document.AllInteractionClasses().Count);
        Assert.Equal(3, document.ParameterCount);

        // The damage should be reported rather than silently swallowed.
        Assert.Contains(document.Diagnostics, d =>
            d.Severity >= DiagnosticSeverity.Warning
            && d.Message.Contains("(POCOrgName", StringComparison.Ordinal));

        // Known content from after the break, proving the recovery kept real data.
        Assert.Contains(document.AllObjectClasses(), c => c.Name == "Vessel");
        Assert.Contains(document.AllObjectClasses(), c => c.Name == "GantryCrane");
    }

    // ---- real files, optional ----------------------------------------------------------------
    //
    // None is in the repository. Point HLAFOMREADER_REAL_FOMS at a folder to run this.

    /// <summary>
    /// Every real OMT document in that folder parses into a substantial model.
    /// </summary>
    /// <remarks>
    /// One test over all of them rather than a theory row each: the set is discovered at run time
    /// and may be empty, and a theory with no rows is an error rather than a skip.
    /// </remarks>
    [Fact]
    public void RealOmtFilesParseIntoSubstantialModels() {
        var files = RealFomFiles.WithExtensions(".omt", ".omd");
        if (files.Count == 0) {
            _output.WriteLine(RealFomFiles.NotConfigured);
            return;
        }

        foreach (var path in files) {
            var document = FomLoader.Load(path).Document;

            _output.WriteLine($"{Path.GetFileName(path)}: {document.AllObjectClasses().Count} classes, " +
                              $"{document.AttributeCount} attributes, {document.AllInteractionClasses().Count} interactions, " +
                              $"{document.ParameterCount} parameters, {document.DataTypes.AllDataTypes().Count} datatypes");

            foreach (var diagnostic in document.Diagnostics.Take(10))
                _output.WriteLine("  " + diagnostic);

            Assert.Equal(FomStandard.Hla13, document.Standard);

            // A real FOM is large; anything much smaller means the parse
            // collapsed. The file name goes in the message because the failure has to say which.
            var which = Path.GetFileName(path);
            Assert.True(document.AllObjectClasses().Count >= 35, $"{which}: only {document.AllObjectClasses().Count} classes");
            Assert.True(document.AttributeCount >= 200, $"{which}: only {document.AttributeCount} attributes");
            Assert.True(document.AllInteractionClasses().Count >= 30, $"{which}: only {document.AllInteractionClasses().Count} interactions");
            Assert.True(document.ParameterCount >= 150, $"{which}: only {document.ParameterCount} parameters");
            Assert.True(document.DataTypes.AllDataTypes().Count >= 100, $"{which}: only {document.DataTypes.AllDataTypes().Count} datatypes");

            // Datatypes are the reason we read OMT at all.
            Assert.All(document.AllObjectClasses().SelectMany(c => c.Attributes),
                a => Assert.False(string.IsNullOrWhiteSpace(a.DataType)));

            // The class tree must actually be a tree, not a flat pile.
            Assert.Contains(document.AllObjectClasses(), c => c.Children.Count > 0);
            Assert.Contains(document.AllObjectClasses(), c => c.QualifiedName.Contains('.', StringComparison.Ordinal));
        }
    }
}
