namespace HLAFomReader.Core;

/// <summary>Counts as the screens and reports write them: "1 attribute", "3 attributes".</summary>
public static class CountText {
    /// <summary>The count and the noun that agrees with it, such as "1 class" or "4 classes".</summary>
    public static string Of(int count, string one, string many) => $"{count} {Noun(count, one, many)}";

    /// <summary>The noun alone, for a count shown separately: <paramref name="one"/> for exactly one.</summary>
    public static string Noun(int count, string one, string many) => count == 1 ? one : many;
}
