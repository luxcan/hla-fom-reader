namespace HLAFomReader.App.ViewModels;

/// <summary>Which of a class's attributes or parameters are listed.</summary>
public enum CompareFilter {
    All = 0,

    /// <summary>Both FOMs have it, and its layout or another detail such as its ownership is not the same.</summary>
    Difference,

    /// <summary>The files do not say enough to compare the layouts.</summary>
    Unconfirmed,
    OnlyLeft,
    OnlyRight,

    /// <summary>Nothing about it differs.</summary>
    Same,
}
