using System;
using System.IO;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom.Model;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The two encryption schemes: a database keeps the scheme it was written with through opening and
/// password changes, and changes it only when asked to, keeping its password and its content.
/// </summary>
public sealed class EncryptionSchemeTests : IDisposable {
    private const string Password = "made-up test password";

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"hlafomreader-scheme-{Guid.NewGuid():N}.db");

    public void Dispose() {
        SqliteConnection.ClearAllPools();

        foreach (var suffix in new[] { "", "-wal", "-shm", ".export.tmp", ".export.bak" }) {
            var path = _databasePath + suffix;
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static FomDocument Harbour() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        var root = new FomObjectClass("HLAobjectRoot");
        builder.AddObjectClass(root);
        builder.AddObjectClass(new FomObjectClass("Vessel", sharing: "PublishSubscribe"), root);
        return builder.Build();
    }

    private EncryptionScheme? Create(string? password, EncryptionScheme scheme = FomDatabase.DefaultScheme) {
        using var repository = new SqliteFomRepository(_databasePath, password, scheme);
        repository.Register(Harbour(), "Harbour", @"X:\example\harbour.xml");
        return repository.Encryption;
    }

    private int Entries(string? password, out EncryptionScheme? scheme) {
        using var repository = new SqliteFomRepository(_databasePath, password);
        scheme = repository.Encryption;
        return repository.ListEntries().Count;
    }

    private EncryptionScheme? SchemeOnDisk(string? password) {
        Assert.True(FomDatabase.SchemeOf(_databasePath, password, out var scheme), "the database didn't open");
        return scheme;
    }

    [Fact]
    public void ANewPasswordUsesAegisUnlessToldOtherwise() {
        Assert.Equal(EncryptionScheme.Aegis256, Create(Password));
        Assert.Equal(EncryptionScheme.Aegis256, SchemeOnDisk(Password));
    }

    [Fact]
    public void APlaintextDatabaseReportsNoScheme() {
        Assert.Null(Create(password: null));
        Assert.Null(SchemeOnDisk(null));
    }

    [Theory]
    [InlineData(EncryptionScheme.Aegis256)]
    [InlineData(EncryptionScheme.SqlCipher)]
    public void ADatabaseReopensWithTheSchemeItWasWrittenWith(EncryptionScheme scheme) {
        Assert.Equal(scheme, Create(Password, scheme));

        Assert.Equal(1, Entries(Password, out var reopened));
        Assert.Equal(scheme, reopened);
    }

    [Theory]
    [InlineData(EncryptionScheme.Aegis256)]
    [InlineData(EncryptionScheme.SqlCipher)]
    public void EncryptingAPlaintextDatabaseUsesTheChosenScheme(EncryptionScheme scheme) {
        Create(password: null);

        FomDatabase.EncryptPlaintext(_databasePath, Password, scheme);

        Assert.Equal(scheme, SchemeOnDisk(Password));
        Assert.Equal(1, Entries(Password, out _));
    }

    [Theory]
    [InlineData(EncryptionScheme.Aegis256)]
    [InlineData(EncryptionScheme.SqlCipher)]
    public void ChangingThePasswordKeepsTheScheme(EncryptionScheme scheme) {
        Create(Password, scheme);

        FomDatabase.ChangePassword(_databasePath, Password, "another made-up password");

        Assert.False(FomDatabase.CanOpen(_databasePath, Password));
        Assert.Equal(scheme, SchemeOnDisk("another made-up password"));
        Assert.Equal(1, Entries("another made-up password", out _));
    }

    [Theory]
    [InlineData(EncryptionScheme.SqlCipher, EncryptionScheme.Aegis256)]
    [InlineData(EncryptionScheme.Aegis256, EncryptionScheme.SqlCipher)]
    public void ChangingTheEncryptionKeepsThePasswordAndTheContent(EncryptionScheme from, EncryptionScheme to) {
        Create(Password, from);

        FomDatabase.ChangeEncryption(_databasePath, Password, to);

        Assert.Equal(to, SchemeOnDisk(Password));
        Assert.Equal(1, Entries(Password, out _));
        Assert.False(File.Exists(_databasePath + ".export.tmp"), "the working copy was left behind");
        Assert.False(File.Exists(_databasePath + ".export.bak"), "the backup was left behind");
    }

    [Fact]
    public void AWrongPasswordChangesNothing() {
        Create(Password, EncryptionScheme.SqlCipher);
        var before = File.ReadAllBytes(_databasePath);

        Assert.ThrowsAny<SqliteException>(() =>
            FomDatabase.ChangeEncryption(_databasePath, "not the password", EncryptionScheme.Aegis256));

        Assert.Equal(before, File.ReadAllBytes(_databasePath));
        Assert.Equal(EncryptionScheme.SqlCipher, SchemeOnDisk(Password));
    }

    [Fact]
    public void APasswordWithAnApostropheWorksWithEitherScheme() {
        const string awkward = "it's a made-up password";
        Create(awkward, EncryptionScheme.SqlCipher);

        FomDatabase.ChangeEncryption(_databasePath, awkward, EncryptionScheme.Aegis256);

        Assert.Equal(EncryptionScheme.Aegis256, SchemeOnDisk(awkward));
    }

    [Fact]
    public void EachSchemeHasTheNameTheScreensShow() {
        Assert.Equal("AEGIS-256", EncryptionScheme.Aegis256.DisplayName());
        Assert.Equal("SQLCipher", EncryptionScheme.SqlCipher.DisplayName());
        Assert.Throws<ArgumentOutOfRangeException>(() => ((EncryptionScheme)99).DisplayName());
    }
}
