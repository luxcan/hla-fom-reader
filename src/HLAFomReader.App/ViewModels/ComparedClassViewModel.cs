using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core;
using HLAFomReader.Core.Comparison;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// One class or interaction beside its counterpart: the filters, the list and the panel that explains
/// the selected row. A new one is made for every pair, so nothing carries over from the last.
/// </summary>
public sealed class ComparedClassViewModel : ObservableObject {
    private const string NoType = "–";

    private readonly CompareSide _left;
    private readonly CompareSide _right;
    private readonly Stack<TypeLink> _openTypes = new();

    private AttributeDataMap _map;
    private CompareDetailBuilder _details;
    private CompareFilterOption? _filter;
    private string _searchText = "";
    private ComparedMember? _selected;
    private CompareDetail? _detail;

    public ComparedClassViewModel(AttributeDataMap map, CompareSide left, CompareSide right) {
        _map = map;
        _left = left;
        _right = right;
        _details = new CompareDetailBuilder(left, right, map);
        ClassDetails = map.ClassDifferences.Select(CompareWording.Line).ToList();

        OpenTypeCommand = new RelayCommand<TypeLink>(OpenType);
        BackCommand = new RelayCommand(GoBack);
        MarkSameCommand = new RelayCommand(() => Answer(isSame: true));
        MarkDifferentCommand = new RelayCommand(() => Answer(isSame: false));
        UndoAnswerCommand = new RelayCommand(() => Answer(isSame: null));

        BuildFilters(CompareFilter.All);
        Refresh();
    }

    /// <summary>Raised when the user says what a layout the files leave open turned out to be, or takes that back.</summary>
    public event EventHandler<LayoutAnswer>? Answered;

    public AttributeDataMap Map => _map;

    /// <summary>The filters that list something, or none while there is nothing to compare with.</summary>
    public IReadOnlyList<CompareFilterOption> Filters { get; private set; } = Array.Empty<CompareFilterOption>();

    public bool IsCompared => Map.ComparesBothSides;

    private bool IsObject => Map.Kind == ClassKind.Object;
    private string MemberNoun => IsObject ? "attribute" : "parameter";
    private string ClassNoun => IsObject ? "class" : "interaction";

    /// <summary>What the class has, for one that is not compared yet. A comparison speaks for itself.</summary>
    public string Summary {
        get {
            if (IsCompared) return "";

            var total = Map.Rows.Count;
            return total == 0
                ? $"This {ClassNoun} has no {MemberNoun}s."
                : $"This {ClassNoun} has {CountText.Of(total, MemberNoun, MemberNoun + "s")}{(total > 1 ? ", including inherited ones" : "")}.";
        }
    }

    public string SearchPrompt => IsObject ? "Find an attribute or type" : "Find a parameter or type";

