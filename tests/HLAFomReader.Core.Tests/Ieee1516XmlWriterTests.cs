using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HLAFomReader.Core.Comparison;
using HLAFomReader.Core.Serialization;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Xunit;
using Xunit.Abstractions;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The 1516 writer, specified by round trip: what it writes has to read back as the model it was
/// given.
/// </summary>
/// <remarks>
/// Asserting on the XML text would pin the writer's formatting rather than its meaning, and would
/// pass just as happily for a file no other tool could read. Parsing the output back and comparing
/// the two documents with <see cref="FomComparer"/> asks the only question that matters — does this
/// file still say what the model said — and it asks it about every property the comparer knows,
/// which is every property in the OMT.
/// </remarks>
public sealed class Ieee1516XmlWriterTests {
    private readonly ITestOutputHelper _output;

    public Ieee1516XmlWriterTests(ITestOutputHelper output) => _output = output;

    private static FomDocument Parse(string fileName) {
        var document = FomLoader.Load(TestData.PathOf(fileName)).Document;

        // A file that failed to load would round-trip as an empty model and prove nothing.
        Assert.True(document.AttributeCount > 0, $"{fileName} loaded with no attributes");
        return document;
    }

    private static FomDocument Reread(FomDocument document) =>
        InMemoryFoms.Load(Ieee1516XmlWriter.ToXml(document), ".xml");

    [Theory]
    [InlineData(TestData.Ieee2010)]
    [InlineData(TestData.Ieee2010V2)]
    [InlineData(TestData.Ieee2000)]
    public void WhatIsWrittenReadsBackAsTheSameModel(string fileName) {
        var original = Parse(fileName);
        var reread = Reread(original);

        Assert.False(reread.HasErrors, string.Join("; ", reread.Diagnostics.Select(d => d.ToString())));

        // Every OMT property, strictly, with nothing normalised away. Anything the writer drops or
        // spells differently shows up here as a difference.
        var result = new FomComparer().Compare(original, reread, new ComparisonOptions {
            Depth = ComparisonDepth.Full,
            IgnoreNotes = false,
            NormalizeRootNames = false,
            NormalizeTransportAndOrder = false,
            NormalizeWhitespace = false,
        });

        if (!result.AreIdentical) {
            foreach (var node in result.Root.DescendantsAndSelf().Where(n => n.Kind != DiffKind.Unchanged).Take(40)) {
                _output.WriteLine($"{node.Kind} {node.Path}");
                foreach (var property in node.Properties.Where(p => p.IsDifferent))
                    _output.WriteLine($"    {property.Property}: '{property.LeftValue}' vs '{property.RightValue}'");
            }
        }

        Assert.True(result.AreIdentical, $"{result.TotalDifferences} differences survived the round trip");
    }

    /// <summary>
    /// Counts survive too, which is the coarse check a reader would make on the resulting file.
    /// </summary>
    [Fact]
    public void TheWrittenFileHoldsTheSameCountsAsTheModel() {
        var original = Parse(TestData.Ieee2010);
        var reread = Reread(original);

        Assert.Equal(original.AllObjectClasses().Count, reread.AllObjectClasses().Count);
        Assert.Equal(original.AttributeCount, reread.AttributeCount);
        Assert.Equal(original.AllInteractionClasses().Count, reread.AllInteractionClasses().Count);
        Assert.Equal(original.ParameterCount, reread.ParameterCount);
        Assert.Equal(original.DataTypes.AllDataTypes().Count, reread.DataTypes.AllDataTypes().Count);
        Assert.Equal(original.Dimensions.Count, reread.Dimensions.Count);
    }

    /// <summary>The output declares itself as 1516-2010, whatever standard it was read from.</summary>
    /// <remarks>
    /// Not cosmetic. Another tool decides how to read the file from its root namespace, and a
    /// compiled FOM is a 1516-2010 artefact — modules are a 1516-2010 concept — so a file compiled
    /// from 1516-2000 modules still has to announce the standard it now conforms to.
    /// </remarks>
    [Fact]
    public void TheOutputDeclaresTheEvolvedNamespace() {
        var xml = XDocument.Parse(Ieee1516XmlWriter.ToXml(Parse(TestData.Ieee2000)));

        Assert.Equal("objectModel", xml.Root!.Name.LocalName);
        Assert.Equal(Ieee1516XmlWriter.Namespace, xml.Root.Name.NamespaceName);
        Assert.Equal(FomStandard.Ieee1516_2010, Reread(Parse(TestData.Ieee2000)).Standard);
    }

    /// <summary>A property the model does not carry produces no element at all.</summary>
    /// <remarks>
    /// The difference between "this FOM says nothing about ownership" and "this FOM says ownership
    /// is NoTransfer" is the difference between a module that left a decision to another module and
    /// one that made it. A writer that filled in defaults would turn every silence into a claim.
    /// </remarks>
    [Fact]
    public void PropertiesTheModelDoesNotCarryAreNotInvented() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        builder.AddObjectClass(new FomObjectClass("HLAobjectRoot", attributes: new[] {
            new FomAttribute("Bare", dataType: "HLAinteger32BE"),
        }));
        var document = builder.Build();

