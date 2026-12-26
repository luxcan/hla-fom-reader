using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;
using Xunit;
using Xunit.Abstractions;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The 1516 parser has to cope with what real OMT tools emit: any of the three namespaces or none,
/// and scalars written either as child elements or as XML attributes. The FED parser has to cope
/// with the looser things that appear in hand-written .fed files.
/// </summary>
public sealed class ParserToleranceTests {
    private readonly ITestOutputHelper _output;

    public ParserToleranceTests(ITestOutputHelper output) => _output = output;

    private static FomDocument ParseXml(string xml) => InMemoryFoms.Load(xml, ".xml");

    private static FomDocument ParseFed(string fed) => InMemoryFoms.Load(fed, ".fed");

    private const string ElementFormFom = """
        <?xml version="1.0" encoding="UTF-8"?>
        <objectModel xmlns="http://standards.ieee.org/IEEE1516-2010">
          <modelIdentification>
            <name>Tolerance</name>
            <type>FOM</type>
            <version>1.0</version>
          </modelIdentification>
          <objects>
            <objectClass>
              <name>HLAobjectRoot</name>
              <sharing>PublishSubscribe</sharing>
              <attribute>
                <name>HLAprivilegeToDeleteObject</name>
                <dataType>NA</dataType>
                <transportation>HLAreliable</transportation>
                <order>Receive</order>
              </attribute>
              <objectClass>
                <name>Aircraft</name>
                <sharing>PublishSubscribe</sharing>
                <attribute>
                  <name>Position</name>
                  <dataType>PositionRecord</dataType>
                  <transportation>HLAbestEffort</transportation>
                  <order>TimeStamp</order>
                </attribute>
              </objectClass>
            </objectClass>
          </objects>
        </objectModel>
        """;

    /// <summary>The same FOM with every scalar moved onto XML attributes — the other common dialect.</summary>
    private const string AttributeFormFom = """
        <?xml version="1.0" encoding="UTF-8"?>
        <objectModel xmlns="http://standards.ieee.org/IEEE1516-2010">
          <modelIdentification name="Tolerance" type="FOM" version="1.0" />
          <objects>
            <objectClass name="HLAobjectRoot" sharing="PublishSubscribe">
              <attribute name="HLAprivilegeToDeleteObject" dataType="NA"
                         transportation="HLAreliable" order="Receive" />
              <objectClass name="Aircraft" sharing="PublishSubscribe">
                <attribute name="Position" dataType="PositionRecord"
                           transportation="HLAbestEffort" order="TimeStamp" />
              </objectClass>
            </objectClass>
          </objects>
        </objectModel>
        """;

    [Fact]
    public void ElementFormAndAttributeFormProduceTheSameModel() {
        var byElement = ParseXml(ElementFormFom);
        var byAttribute = ParseXml(AttributeFormFom);

        Assert.False(byElement.HasErrors, string.Join(" | ", byElement.Diagnostics));
        Assert.False(byAttribute.HasErrors, string.Join(" | ", byAttribute.Diagnostics));

        Assert.Equal("Tolerance", byElement.Identification.Name);
        Assert.Equal("Tolerance", byAttribute.Identification.Name);
        Assert.Equal(byElement.AllObjectClasses().Count, byAttribute.AllObjectClasses().Count);
        Assert.Equal(byElement.AttributeCount, byAttribute.AttributeCount);

        var result = new FomComparer().Compare(byElement, byAttribute);
        foreach (var difference in result.Differences())
            _output.WriteLine($"{difference.Kind} {difference.Path}");

        Assert.True(result.AreIdentical,
            $"The two serialisation dialects should parse identically; found {result.TotalDifferences} differences");
    }

    [Fact]
    public void TurningOffRootNameNormalisationMakesTheCrossStandardDiffLiteral() {
        var fed = ParseFed("""
            (FED (Federation X) (FEDversion v1.3)
              (objects (class ObjectRoot (attribute privilegeToDelete reliable receive))))
            """);

        var fom = ParseXml(ElementFormFom);

        var folded = new FomComparer().Compare(fed, fom,
            new ComparisonOptions { NormalizeRootNames = true });
        var literal = new FomComparer().Compare(fed, fom,
            new ComparisonOptions { NormalizeRootNames = false });

        _output.WriteLine($"folded:  +{folded.AddedCount} -{folded.RemovedCount} ~{folded.ModifiedCount}");
        _output.WriteLine($"literal: +{literal.AddedCount} -{literal.RemovedCount} ~{literal.ModifiedCount}");

        // Without folding, ObjectRoot and HLAobjectRoot are unrelated, so the root is
        // reported once as removed and once as added instead of being matched.
        Assert.True(literal.RemovedCount > folded.RemovedCount);
        Assert.True(literal.AddedCount >= folded.AddedCount);
    }
}
