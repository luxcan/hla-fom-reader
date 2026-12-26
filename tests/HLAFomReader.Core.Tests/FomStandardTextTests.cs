using System;
using System.Collections.Generic;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>The label every screen and report shows for a FOM's standard.</summary>
public sealed class FomStandardTextTests {
    [Theory]
    [InlineData(FomStandard.Unknown, "Unknown")]
    [InlineData(FomStandard.Hla13, "HLA 1.3")]
    [InlineData(FomStandard.Ieee1516_2000, "IEEE 1516-2000")]
    [InlineData(FomStandard.Ieee1516_2010, "IEEE 1516-2010 (Evolved)")]
    [InlineData(FomStandard.Ieee1516_2025, "IEEE 1516-2025")]
    public void EachStandardHasItsLabel(FomStandard standard, string expected) {
        Assert.Equal(expected, FomStandardText.DisplayName(standard));
    }

    [Fact]
    public void EveryKnownStandardHasALabelOfItsOwn() {
        var labels = new HashSet<string>(StringComparer.Ordinal);

        foreach (var standard in Enum.GetValues<FomStandard>())
            Assert.True(labels.Add(FomStandardText.DisplayName(standard)), $"{standard} shares its label");
    }

    [Fact]
    public void AnUndefinedValueReadsAsUnknown() {
        Assert.Equal("Unknown", FomStandardText.DisplayName((FomStandard)99));
    }
}
