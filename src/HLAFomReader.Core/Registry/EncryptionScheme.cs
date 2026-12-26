namespace HLAFomReader.Core.Registry;

/// <summary>How a password-protected registry database is encrypted.</summary>
public enum EncryptionScheme {
    /// <summary>
    /// AEGIS-256, keyed through Argon2id, which makes each password guess cost real memory as well
    /// as time. The scheme for new passwords unless the user picks otherwise.
    /// </summary>
    Aegis256,

    /// <summary>
    /// SQLCipher 4 with its default settings (AES-256, keyed through PBKDF2). What earlier builds
    /// wrote, and what other SQLCipher tools can open.
    /// </summary>
    /// <remarks>
    /// Both schemes authenticate every page, so a changed or damaged page is refused rather than read.
    /// </remarks>
    SqlCipher,
}
