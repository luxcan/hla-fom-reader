using System;
using HLAFomReader.Core.Registry;

namespace HLAFomReader.App.Views;

/// <summary>What the password window asks for.</summary>
/// <param name="Title">The question or action, as a heading.</param>
/// <param name="Action">The button that goes ahead.</param>
public sealed record PasswordRequest(string Title, string Action) {
    /// <summary>What the user should know first, or empty.</summary>
    public string Message { get; init; } = "";

    /// <summary>The label of the box for the password in force, or null when there is none to ask for.</summary>
    public string? CurrentLabel { get; init; }

    /// <summary>The label of the box for a new password, or null when none is being chosen.</summary>
    public string? NewLabel { get; init; }

    /// <summary>True when the new password may be left blank, to keep the current one.</summary>
    public bool CanKeepCurrent { get; init; }

    /// <summary>The encryption offered first, or null when there is no choice of one.</summary>
    public EncryptionScheme? Scheme { get; init; }

    /// <summary>Checks the current password while the window is still open, or null to take it as it is.</summary>
    public Func<string, bool>? Accepts { get; init; }

    public string Cancel { get; init; } = "Cancel";

    /// <summary>True to offer opening another registry file instead.</summary>
    public bool OffersAnotherFile { get; init; }

    public bool IsDestructive { get; init; }
}

/// <summary>The answers from the password window.</summary>
/// <param name="Current">The password in force, or empty when it was not asked for.</param>
/// <param name="New">The new password. Empty when none was asked for, or the current one is kept.</param>
/// <param name="WantsAnotherFile">True when the user chose to open another file instead of answering.</param>
public sealed record PasswordEntry(string Current, string New, EncryptionScheme Scheme, bool WantsAnotherFile = false);
