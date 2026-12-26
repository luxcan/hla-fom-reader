using System;
using System.IO;
using System.Linq;
using System.Text;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// SQLCipher behaviour for the registry database: a plaintext store by default, an encrypted one when
/// a password is given, and in-place migration in both directions. Includes the WAL-sidecar case,
/// which matters here because the registry runs in WAL mode: a rekey must not leave a <c>-wal</c> or
/// <c>-shm</c> file behind that was written under the key the database no longer has.
/// </summary>
public sealed class EncryptionTests : IDisposable {
    private const string Password = "correct horse battery staple";

    private readonly string _databasePath;

    public EncryptionTests() {
        _databasePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-enc-{Guid.NewGuid():N}.db");
    }

    public void Dispose() {
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();

        foreach (var suffix in new[] { "", "-wal", "-shm", ".bak", ".export.tmp" })
            TryDelete(_databasePath + suffix);
    }

    private static void TryDelete(string path) {
        for (var attempt = 0; attempt < 5; attempt++) {
            try {
                if (File.Exists(path)) File.Delete(path);
                return;
            } catch (IOException) {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
    }

    /// <summary>
    /// The made-up Kestrel Bay harbour FOM (version 1, IEEE 1516-2010), so the tests protect real
    /// content (classes, attributes, interactions with parameters, and datatypes of every kind).
    /// </summary>
    private static FomDocument Harbour() => FomLoader.Load(TestData.PathOf(TestData.Ieee2010)).Document;

    /// <summary>Registers the harbour FOM so the database has real content to protect.</summary>
    private void Seed(string? password) {
        using var repository = new SqliteFomRepository(_databasePath, password);
        repository.Register(Harbour(), "Harbour", @"X:\example\harbour.xml");
    }

    private int CountEntries(string? password) {
        using var repository = new SqliteFomRepository(_databasePath, password);
        return repository.ListEntries().Count;
    }

    [Fact]
    public void NoPasswordGivesAPlaintextDatabase() {
        Seed(password: null);
        SqliteConnection.ClearAllPools();

        Assert.True(FomDatabase.IsPlaintextDatabase(_databasePath));
        Assert.False(FomDatabase.IsEncrypted(_databasePath));
    }

    [Fact]
    public void EncryptedDatabaseRoundTripsWithTheCorrectPassword() {
        Seed(Password);
        SqliteConnection.ClearAllPools();

        Assert.True(FomDatabase.IsEncrypted(_databasePath));
        Assert.Equal(1, CountEntries(Password));
    }

    [Fact]
    public void TheFileOnDiskIsNotReadableAsPlaintext() {
        Seed(Password);
        SqliteConnection.ClearAllPools();

        // A plaintext SQLite file begins "SQLite format 3\0"; an encrypted one does not.
        var head = File.ReadAllBytes(_databasePath)[..16];

        Assert.NotEqual("SQLite format 3\0", Encoding.ASCII.GetString(head));
        Assert.False(FomDatabase.IsPlaintextDatabase(_databasePath));
    }

    [Fact]
    public void TheWrongPasswordIsRejected() {
        Seed(Password);
        SqliteConnection.ClearAllPools();

        Assert.False(FomDatabase.CanOpen(_databasePath, "wrong password"));
        Assert.False(FomDatabase.CanOpen(_databasePath, null));
        Assert.True(FomDatabase.CanOpen(_databasePath, Password));

        Assert.ThrowsAny<SqliteException>(() => new SqliteFomRepository(_databasePath, "wrong password"));
    }

    [Fact]
    public void APlaintextDatabaseCanBeEncryptedInPlaceWithoutLosingContent() {
        Seed(password: null);
        SqliteConnection.ClearAllPools();
        Assert.True(FomDatabase.IsPlaintextDatabase(_databasePath));

        FomDatabase.EncryptPlaintext(_databasePath, Password);
        SqliteConnection.ClearAllPools();

        Assert.True(FomDatabase.IsEncrypted(_databasePath));
        Assert.Equal(1, CountEntries(Password));
    }

    [Fact]
    public void AnEncryptedDatabaseCanBeDecryptedBackToPlaintext() {
        Seed(Password);
        SqliteConnection.ClearAllPools();

        FomDatabase.DecryptToPlaintext(_databasePath, Password);
        SqliteConnection.ClearAllPools();

        Assert.True(FomDatabase.IsPlaintextDatabase(_databasePath));
        Assert.Equal(1, CountEntries(null));
    }

    [Fact]
    public void ThePasswordCanBeChanged() {
        Seed(Password);
        SqliteConnection.ClearAllPools();

        FomDatabase.ChangePassword(_databasePath, Password, "new password");
        SqliteConnection.ClearAllPools();

        Assert.False(FomDatabase.CanOpen(_databasePath, Password));
        Assert.True(FomDatabase.CanOpen(_databasePath, "new password"));
        Assert.Equal(1, CountEntries("new password"));
    }

    /// <summary>
    /// The app runs in WAL mode, so a rekey must not leave -wal/-shm sidecars written under the old
    /// key beside the re-keyed file — SQLite would try to replay them and fail, or silently resurrect
    /// stale pages.
    /// </summary>
    [Fact]
    public void RemovingThePasswordFromAFileInUseLeavesNoReadableCopy() {
        using (new SqliteFomRepository(_databasePath, Password)) { }
        SqliteConnection.ClearAllPools();

        // Open elsewhere for reading and writing, as another copy of the app has it: the file can be
        // read but not swapped.
        using (new FileStream(_databasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Assert.ThrowsAny<Exception>(() => FomDatabase.DecryptToPlaintext(_databasePath, Password));

        Assert.False(File.Exists(_databasePath + ".export.tmp"), "a copy without a password was left beside the file");
        Assert.True(FomDatabase.CanOpen(_databasePath, Password));
    }

    [Fact]
    public void EncryptingLeavesNoStaleWalSidecarsBehind() {
        Seed(password: null);
        SqliteConnection.ClearAllPools();

        FomDatabase.EncryptPlaintext(_databasePath, Password);

        Assert.False(File.Exists(_databasePath + "-wal"), "a -wal sidecar survived the rekey");
        Assert.False(File.Exists(_databasePath + "-shm"), "a -shm sidecar survived the rekey");
        Assert.False(File.Exists(_databasePath + ".bak"), "the backup file was not cleaned up");

        // And the re-keyed database is genuinely usable.
        Assert.Equal(1, CountEntries(Password));
    }

    [Fact]
    public void EverythingParsedSurvivesTheRoundTripThroughEncryption() {
        var parsed = Harbour();

        // Guards against this test going hollow: an empty model survives any round trip. The counts
        // are the ones tests/TestData/README.md lists for this file.
        Assert.Equal(11, parsed.AllObjectClasses().Count);
        Assert.Equal(20, parsed.AttributeCount);
        Assert.Equal(17, parsed.DataTypes.AllDataTypes().Count);

        using (var repository = new SqliteFomRepository(_databasePath, Password))
            repository.Register(parsed, "Harbour", @"X:\example\harbour.xml");

        SqliteConnection.ClearAllPools();

        using var reopened = new SqliteFomRepository(_databasePath, Password);
        var entry = reopened.ListEntries().Single();
        var reloaded = reopened.LoadDocument(entry.Id);

        Assert.Equal(parsed.AllObjectClasses().Count, reloaded.AllObjectClasses().Count);
        Assert.Equal(parsed.AttributeCount, reloaded.AttributeCount);
        Assert.Equal(parsed.DataTypes.AllDataTypes().Count, reloaded.DataTypes.AllDataTypes().Count);

        var result = new FomComparer().Compare(parsed, reloaded);
        Assert.True(result.AreIdentical,
            $"Encryption changed the stored model: {result.TotalDifferences} differences");
    }
}
