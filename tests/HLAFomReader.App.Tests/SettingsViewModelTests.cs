using System;
using System.Collections.Generic;
using HLAFomReader.App.ViewModels;
using HLAFomReader.Core.Registry;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>What the Settings screen says about the open database.</summary>
public sealed class SettingsViewModelTests {
    [Theory]
    [InlineData(EncryptionScheme.Aegis256, "AEGIS-256")]
    [InlineData(EncryptionScheme.SqlCipher, "SQLCipher")]
    public void APasswordSaysHowTheFileIsEncrypted(EncryptionScheme scheme, string name) {
        using var model = new SettingsViewModel();
        model.UpdateDatabase(@"X:\example\registry.db", scheme);

        Assert.True(model.HasPassword);
        Assert.Equal("Password set", model.PasswordState);
        Assert.StartsWith($"The registry file is encrypted with {name}.", model.PasswordDetail, StringComparison.Ordinal);
        Assert.Equal(("registry.db", @"X:\example"), (model.DatabaseName, model.DatabaseFolder));
    }

    [Fact]
    public void WithoutAPasswordItSaysWhoCanReadTheFile() {
        using var model = new SettingsViewModel();
        model.UpdateDatabase(@"X:\example\registry.db", EncryptionScheme.Aegis256);

        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        model.UpdateDatabase(@"X:\example\registry.db", scheme: null);

        Assert.False(model.HasPassword);
        Assert.Equal("No password", model.PasswordState);
        Assert.Equal("Anyone who can open the registry file can read every FOM in it.", model.PasswordDetail);
        Assert.Contains(nameof(SettingsViewModel.HasPassword), changed);
        Assert.Contains(nameof(SettingsViewModel.PasswordDetail), changed);
    }

    [Fact]
    public void AboutNamesTheVersion() {
        using var model = new SettingsViewModel();

        Assert.StartsWith("HLA FOM Reader ", model.ProductLine, StringComparison.Ordinal);
        Assert.True(model.BuiltLine.Length == 0 || model.BuiltLine.StartsWith("Built ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, "0 FOMs")]
    [InlineData(1, "1 FOM")]
    [InlineData(13, "13 FOMs")]
    public void TheFomCountReadsAsABadge(int count, string expected) {
        using var model = new SettingsViewModel();

        model.UpdateFomCount(count);

        Assert.Equal(expected, model.FomCountLabel);
    }

    [Fact]
    public void ANegativeFomCountIsRefused() {
        using var model = new SettingsViewModel();

        Assert.Throws<ArgumentOutOfRangeException>(() => model.UpdateFomCount(-1));
    }
}
