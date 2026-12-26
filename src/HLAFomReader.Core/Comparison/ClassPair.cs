namespace HLAFomReader.Core.Comparison;

/// <summary>One class or interaction in either FOM, matched to its namesake in the other when there is one.</summary>
/// <param name="LeftName">Qualified name in FOM A, or null when only B has it.</param>
/// <param name="RightName">Qualified name in FOM B, or null when only A has it.</param>
/// <param name="ToCheckCount">
/// Members whose layout is not known to be the same. Zero for a class only one side has, which has
/// been compared against nothing.
/// </param>
public sealed record ClassPair(string? LeftName, string? RightName, int ToCheckCount) {
    /// <summary>True when both FOMs have it.</summary>
    public bool IsMatched => LeftName is not null && RightName is not null;

    /// <summary>The qualified name, in A's spelling when A has it.</summary>
    public string QualifiedName => LeftName ?? RightName ?? "";
}
