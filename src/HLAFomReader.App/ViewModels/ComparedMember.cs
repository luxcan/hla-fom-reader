using HLAFomReader.Core.Comparison;

namespace HLAFomReader.App.ViewModels;

/// <summary>One attribute or parameter in the list.</summary>
/// <param name="Left">Its type in the first FOM, or a dash.</param>
/// <param name="Right">Its type in the second FOM, or a dash.</param>
public sealed record ComparedMember(string Name, string Left, string Right, AttributeMapRow Row) {
    /// <summary>What differs, cut to what matters most.</summary>
    public string Result => CompareWording.ShortResult(Row);

    /// <summary>Everything that differs.</summary>
    public string FullResult => CompareWording.Result(Row);

    public CompareTone Tone => CompareWording.Tone(Row);

    /// <summary>True when the two types need a conversion, so both are marked.</summary>
    public bool IsLayoutDifferent => Row.Status == AttributeMapStatus.DataTypeChanged;

    /// <summary>What a screen reader says for the row.</summary>
    public string Description => $"{Name}, {Left}, {Right}, {FullResult}";
}
