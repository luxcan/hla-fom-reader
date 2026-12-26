using System;
using System.IO;
using System.Linq;
using HLAFomReader.Core.Registry;
using HLAFomReader.Core.Serialization;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Registering a FOM that was compiled from several modules.
/// </summary>
/// <remarks>
/// The entry stores the merged result — the model a federation would actually run — so every screen
/// reads one complete document. What it was compiled from is kept alongside it as a record, because
/// a compiled FOM and a vendor-supplied one are otherwise indistinguishable in the registry list.
/// <para>
/// This used to be a set of links to the registered FOMs an entry was composed from, which made
/// sense while the merged model existed only in memory. It is now written out as a file and
/// registered as that file, so there is nothing left to link to: the modules are a note about where
/// this came from, not a route back to it.
/// </para>
/// </remarks>
public sealed class ComposedRegistrationTests : IDisposable {
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"hlafomreader-composed-{Guid.NewGuid():N}.db");

    private readonly SqliteFomRepository _repository;

    public ComposedRegistrationTests() => _repository = new SqliteFomRepository(_databasePath);

    [Fact]
    public void ACompiledEntryStoresTheMergedModelNotJustOneModule() {
        var merged = Compile(BaseModule(), ExtensionModule());

        var compiled = _repository.Register(
            merged, "Module stack", Temp("module-stack.xml"),
            composedFrom: new[] { "core.xml", "berthing-module.xml" });

        // The whole point: the entry reports the federation's figures, not one module's.
        Assert.Equal(3, compiled.AttributeCount);

        // And they came back out of the database, not just off the in-memory document.
        var reloaded = _repository.LoadDocument(compiled.Id);
        Assert.Equal(3, reloaded.AttributeCount);
        Assert.Equal(
            new[] { "TowHook", "HullType" },
            reloaded.AllObjectClasses().Single(c => c.Name == "Tug").Attributes.Select(a => a.Name));
    }

    /// <summary>What it was compiled from survives, in compile order.</summary>
    [Fact]
    public void TheModuleListIsStoredAndReadBackInOrder() {
        var merged = Compile(BaseModule(), ExtensionModule());

        var compiled = _repository.Register(
            merged, "Module stack", Temp("module-stack.xml"),
            composedFrom: new[] { "BASE-MODULE.xml", "Core-FOM.xml", "Berthing-Module.xml" });

        Assert.True(compiled.IsComposed);

        var reloaded = _repository.ListEntries().Single(e => e.Id == compiled.Id);

        Assert.True(reloaded.IsComposed);
        Assert.Equal(
            new[] { "BASE-MODULE.xml", "Core-FOM.xml", "Berthing-Module.xml" },
            reloaded.ComposedModules);

        // Numbered, because the order is the thing that matters about the list.
        Assert.Contains("1.  BASE-MODULE.xml", reloaded.CompositionDetail, StringComparison.Ordinal);
        Assert.Contains("3.  Berthing-Module.xml", reloaded.CompositionDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOrdinaryRegistrationIsNotComposed() {
        var plain = _repository.Register(BaseModule(), "Core FOM", Temp("core.xml"));

        Assert.False(plain.IsComposed);
        Assert.Null(plain.ComposedFrom);
        Assert.Empty(plain.ComposedModules);

        var reloaded = _repository.ListEntries().Single(e => e.Id == plain.Id);
        Assert.False(reloaded.IsComposed);
    }

    /// <summary>One file is a registration, not a compile, however it is described.</summary>
    [Fact]
    public void ASingleModuleIsNotACompile() {
        var one = _repository.Register(
            BaseModule(), "Core FOM", Temp("core.xml"), composedFrom: new[] { "core.xml" });

        Assert.False(one.IsComposed);
    }

    /// <summary>
    /// A module can be unregistered even though something was compiled from it.
    /// </summary>
    /// <remarks>
    /// This is the behaviour that changed, and the reason the old links had to go. They carried
    /// <c>ON DELETE RESTRICT</c>, so the registry refused to let go of a base while anything was
    /// composed from it — correct while the composed entry was a photocopy that might need
    /// re-taking, and wrong now. A compiled FOM is a self-contained file; the modules it was built
    /// from are somebody else's business from the moment it is saved.
    /// </remarks>
    [Fact]
    public void AModuleCanBeUnregisteredAfterSomethingIsCompiledFromIt() {
        var module = _repository.Register(BaseModule(), "Core FOM", Temp("core.xml"));

        var merged = Compile(BaseModule(), ExtensionModule());
        var compiled = _repository.Register(
            merged, "Module stack", Temp("module-stack.xml"),
            composedFrom: new[] { "core.xml", "berthing-module.xml" });

        _repository.Delete(module.Id);

        var survivor = Assert.Single(_repository.ListEntries());
        Assert.Equal(compiled.Id, survivor.Id);
        Assert.Equal(new[] { "core.xml", "berthing-module.xml" }, survivor.ComposedModules);
    }

    // ---- fixtures ----------------------------------------------------------------------------

    /// <summary>
    /// Merges <paramref name="modules"/> as a compile does: each is written out as a module file,
    /// and the files are loaded together in order.
    /// </summary>
    private FomDocument Compile(params FomDocument[] modules) {
        var paths = modules.Select((module, index) => Temp($"module-{index}.xml")).ToList();

        try {
            for (var i = 0; i < modules.Length; i++)
                Ieee1516XmlWriter.Write(modules[i], paths[i]);

            return FomLoader.Load(paths).Document;
        } finally {
            foreach (var path in paths)
                File.Delete(path);
        }
    }

    /// <summary>Stands in for a merged core FOM: Tug with attributes of its own.</summary>
    private static FomDocument BaseModule() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010) {
            Identification = new ModelIdentificationBuilder { Name = "Core FOM" }.Build(),
        };

        var root = new FomObjectClass("HLAobjectRoot");
        builder.AddObjectClass(root);
        builder.AddObjectClass(
            new FomObjectClass("Tug", attributes: new[] {
                new FomAttribute("TowHook", dataType: "CoreBoolean"),
                new FomAttribute("HullType", dataType: "HullTypeStruct"),
            }),
            root);

        return builder.Build();
    }

    /// <summary>Stands in for an extension module: Tug as bare scaffolding under an extension.</summary>
    private static FomDocument ExtensionModule() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010) {
            Identification = new ModelIdentificationBuilder { Name = "Berthing-Module" }.Build(),
        };

        var root = new FomObjectClass("HLAobjectRoot");
        var tug = new FomObjectClass("Tug");
        builder.AddObjectClass(root);
        builder.AddObjectClass(tug, root);
        builder.AddObjectClass(
            new FomObjectClass("Ext_Tug", attributes: new[] { new FomAttribute("UniqueId", dataType: "TugIdArray") }),
            tug);

        return builder.Build();
    }

    private string Temp(string name) => Path.Combine(Path.GetDirectoryName(_databasePath)!, $"{Guid.NewGuid():N}-{name}");

    public void Dispose() {
        _repository.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        foreach (var suffix in new[] { "", "-wal", "-shm" }) {
            if (File.Exists(_databasePath + suffix)) File.Delete(_databasePath + suffix);
        }
    }
}
