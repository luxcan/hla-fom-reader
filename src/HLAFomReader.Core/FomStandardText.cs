using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core;

/// <summary>The words the reader shows for an HLA standard.</summary>
public static class FomStandardText {
    /// <summary>Human label for <paramref name="standard"/>, used in the UI and in reports.</summary>
    /// <param name="standard">The standard a FOM is written to.</param>
    /// <returns>"Unknown" for <see cref="FomStandard.Unknown"/> and for any value the enum does not define.</returns>
    public static string DisplayName(FomStandard standard) => standard switch {
        FomStandard.Hla13 => "HLA 1.3",
        FomStandard.Ieee1516_2000 => "IEEE 1516-2000",
        FomStandard.Ieee1516_2010 => "IEEE 1516-2010 (Evolved)",
        FomStandard.Ieee1516_2025 => "IEEE 1516-2025",
        _ => "Unknown",
    };
}