    public string SearchText {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value)) Refresh(); }
    }

    public string MemberHeading => IsObject ? "Attribute" : "Parameter";

    /// <summary>What the two FOMs are called in sentences.</summary>
    public string LeftName => _left.Name;
    public string RightName => _right.Name;

    /// <summary>What the two FOMs are registered as, behind the letters that head their columns.</summary>
    public string LeftFullName => _left.FullName;
    public string RightFullName => _right.FullName;

    // ---- details of the class itself -----------------------------------------------------------

    public IReadOnlyList<DetailLine> ClassDetails { get; }

    public bool HasClassDetails => _filter?.Filter == CompareFilter.Difference && ClassDetails.Count > 0;

    public string ClassDetailsTitle => $"{(IsObject ? "Class" : "Interaction")} Details That Differ ({ClassDetails.Count})";

    // ---- the list ------------------------------------------------------------------------------

    /// <summary>The rows on screen, what needs work first.</summary>
    public IReadOnlyList<ComparedMember> Members { get; private set; } = Array.Empty<ComparedMember>();

    /// <summary>The rows on screen, in the order shown. This is what Export writes.</summary>
    public IReadOnlyList<AttributeMapRow> ShownRows => Members.Select(m => m.Row).ToList();

    public bool HasMembers => Members.Count > 0;

    public string EmptyText {
        get {
            if (HasMembers) return "";

            if (Map.Rows.Count > 0 && SearchText.Trim().Length > 0) {
                return _filter is null or { Filter: CompareFilter.All }
                    ? "Nothing matches. Clear the search."
                    : "Nothing matches. Clear the search or choose another filter.";
            }

            // The only filter without rows is Difference, for a class whose own details are all that differ.
            return HasClassDetails ? "" : $"Neither {ClassNoun} has any {MemberNoun}s.";
        }
    }

    public ComparedMember? Selected {
        get => _selected;
        set {
            if (!SetProperty(ref _selected, value)) return;

            _openTypes.Clear();
            ShowDetail();
        }
    }

    // ---- the panel -----------------------------------------------------------------------------

    public CompareDetail? Detail {
        get => _detail;
        private set {
            if (SetProperty(ref _detail, value)) OnPropertyChanged(nameof(HasDetail));
        }
    }

    public bool HasDetail => Detail is not null;

    public RelayCommand<TypeLink> OpenTypeCommand { get; }
    public RelayCommand BackCommand { get; }

    private void OpenType(TypeLink? link) {
        if (link is null) return;

        _openTypes.Push(link);
        ShowDetail();
    }

    private void GoBack() {
        if (_openTypes.TryPop(out _)) ShowDetail();
    }

    private void ShowDetail() {
        if (Selected is not { } selected) {
            Detail = null;
            return;
        }

        Detail = _openTypes.TryPeek(out var open)
            ? CompareDetailBuilder.DescribeType(open, _openTypes.Skip(1).FirstOrDefault()?.TypeName ?? selected.Name)
            : _details.Describe(selected.Row);
    }

    // ---- answering what the files leave open ---------------------------------------------------

    public RelayCommand MarkSameCommand { get; }
    public RelayCommand MarkDifferentCommand { get; }
    public RelayCommand UndoAnswerCommand { get; }

    private void Answer(bool? isSame) {
        if (Detail?.Confirmation is { } prompt) Answered?.Invoke(this, new LayoutAnswer(prompt.Pair, isSame));
    }

    /// <summary>
    /// Shows the same class compared again after an answer. The filter and search stay, and so does the
    /// selected row; when the answer took it off the list, the next one still there is selected. When it
    /// left nothing to list, every row the search finds is.
    /// </summary>
    public void Update(AttributeDataMap map) {
        var before = Members.TakeWhile(m => !ReferenceEquals(m, Selected)).Select(m => m.Row).ToList();
        var filter = _filter?.Filter ?? CompareFilter.All;

        _map = map;
        _details = new CompareDetailBuilder(_left, _right, map);

        var listed = map.Rows.Where(r => CompareWording.IsIn(r, filter) && Matches(r, SearchText.Trim())).ToList();
        BuildFilters(listed.Count > 0 ? filter : CompareFilter.All);
        Refresh(before.Count(row => listed.Any(r => IsSameMember(r, row))));
    }

    // ---- filtering -----------------------------------------------------------------------------

    private void BuildFilters(CompareFilter chosen) {
        foreach (var option in Filters) option.PropertyChanged -= OnFilterChanged;

        Filters = !IsCompared
            ? Array.Empty<CompareFilterOption>()
            : Enum.GetValues<CompareFilter>()
                .Select(f => new CompareFilterOption(f, CountOf(f)))
                .Where(o => o.Filter == CompareFilter.All || o.Count > 0)
                .ToList();

        _filter = Filters.FirstOrDefault(o => o.Filter == chosen) ?? Filters.FirstOrDefault();
        if (_filter is not null) _filter.IsActive = true;

        foreach (var option in Filters) option.PropertyChanged += OnFilterChanged;
        OnPropertyChanged(nameof(Filters));
    }

    private void OnFilterChanged(object? sender, PropertyChangedEventArgs e) {
        if (sender is not CompareFilterOption { IsActive: true } chosen || ReferenceEquals(chosen, _filter)) return;

        _filter = chosen;
        foreach (var option in Filters) option.IsActive = ReferenceEquals(option, chosen);

        Refresh();
    }

    private int CountOf(CompareFilter filter) =>
        Map.Rows.Count(r => CompareWording.IsIn(r, filter)) + (filter == CompareFilter.Difference ? ClassDetails.Count : 0);

    /// <param name="fallback">Where to select a row when the selected one is no longer listed.</param>
    private void Refresh(int fallback = 0) {
        var needle = SearchText.Trim();
        var previous = Selected?.Row;

        Members = Map.Rows
            .Where(r => (_filter is null || CompareWording.IsIn(r, _filter.Filter)) && Matches(r, needle))
            .OrderBy(CompareWording.Rank)
            .Select(r => new ComparedMember(r.AttributeName, r.LeftDataType ?? NoType, r.RightDataType ?? NoType, r))
            .ToList();
        OnPropertyChanged(nameof(Members), nameof(HasMembers), nameof(EmptyText), nameof(HasClassDetails));

        // The first row otherwise, so the panel is never idle.
        Selected = Members.FirstOrDefault(m => previous is not null && IsSameMember(m.Row, previous))
                   ?? Members.ElementAtOrDefault(Math.Min(fallback, Members.Count - 1));
    }

    private static bool IsSameMember(AttributeMapRow a, AttributeMapRow b) =>
        a.AttributeName == b.AttributeName && a.RightAttributeName == b.RightAttributeName
        && a.LeftDeclaredInQualified == b.LeftDeclaredInQualified && a.RightDeclaredInQualified == b.RightDeclaredInQualified;

    private static bool Matches(AttributeMapRow row, string needle) =>
        needle.Length == 0
        || new[] { row.AttributeName, row.RightAttributeName, row.LeftDataType, row.RightDataType }
            .Any(text => text?.Contains(needle, StringComparison.OrdinalIgnoreCase) == true);
}

/// <summary>What the user says about a pair of layouts the files leave open.</summary>
/// <param name="IsSame">Whether the two are laid out the same way, or null to take the answer back.</param>
public sealed record LayoutAnswer(LayoutPairKey Pair, bool? IsSame);
