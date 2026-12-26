using HLAFomReader.App.Infrastructure;

namespace HLAFomReader.App.ViewModels;

/// <summary>One filter above the list of attributes, with how many it shows.</summary>
public sealed class CompareFilterOption : ObservableObject {
    private bool _isActive;

    public CompareFilterOption(CompareFilter filter, int count) {
        Filter = filter;
        Count = count;
    }

    public CompareFilter Filter { get; }
    public string Label => CompareWording.Label(Filter);
    public int Count { get; }
    public CompareTone Tone => CompareWording.Tone(Filter);

    public bool IsActive {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
