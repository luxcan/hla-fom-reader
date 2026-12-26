using System;

namespace HLAFomReader.Core.Registry;

/// <summary>The names the screens use for each <see cref="EncryptionScheme"/>.</summary>
public static class EncryptionSchemeExtensions {
    /// <summary>The scheme's name as the user sees it, such as "AEGIS-256".</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scheme"/> is not a defined value.</exception>
    public static string DisplayName(this EncryptionScheme scheme) => scheme switch {
        EncryptionScheme.Aegis256 => "AEGIS-256",
        EncryptionScheme.SqlCipher => "SQLCipher",
        _ => throw new ArgumentOutOfRangeException(nameof(scheme), scheme, "Unknown encryption scheme."),
    };
}