        var xml = Ieee1516XmlWriter.ToXml(document);

        Assert.Contains("<dataType>HLAinteger32BE</dataType>", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("updateType", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("ownership", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("sharing", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("dimensions", xml, StringComparison.Ordinal);

        // Empty tables produce no wrapper either, so the file does not claim an empty datatype
        // table where the model simply has none.
        Assert.DoesNotContain("dataTypes", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("<interactions", xml, StringComparison.Ordinal);
    }

    /// <summary>The declaration names UTF-8, the encoding the file is saved in.</summary>
    /// <remarks>
    /// The loader honours the declaration, so a file declaring UTF-16 over UTF-8 bytes loads with a
    /// note saying the declaration was ignored, and that note would be stored with every compiled FOM.
    /// </remarks>
    [Fact]
    public void TheDeclarationNamesTheEncodingTheFileIsSavedIn() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        builder.AddObjectClass(new FomObjectClass("HLAobjectRoot"));
        var document = builder.Build();

        var declaration = XDocument.Parse(Ieee1516XmlWriter.ToXml(document)).Declaration;
        Assert.Equal("utf-8", declaration?.Encoding, ignoreCase: true);

        var path = Path.Combine(Path.GetTempPath(), $"hlafomreader-written-{Guid.NewGuid():N}.xml");
        try {
            Ieee1516XmlWriter.Write(document, path);
            Assert.Empty(FomLoader.Load(path).Diagnostics);
        } finally {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Each reference is written as its own entry, typed or not, and reads back as it was.
    /// </summary>
    /// <remarks>
    /// A compiled FOM keeps the references it was stamped with, and a dependency written as one
    /// joined line would read back as a single untyped reference: still readable, but no longer a
    /// dependency anything could act on. A reference read from storage is the joined line already,
    /// and is written back as the untyped entry it is.
    /// </remarks>
    [Fact]
    public void ReferencesAreWrittenOneEntryEachAndReadBackTyped() {
        var references = new[] {
            new ModelReference("Dependency", "Fleet base"),
            new ModelReference("Standard", "KB-STD-042-2026"),
            new ModelReference(null, "Fleet design notes, issue 3"),
        };

        var identification = new ModelIdentificationBuilder { Name = "Fleet" };
        foreach (var reference in references)
            identification.References.Add(reference);

        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010) { Identification = identification.Build() };
        builder.AddObjectClass(new FomObjectClass("HLAobjectRoot"));
        var document = builder.Build();

        var xml = XDocument.Parse(Ieee1516XmlWriter.ToXml(document));
        Assert.Equal(3, xml.Descendants(XName.Get("reference", Ieee1516XmlWriter.Namespace)).Count());

        var reread = Reread(document);

        Assert.Equal(
            references.Select(r => (r.Type, r.Identification)),
            reread.Identification.References.Select(r => (r.Type, r.Identification)));
    }

    /// <summary>A compiled module set round-trips as one document.</summary>
    /// <remarks>
    /// The case the writer exists for: several modules merged into the model a federation runs, then
    /// written out as the single self-contained file the registry points at from then on.
    /// </remarks>
    [Fact]
    public void ACompiledModuleSetSurvivesBeingWrittenOut() {
        var merged = FomLoader.Load(
            TestData.PathOf(TestData.Ieee2010),
            TestData.PathOf(TestData.Ieee2010V2)).Document;

        Assert.True(merged.AttributeCount > 0, "the merged test modules hold no attributes");

        var reread = Reread(merged);

        Assert.False(reread.HasErrors);
        Assert.Equal(merged.AllObjectClasses().Count, reread.AllObjectClasses().Count);
        Assert.Equal(merged.AttributeCount, reread.AttributeCount);
        Assert.Equal(merged.DataTypes.AllDataTypes().Count, reread.DataTypes.AllDataTypes().Count);

        var result = new FomComparer().Compare(merged, reread, new ComparisonOptions {
            Depth = ComparisonDepth.Full,
            IgnoreNotes = false,
            NormalizeRootNames = false,
            NormalizeTransportAndOrder = false,
            NormalizeWhitespace = false,
        });

        if (!result.AreIdentical) {
            foreach (var node in result.Root.DescendantsAndSelf().Where(n => n.Kind != DiffKind.Unchanged).Take(40)) {
                _output.WriteLine($"{node.Kind} {node.Path}");
                foreach (var property in node.Properties.Where(p => p.IsDifferent))
                    _output.WriteLine($"    {property.Property}: '{property.LeftValue}' vs '{property.RightValue}'");
            }
        }

        Assert.True(result.AreIdentical, $"{result.TotalDifferences} differences survived the round trip");
    }
}
