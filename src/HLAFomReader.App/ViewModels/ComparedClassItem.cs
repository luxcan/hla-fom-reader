using HLAFomReader.Core.Comparison;

namespace HLAFomReader.App.ViewModels;

/// <summary>One class or interaction in the list on the left of the Compare screen.</summary>
public sealed class ComparedClassItem {
    public ComparedClassItem(ClassPair pair) {
        Pair = pair;
        Badge = pair.IsMatched
            ? pair.ToCheckCount == 0 ? "None" : pair.ToCheckCount.ToString(System.Globalization.CultureInfo.CurrentCulture)
            : pair.LeftName is null ? CompareWording.OnlyInRight : CompareWording.OnlyInLeft;
        Tone = pair switch {
            { IsMatched: true, ToCheckCount: 0 } => CompareTone.Muted,
            { IsMatched: true } => CompareTone.Warning,
            { RightName: null } => CompareTone.OnlyLeft,
            _ => CompareTone.OnlyRight,
        };
    }

    public ClassPair Pair { get; }

    public string Name => ClassName.Leaf(Pair.QualifiedName);
    public string Parent => ClassName.Parent(Pair.QualifiedName);

    /// <summary>How many members to check, or which FOM it is only in.</summary>
    public string Badge { get; }

    public CompareTone Tone { get; }

    /// <summary>What a screen reader says for the row.</summary>
    public string Description => Pair.IsMatched ? $"{Name}, {Parent}, to check: {Badge}" : $"{Name}, {Parent}, {Badge}";
}

/// <summary>Splits a dotted class name for display.</summary>
public static class ClassName {
    public static string Leaf(string qualifiedName) => qualifiedName[(qualifiedName.LastIndexOf('.') + 1)..];

    /// <summary>
    /// The name to sort by. HLA 1.3 and IEEE 1516 call the root differently, which would otherwise
    /// put a class only one FOM has far from its neighbours.
    /// </summary>
    public static string WithoutRoot(string qualifiedName) => qualifiedName[(qualifiedName.IndexOf('.') + 1)..];

    /// <summary>The class it is in, as a line under its name.</summary>
    public static string Parent(string qualifiedName) {
        var dot = qualifiedName.LastIndexOf('.');
        return dot < 0 ? "Top level" : $"In {Leaf(qualifiedName[..dot])}";
    }
}

/// <summary>Which classes the list shows.</summary>
public enum ClassScope {
    All = 0,
    ToCheck,
    OnlyLeft,
    OnlyRight,
    Same,
}

/// <summary>One choice of <see cref="ClassScope"/>, with how many classes it shows in its label.</summary>
public sealed record ClassScopeOption(ClassScope Scope, string Label);

/// <summary>A class of the other FOM that the open one can be compared with.</summary>
public sealed record CounterpartOption(string QualifiedName) {
    public string Name => ClassName.Leaf(QualifiedName);
    public string Parent => ClassName.Parent(QualifiedName);
}
