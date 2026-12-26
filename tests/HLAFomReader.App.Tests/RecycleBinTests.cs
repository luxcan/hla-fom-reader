using System;
using System.IO;
using HLAFomReader.App.Infrastructure;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// Which files make up a database that Create New replaces. Moving them to the Recycle Bin itself is
/// left untested here, so test runs don't fill the Recycle Bin.
/// </summary>
public sealed class RecycleBinTests : IDisposable {
    private readonly string _folder = Directory.CreateTempSubdirectory("hlafomreader-recycle-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ADatabaseTakesItsSidecarsWithIt() {
        var path = Path.Combine(_folder, "registry.db");
        foreach (var file in new[] { path, path + "-wal", path + "-shm", path + ".txt" })
            File.WriteAllText(file, "made-up");

        Assert.Equal(new[] { path, path + "-wal", path + "-shm" }, RecycleBin.DatabaseFiles(path));
    }

    [Fact]
    public void OnlyFilesThatExistAreListed() {
        var path = Path.Combine(_folder, "registry.db");
        File.WriteAllText(path, "made-up");

        Assert.Equal(new[] { path }, RecycleBin.DatabaseFiles(path));
        Assert.Empty(RecycleBin.DatabaseFiles(Path.Combine(_folder, "missing.db")));
    }

    [Fact]
    public void ABlankPathIsRefused() {
        Assert.Throws<ArgumentException>(() => RecycleBin.DatabaseFiles(" "));
    }

    [Fact]
    public void ANetworkShareHasNoRecycleBin() {
        Assert.True(RecycleBin.Covers(Environment.SystemDirectory));
        Assert.False(RecycleBin.Covers(@"\\server\share\registry.db"));
    }
}
