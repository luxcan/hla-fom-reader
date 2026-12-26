using System;
using System.Collections.Generic;
using HLAFomReader.Core.Comparison;

namespace HLAFomReader.App.ViewModels;

/// <summary>What the panel beside the list says about one member, or about a type opened from it.</summary>
public sealed class CompareDetail {
    /// <summary>The result, or for an opened type, whose type it is.</summary>
    public required string Status { get; init; }

    public CompareTone Tone { get; init; }

    public required string Name { get; init; }

    /// <summary>One or two sentences saying what differs, or what an opened type is.</summary>
    public required string Explanation { get; init; }

    public IReadOnlyList<CompareDetailSide> Sides { get; init; } = Array.Empty<CompareDetailSide>();

    /// <summary>Delivery, ownership and the like, where the two FOMs disagree.</summary>
    public IReadOnlyList<DetailLine> OtherDetails { get; init; } = Array.Empty<DetailLine>();

    /// <summary>True when those details are all that differs, so the panel leads with them.</summary>
    public bool LeadsWithOtherDetails { get; init; }

    public bool ShowsOtherDetailsFirst => OtherDetails.Count > 0 && LeadsWithOtherDetails;
    public bool ShowsOtherDetailsLast => OtherDetails.Count > 0 && !LeadsWithOtherDetails;

    /// <summary>Set when the files do not say enough, and the user can say what they found out.</summary>
    public ConfirmationPrompt? Confirmation { get; init; }

    /// <summary>What "Back" returns to, or null when nothing was opened.</summary>
    public string? BackTo { get; init; }
}

/// <summary>Asks for the answer the files do not give, or shows the one that was given.</summary>
/// <param name="Pair">The two layouts it is about.</param>
/// <param name="Covers">Where else the answer applies.</param>
/// <param name="IsAnswered">True once there is an answer, which can then be undone.</param>
public sealed record ConfirmationPrompt(LayoutPairKey Pair, string Title, string Covers, bool IsAnswered);

/// <summary>One FOM's half of the panel.</summary>
public sealed class CompareDetailSide {
    public required string Heading { get; init; }

    /// <summary>The type's name; null for an opened type, whose name is already the title.</summary>
    public string? TypeName { get; init; }

    /// <summary>Set when the type can be opened.</summary>
    public TypeLink? TypeLink { get; init; }

    public string About { get; init; } = "";

    public IReadOnlyList<CompareField> Fields { get; init; } = Array.Empty<CompareField>();

    /// <summary>How many fields were left out, in words, or empty.</summary>
    public string More { get; init; } = "";
}

/// <summary>One field of a record, or one value of an enumeration.</summary>
/// <param name="IsHighlighted">True when this is a field that differs, or could not be confirmed.</param>
/// <param name="Link">Set when the field's type can be opened.</param>
public sealed record CompareField(string Name, string Value, bool IsHighlighted, TypeLink? Link) {
    /// <summary>What a screen reader adds to the name, so the highlight is not a colour alone.</summary>
    public string Description => IsHighlighted ? $"{Value}, check this field" : Value;
}

/// <summary>A type in one of the two FOMs that the panel can open.</summary>
public sealed record TypeLink(CompareSide Side, string TypeName);

/// <summary>One detail and what each FOM says about it.</summary>
public sealed record DetailLine(string Name, string Left, string Right);
