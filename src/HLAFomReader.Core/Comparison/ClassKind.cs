namespace HLAFomReader.Core.Comparison;

/// <summary>Which of a FOM's two class trees is being compared.</summary>
public enum ClassKind {
    /// <summary>Object classes, whose members are attributes.</summary>
    Object = 0,

    /// <summary>Interactions, whose members are parameters.</summary>
    Interaction = 1,
}
