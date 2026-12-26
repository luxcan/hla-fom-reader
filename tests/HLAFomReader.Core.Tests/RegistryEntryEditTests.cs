using System;
using System.IO;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>What can be changed about a registered FOM without reading its file again: its names and where it is.</summary>
public sealed class RegistryEntryEditTests : IDisposable {
    private readonly string _folder = Directory.CreateTempSubdirectory("hlafomreader-edit-").FullName;
    private readonly SqliteFomRepository _repository;

    public RegistryEntryEditTests() => _repository = new SqliteFomRepository(Path.Combine(_folder, "registry.db"));

    public void Dispose() {
        _repository.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void RenamingTrimsTheNamesAndABlankShortNameIsNone() {
        var id = Register("one.xml").Id;

        _repository.Rename(id, "  Harbour ", " HB ");
        Assert.Equal(("Harbour", "HB"), Names(id));

        _repository.Rename(id, "Harbour", "  ");
        Assert.Equal(("Harbour", null), Names(id));

        Assert.Throws<ArgumentException>(() => _repository.Rename(id, " ", null));
    }

    [Fact]
    public void AMovedFileIsFoundAndTheStoredCopyIsKept() {
        var entry = Register("one.xml");
        var moved = Path.Combine(_folder, "moved.xml");
        File.Move(entry.FilePath, moved);

        _repository.Relocate(entry.Id, moved, companionPath: null);

        var found = _repository.GetEntry(entry.Id)!;
        _repository.RefreshFileState(new[] { found });
        Assert.Equal((moved, "moved.xml"), (found.FilePath, found.FileName));
        Assert.Equal((false, false), (found.IsMissing, found.IsStale));
        Assert.Equal(entry.Id, _repository.FindByPath(moved)?.Id);
        Assert.NotEmpty(_repository.LoadDocument(entry.Id).AllObjectClasses());
    }

    [Fact]
    public void ADifferentFileInTheNewPlaceShowsAsChanged() {
        var entry = Register("one.xml");
        var other = Path.Combine(_folder, "other.xml");
        File.Copy(TestData.PathOf(TestData.Ieee2010V2), other);

        _repository.Relocate(entry.Id, other, companionPath: null);

        var found = _repository.GetEntry(entry.Id)!;
        _repository.RefreshFileState(new[] { found });
        Assert.True(found.IsStale);
    }

    [Fact]
    public void AFileAnotherEntryUsesIsRefused() {
        var one = Register("one.xml");
        var two = Register("two.xml");

        var error = Assert.Throws<InvalidOperationException>(() => _repository.Relocate(one.Id, two.FilePath, null));

        Assert.Equal("It is registered as two.xml. Choose another file.", error.Message);
        Assert.Equal(one.FilePath, _repository.GetEntry(one.Id)!.FilePath);
    }

    private (string, string?) Names(long id) {
        var entry = _repository.GetEntry(id)!;
        return (entry.DisplayName, entry.ShortName);
    }

    private FomRegistryEntry Register(string fileName) {
        var path = Path.Combine(_folder, fileName);
        File.Copy(TestData.PathOf(TestData.Ieee2010), path);
        return _repository.Register(FomLoader.Load(path).Document, fileName, path);
    }
}
