using System;
using System.Linq;
using HLAFomReader.Core.Comparison;

namespace HLAFomReader.App.ViewModels;

/// <summary>The words and colours the Compare screen uses for its results.</summary>
public static class CompareWording {
    public const string OnlyInLeft = "Only in A";
    public const string OnlyInRight = "Only in B";

    private const string CouldNotConfirm = "Could Not Confirm";

    public static string Label(CompareFilter filter) => filter switch {
        CompareFilter.Difference => "Difference",
        CompareFilter.Unconfirmed => CouldNotConfirm,
        CompareFilter.OnlyLeft => OnlyInLeft,
        CompareFilter.OnlyRight => OnlyInRight,
        CompareFilter.Same => "Same",
        _ => "All",
    };

    public static CompareTone Tone(CompareFilter filter) => filter switch {
        CompareFilter.Difference => CompareTone.Warning,
        CompareFilter.OnlyLeft => CompareTone.OnlyLeft,
        CompareFilter.OnlyRight => CompareTone.OnlyRight,
        CompareFilter.Same => CompareTone.Muted,
        _ => CompareTone.Normal,
    };

    /// <summary>True when <paramref name="filter"/> lists the row. A row can be in more than one.</summary>
    public static bool IsIn(AttributeMapRow row, CompareFilter filter) => filter switch {
        CompareFilter.Difference => IsDifferent(row),
        CompareFilter.Unconfirmed => row.Status == AttributeMapStatus.Unconfirmed,
        CompareFilter.OnlyLeft => row.Status == AttributeMapStatus.OnlyInLeft,
        CompareFilter.OnlyRight => row.Status == AttributeMapStatus.OnlyInRight,
        CompareFilter.Same => HasSameLayout(row) && !IsDifferent(row),
        _ => true,
    };

    /// <summary>A renamed type or a moved member still has the same layout.</summary>
    public static bool HasSameLayout(AttributeMapRow row) =>
        row.Status is AttributeMapStatus.Same or AttributeMapStatus.Renamed or AttributeMapStatus.Moved;

    private static bool IsDifferent(AttributeMapRow row) =>
        row.Status == AttributeMapStatus.DataTypeChanged || row.OtherDifferences.Count > 0;

    /// <summary>Where a row stands in the list: what needs work first. An answer does not move the row it is about.</summary>
    public static int Rank(AttributeMapRow row) => row switch {
        { OpenPair: not null } => 1,
        { Status: AttributeMapStatus.DataTypeChanged } => 0,
        { Status: AttributeMapStatus.OnlyInLeft } => 2,
        { Status: AttributeMapStatus.OnlyInRight } => 3,
        _ => IsDifferent(row) ? 4 : 5,
    };

    public static CompareTone Tone(AttributeMapRow row) => row.Status switch {
        AttributeMapStatus.DataTypeChanged => CompareTone.Warning,
        AttributeMapStatus.OnlyInLeft => CompareTone.OnlyLeft,
        AttributeMapStatus.OnlyInRight => CompareTone.OnlyRight,
        AttributeMapStatus.Unconfirmed => CompareTone.Normal,
        _ => CompareTone.Muted,
    };

    /// <summary>Everything that differs about a row, such as "Layout, Ownership".</summary>
    public static string Result(AttributeMapRow row) {
        var parts = row.OtherDifferences.Select(d => d.Name);
        if (LayoutResult(row) is { } layout) parts = parts.Prepend(layout);

        return string.Join(", ", parts) is { Length: > 0 } result ? result : "Same";
    }

    /// <summary>The same for a narrow column, where whether the layout is known matters more than the rest.</summary>
    public static string ShortResult(AttributeMapRow row) => row switch {
        { Status: AttributeMapStatus.Unpaired } => "",
        { OpenPair: not null } => LayoutResult(row)!,
        _ => Result(row),
    };

    private static string? LayoutResult(AttributeMapRow row) => row switch {
        { Confirmation: { } answer } => answer.IsSame ? "Confirmed Same" : "Confirmed Different",
        { Status: AttributeMapStatus.Unpaired } => "Not Compared Yet",
        { Status: AttributeMapStatus.DataTypeChanged } => "Layout",
        { Status: AttributeMapStatus.Unconfirmed } => CouldNotConfirm,
        { Status: AttributeMapStatus.OnlyInLeft } => OnlyInLeft,
        { Status: AttributeMapStatus.OnlyInRight } => OnlyInRight,
        _ => null,
    };

    /// <summary>One differing detail, in words.</summary>
    public static DetailLine Line(DetailDifference difference) =>
        new(difference.Name, Say(difference.Left), Say(difference.Right));

    /// <summary>The meaning of a value the FOM file writes as a keyword; anything else as it is.</summary>
    public static string Say(string value) => value switch {
        "PublishSubscribe" => "Publish and subscribe",
        "Publish" => "Publish only",
        "Subscribe" => "Subscribe only",
        "Neither" => "Not shared",
        "DivestAcquire" => "Can be handed over",
        "Divest" => "Can be given up",
        "Acquire" => "Can be taken over",
        "NoTransfer" => "Cannot be handed over",
        OmtNormalizer.BestEffortTransportation => "Best effort",
        OmtNormalizer.ReliableTransportation => "Reliable",
        OmtNormalizer.ReceiveOrder => "As received",
        OmtNormalizer.TimeStampOrder => "By timestamp",
        _ when value.Equals("Static", StringComparison.OrdinalIgnoreCase) => "Once, then on request",
        _ when value.Equals("Conditional", StringComparison.OrdinalIgnoreCase) => "When a condition is met",
        _ when value.Equals("Periodic", StringComparison.OrdinalIgnoreCase) => "At regular intervals",
        _ => value,
    };
}
