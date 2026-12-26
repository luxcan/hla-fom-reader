using System;
using HLAFomReader.Core.Serialization;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The identity a model compiled from modules is given before it is saved.
/// </summary>
public sealed class CompiledFomStampTests {
    /// <summary>
    /// The compiled FOM stops asking for the modules it now contains.
    /// </summary>
    /// <remarks>
    /// A module declares what it must be loaded alongside, and the merge inherits the last module's
    /// identification wholesale. Left alone, the compiled file would tell anything reading it — this
    /// application included — to go and find modules that are already inside it.
    /// </remarks>
    [Fact]
    public void StampingDropsTheDependenciesTheCompiledFomNowSatisfies() {
        var identification = new ModelIdentificationBuilder();
        identification.References.Add(new ModelReference("Dependency", "BASE-MODULE"));
        identification.References.Add(new ModelReference("Standard", "KB-STD-042-2026"));
        identification.References.Add(new ModelReference(null, "Dependency: Harbour-Cranes_v2.0"));

        var stamped = CompiledFomStamp.Stamp(Compiled(identification), "Module stack");

        var kept = Assert.Single(stamped.Identification.References);
        Assert.Equal("Standard: KB-STD-042-2026", kept.ToString());
    }

    /// <summary>A citation is not a loader instruction, so it stays.</summary>
    [Fact]
    public void StampingKeepsAReferenceThatIsNotADependency() {
        var identification = new ModelIdentificationBuilder();
        identification.References.Add(new ModelReference(null, "Standard: KB-STD-042-2026"));

        var stamped = CompiledFomStamp.Stamp(Compiled(identification), "Module stack");

        Assert.Equal("Standard: KB-STD-042-2026", ModelReferenceText.JoinReferences(stamped.Identification.References));
    }

    /// <summary>A reference list that was nothing but dependencies ends up empty, not blank.</summary>
    [Fact]
    public void StampingAwayEveryReferenceLeavesNoneRatherThanAnEmptyOne() {
        var identification = new ModelIdentificationBuilder();
        identification.References.Add(new ModelReference("Dependency", "BASE-MODULE"));
        identification.References.Add(new ModelReference("dependency", "Harbour-Cranes_v2.0"));

        var stamped = CompiledFomStamp.Stamp(Compiled(identification), "Module stack");

        Assert.Empty(stamped.Identification.References);
        Assert.Null(ModelReferenceText.JoinReferences(stamped.Identification.References));
    }

    [Fact]
    public void StampingNamesTheCompiledModel() {
        var identification = new ModelIdentificationBuilder { Name = "Cranes-Module" };

        var stamped = CompiledFomStamp.Stamp(Compiled(identification), "  Module stack  ");

        Assert.Equal("Module stack", stamped.Identification.Name);
    }

    /// <summary>Without a name to give it, the inherited one is better than nothing.</summary>
    [Fact]
    public void StampingWithoutANameLeavesTheInheritedOne() {
        var identification = new ModelIdentificationBuilder { Name = "Cranes-Module" };

        var stamped = CompiledFomStamp.Stamp(Compiled(identification), "   ");

        Assert.Equal("Cranes-Module", stamped.Identification.Name);
    }

    /// <summary>
    /// What went into the compile travels inside the file, without displacing anything.
    /// </summary>
    /// <remarks>
    /// In the use history rather than the description, because the description is something the
    /// modules said about themselves and overwriting it would lose it. File names rather than paths,
    /// so the record survives the file being moved to another machine.
    /// </remarks>
    [Fact]
    public void StampingRecordsWhatWasCompiledAndInWhatOrder() {
        var identification = new ModelIdentificationBuilder { Description = "The crane layer." };

        var stamped = CompiledFomStamp.Stamp(Compiled(identification), "Module stack",
            new[] { "BASE-MODULE.xml", "Core-FOM.xml", "Cranes-Module.xml" });

        var recorded = Assert.Single(stamped.Identification.UseHistory);
        Assert.Contains("3 modules", recorded, StringComparison.Ordinal);
        Assert.Contains("BASE-MODULE.xml, Core-FOM.xml, Cranes-Module.xml", recorded, StringComparison.Ordinal);

        Assert.Equal("The crane layer.", stamped.Identification.Description);
    }

    /// <summary>One file is not a compile, so it gets no compile record.</summary>
    [Fact]
    public void StampingASingleModuleRecordsNoHistory() {
        var stamped = CompiledFomStamp.Stamp(
            Compiled(new ModelIdentificationBuilder()), "Just the one", new[] { "OnlyModule.xml" });

        Assert.Empty(stamped.Identification.UseHistory);
    }

    /// <summary>A merged model carrying <paramref name="identification"/>, as the merge hands it over.</summary>
    private static FomDocument Compiled(ModelIdentificationBuilder identification) =>
        new FomDocumentBuilder(FomStandard.Ieee1516_2010) { Identification = identification.Build() }.Build();
}
