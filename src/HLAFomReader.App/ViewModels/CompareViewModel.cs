using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core.Comparison;
using HLAFomReader.Core.Registry;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// The Compare screen: two FOMs, the list of their classes or interactions, and the chosen one beside
/// its counterpart. The comparison follows the choices, so there is nothing to press.
/// </summary>
public sealed class CompareViewModel : ViewModelBase {
    private readonly IFomRepository _repository;
    private readonly IDialogService _dialogs;

    /// <summary>The class last opened of each kind, so switching back returns to it.</summary>
    private readonly Dictionary<ClassKind, string> _opened = new();

    private FomRegistryEntry? _left;
    private FomRegistryEntry? _right;
    private Loaded? _loaded;
    private bool _isActive;
    private int _generation;
    private string? _problem;

    private ClassKind _kind = ClassKind.Object;
    private string _searchText = "";
    private ClassScope _scope = ClassScope.All;
    private bool _isSortedByToCheck;

    private ClassPair? _pair;
    private string? _counterpart;
    private bool _isCounterpartOpen;
    private string _counterpartSearch = "";
    private ComparedClassViewModel? _comparison;

    public CompareViewModel(IFomRepository repository, IDialogService dialogs) {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        SwapCommand = new RelayCommand(Swap, () => HasEnoughSources);
        ExportCommand = new RelayCommand(Export, () => Comparison is { HasMembers: true });
        RegisterCommand = new RelayCommand(() => RegisterRequested?.Invoke(this, EventArgs.Empty));
        SortCommand = new RelayCommand(() => IsSortedByToCheck = !IsSortedByToCheck);
        ChooseCounterpartCommand = new RelayCommand<CounterpartOption>(ChooseCounterpart);
    }

    /// <summary>Raised to show a short message without stopping the user.</summary>
    public event EventHandler<Notice>? NoticeRequested;

    /// <summary>Raised when the user asks to register a FOM from the empty screen.</summary>
    public event EventHandler? RegisterRequested;

    public RelayCommand SwapCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand RegisterCommand { get; }
    public RelayCommand SortCommand { get; }
    public RelayCommand<CounterpartOption> ChooseCounterpartCommand { get; }

    /// <summary>The load in progress, or the last one. Completed when nothing is being read.</summary>
    public Task PendingWork { get; private set; } = Task.CompletedTask;

    // ---- the two FOMs --------------------------------------------------------------------------

    public ObservableCollection<FomRegistryEntry> Sources { get; } = new();

    public bool HasEnoughSources => Sources.Count >= 2;

    public FomRegistryEntry? Left {
        get => _left;
        set => SetPair(value, ReferenceEquals(value, _right) ? _left : _right);
    }

    public FomRegistryEntry? Right {
        get => _right;
        set => SetPair(ReferenceEquals(value, _left) ? _right : _left, value);
    }

    /// <summary>
    /// True while the screen is showing. Reading two FOMs waits for it, so starting the app does not
    /// pay for a comparison nobody has asked to see.
    /// </summary>
    public bool IsActive {
        get => _isActive;
        set {
            if (!SetProperty(ref _isActive, value)) return;
            if (value) LoadIfNeeded();
        }
    }

    /// <summary>Takes the registry's current list, keeping the two chosen files when they are still there.</summary>
    public void RefreshSources(IEnumerable<FomRegistryEntry> entries) {
        // By file rather than by id: reading a file again stores it as a new row.
        var (leftPath, rightPath) = (_left?.FilePath, _right?.FilePath);

        Sources.Clear();
        foreach (var entry in entries) Sources.Add(entry);

        var left = Find(leftPath);
        var right = Find(rightPath);
        left ??= Sources.FirstOrDefault(e => !ReferenceEquals(e, right));
        right ??= Sources.FirstOrDefault(e => !ReferenceEquals(e, left));

        SetPair(left, right);
        OnPropertyChanged(nameof(HasEnoughSources));
        SwapCommand.RaiseCanExecuteChanged();

        FomRegistryEntry? Find(string? path) =>
            path is null ? null : Sources.FirstOrDefault(e => string.Equals(e.FilePath, path, StringComparison.OrdinalIgnoreCase));
    }

    private void Swap() => SetPair(_right, _left);

    private void SetPair(FomRegistryEntry? left, FomRegistryEntry? right) {
        // A list being refilled clears its selection first. That is not a choice.
        if ((left is null || right is null) && HasEnoughSources) return;
        if (ReferenceEquals(left, _left) && ReferenceEquals(right, _right)) return;

        _left = left;
        _right = right;
        OnPropertyChanged(nameof(Left), nameof(Right));

        LoadIfNeeded();
    }

    // ---- reading them --------------------------------------------------------------------------

    /// <summary>Two FOMs that have been read, and how their classes line up.</summary>
    private sealed record Loaded(
        FomRegistryEntry LeftEntry, FomRegistryEntry RightEntry,
        FomDocument LeftDocument, FomDocument RightDocument,
        CompareSide Left, CompareSide Right,
        IReadOnlyList<LayoutConfirmation> Confirmations,
        IReadOnlyDictionary<ClassKind, IReadOnlyList<ClassPair>> Pairs) {
        public FomDocument? DocumentOf(FomRegistryEntry entry) =>
            entry.Id == LeftEntry.Id ? LeftDocument : entry.Id == RightEntry.Id ? RightDocument : null;
    }

    private void LoadIfNeeded() {
        if (!IsActive) return;

        if (_left is not { } left || _right is not { } right) {
            _generation++;
            _loaded = null;
            Problem = null;
            ShowLoaded();
            return;
        }

        if (_loaded is { } loaded && loaded.LeftEntry.Id == left.Id && loaded.RightEntry.Id == right.Id) {
            // Back to the pair on screen before another had finished loading: that one must not land.
            _generation++;
            return;
        }

        PendingWork = LoadAsync(left, right);
    }

    private async Task LoadAsync(FomRegistryEntry left, FomRegistryEntry right) {
        var generation = ++_generation;
        var previous = _loaded;

        using var busy = BeginBusyAfter($"Comparing {left.DisplayName} with {right.DisplayName}");
        try {
            var loaded = await Task.Run(() => Load(left, right, previous)).ConfigureAwait(true);

            // The user has moved on to another pair; its own load will fill the screen.
            if (generation != _generation) return;

            _loaded = loaded;
            Problem = null;
        } catch (Exception ex) {
            if (generation != _generation) return;

            _loaded = null;
            Problem = $"These two FOMs could not be compared. {ex.Message}";
        }

        ShowLoaded();
    }

    private Loaded Load(FomRegistryEntry left, FomRegistryEntry right, Loaded? previous) {
        // Swapping, or changing one of the two, does not read the other again.
        var leftDocument = previous?.DocumentOf(left) ?? _repository.LoadDocument(left.Id);
        var rightDocument = previous?.DocumentOf(right) ?? _repository.LoadDocument(right.Id);
        var (leftName, rightName) = NamesFor(left, right);
        var confirmations = _repository.ListConfirmations(left.Id, right.Id);

        return new Loaded(left, right, leftDocument, rightDocument,
            new CompareSide(leftName, left.DisplayName, new DataTypeResolver(leftDocument)),
            new CompareSide(rightName, right.DisplayName, new DataTypeResolver(rightDocument)),
            confirmations, PairUp(leftDocument, rightDocument, confirmations));
    }

    /// <summary>Lists the classes and the interactions of two FOMs, matched and in the order shown.</summary>
    private static IReadOnlyDictionary<ClassKind, IReadOnlyList<ClassPair>> PairUp(
        FomDocument left, FomDocument right, IReadOnlyList<LayoutConfirmation> confirmations) =>
        Enum.GetValues<ClassKind>().ToDictionary(
            kind => kind,
            kind => (IReadOnlyList<ClassPair>)AttributeMapper.ListPairs(left, right, kind, confirmations: confirmations)
                .OrderBy(p => ClassName.WithoutRoot(p.QualifiedName), StringComparer.OrdinalIgnoreCase)
                .ToList());

    /// <summary>
    /// What to call each FOM: its short name, else its full one, and never the same thing for both.
    /// </summary>
    private static (string Left, string Right) NamesFor(FomRegistryEntry left, FomRegistryEntry right) {
        var (a, b) = (left.ShortName ?? left.DisplayName, right.ShortName ?? right.DisplayName);
        if (a == b) (a, b) = (left.DisplayName, right.DisplayName);
        return a == b ? ($"{a} (first)", $"{b} (second)") : (a, b);
    }

    /// <summary>Why there is no comparison, or null.</summary>
    public string? Problem {
        get => _problem;
        private set => SetProperty(ref _problem, value);
    }

    public bool HasLoaded => _loaded is not null;

    private void ShowLoaded() {
        OnPropertyChanged(nameof(HasLoaded));
        ShowKind();
    }

    // ---- the list of classes -------------------------------------------------------------------

    public ObservableCollection<ComparedClassItem> Classes { get; } = new();
    public ObservableCollection<ClassScopeOption> Scopes { get; } = new();

    public bool IsObjectsShown {
        get => _kind == ClassKind.Object;
        set { if (value) SetKind(ClassKind.Object); }
    }

    public bool IsInteractionsShown {
        get => _kind == ClassKind.Interaction;
        set { if (value) SetKind(ClassKind.Interaction); }
    }

    public string ListHeading => _kind == ClassKind.Object ? "Object Class" : "Interaction";
    public string SearchPrompt => _kind == ClassKind.Object ? "Find a class" : "Find an interaction";

    public string SearchText {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value)) RefreshList(); }
    }

    public ClassScopeOption? SelectedScope {
        get => Scopes.FirstOrDefault(s => s.Scope == _scope);
        set {
            if (value is null || value.Scope == _scope) return;

            _scope = value.Scope;
            OnPropertyChanged();
            RefreshList();
        }
    }

    public bool IsSortedByToCheck {
        get => _isSortedByToCheck;
        private set {
            if (!SetProperty(ref _isSortedByToCheck, value)) return;

            OnPropertyChanged(nameof(SortTooltip));
            RefreshList();
        }
    }

    public string SortTooltip => IsSortedByToCheck ? "Sort by full name" : "Sort by most to check";

    public bool HasNoMatches => HasLoaded && Classes.Count == 0;

    public ComparedClassItem? SelectedClass {
        get => Classes.FirstOrDefault(c => c.Pair == _pair);

        // A list that no longer shows the open class clears its selection. The class stays open.
        set { if (value is not null && value.Pair != _pair) Open(value.Pair); }
    }

    private IReadOnlyList<ClassPair> Pairs =>
        _loaded is { } loaded ? loaded.Pairs[_kind] : Array.Empty<ClassPair>();

    private void SetKind(ClassKind kind) {
        if (_kind == kind) return;

        _kind = kind;
        _searchText = "";
        _scope = ClassScope.All;
        OnPropertyChanged(nameof(IsObjectsShown), nameof(IsInteractionsShown), nameof(ListHeading),
            nameof(SearchPrompt), nameof(SearchText));
        ShowKind();
    }

    /// <summary>Fills the list for the current kind and opens the class last looked at, or the first with something to check.</summary>
    private void ShowKind() {
        RefreshScopes();

        var last = _opened.GetValueOrDefault(_kind);
        Open((last is null ? null : Pairs.FirstOrDefault(p => p.LeftName == last || p.RightName == last))
             ?? Pairs.FirstOrDefault(p => p.ToCheckCount > 0)
             ?? Pairs.FirstOrDefault());
        RefreshList();
    }

    private void RefreshScopes() {
        Scopes.Clear();
        if (HasLoaded) {
            foreach (var scope in Enum.GetValues<ClassScope>())
                Scopes.Add(new ClassScopeOption(scope, $"{LabelFor(scope)} ({Pairs.Count(p => IsIn(p, scope))})"));
        }

        OnPropertyChanged(nameof(SelectedScope));
    }

    private static string LabelFor(ClassScope scope) => scope switch {
        ClassScope.ToCheck => "With Something to Check",
        ClassScope.OnlyLeft => CompareWording.OnlyInLeft,
        ClassScope.OnlyRight => CompareWording.OnlyInRight,
        ClassScope.Same => "Same",
        _ => "All",
    };

    private static bool IsIn(ClassPair pair, ClassScope scope) => scope switch {
        ClassScope.ToCheck => pair.ToCheckCount > 0,
        ClassScope.OnlyLeft => pair.RightName is null,
        ClassScope.OnlyRight => pair.LeftName is null,
        ClassScope.Same => pair is { IsMatched: true, ToCheckCount: 0 },
        _ => true,
    };

    private void RefreshList() {
        var needle = SearchText.Trim();
        var shown = Pairs.Where(p =>
            IsIn(p, _scope) && p.QualifiedName.Contains(needle, StringComparison.OrdinalIgnoreCase));

        // Classes only one FOM has were compared with nothing, so they follow even those with none to check.
        if (IsSortedByToCheck) shown = shown.OrderByDescending(p => p.IsMatched ? p.ToCheckCount : -1);

        Classes.Clear();
        foreach (var pair in shown) Classes.Add(new ComparedClassItem(pair));

        OnPropertyChanged(nameof(SelectedClass), nameof(HasNoMatches));
    }

    // ---- the open class ------------------------------------------------------------------------

    public ComparedClassViewModel? Comparison {
        get => _comparison;
        private set {
            if (!SetProperty(ref _comparison, value)) return;

            OnPropertyChanged(nameof(HasComparison), nameof(OpenName), nameof(OpenQualifiedName), nameof(MatchText),
                nameof(CounterpartName), nameof(CounterpartQualifiedName), nameof(CounterpartPrompt), nameof(Summary));
            ExportCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasComparison => Comparison is not null;

    public string OpenName => ClassName.Leaf(OpenQualifiedName);
    public string OpenQualifiedName => _pair?.QualifiedName ?? "";

    /// <summary>The words between the class and its counterpart.</summary>
    public string MatchText =>
        _counterpart is null ? "compare with"
        : _pair is { IsMatched: true } pair && _counterpart == pair.RightName ? "matched by name with"
        : "compared with";

    public string CounterpartName =>
        _counterpart is not null ? ClassName.Leaf(_counterpart) : $"Choose from {OtherSide?.Name}";

    public string? CounterpartQualifiedName => _counterpart;

    /// <summary>Why there is no comparison yet, when the other FOM has no such class; otherwise empty.</summary>
    public string Summary =>
        Comparison is not { IsCompared: false } comparison ? ""
        : $"{OtherSide?.Name} has no {(_kind == ClassKind.Object ? "class" : "interaction")} with the same full name. {comparison.Summary}";

    /// <summary>The FOM the counterpart comes from: the second, unless only the second has this class.</summary>
    private CompareSide? OtherSide => IsOpenFromRight ? _loaded?.Left : _loaded?.Right;

    private bool IsOpenFromRight => _pair is { LeftName: null };

    private void Open(ClassPair? pair) {
        _pair = pair;
        if (pair is not null) _opened[_kind] = pair.QualifiedName;

        Compare(pair is { IsMatched: true } ? pair.RightName : null);
        OnPropertyChanged(nameof(SelectedClass));
    }

    private void Compare(string? counterpart) {
        _counterpart = counterpart;
        IsCounterpartOpen = false;

        if (_loaded is not { } loaded || _pair is not { } pair) {
            Comparison = null;
            return;
        }

        var comparison = new ComparedClassViewModel(BuildMap(loaded, pair), loaded.Left, loaded.Right);
        comparison.PropertyChanged += (_, _) => ExportCommand.RaiseCanExecuteChanged();
        comparison.Answered += OnAnswered;
        Comparison = comparison;
    }

    private AttributeDataMap BuildMap(Loaded loaded, ClassPair pair) {
        var map = AttributeMapper.BuildForClasses(loaded.LeftDocument, loaded.RightDocument,
            IsOpenFromRight ? _counterpart : pair.LeftName,
            IsOpenFromRight ? pair.RightName : _counterpart,
            kind: _kind, confirmations: loaded.Confirmations);
        map.LeftLabel = loaded.Left.FullName;
        map.RightLabel = loaded.Right.FullName;
        return map;
    }

    /// <summary>Stores what the user found out, and applies it wherever the same two types meet.</summary>
    private void OnAnswered(object? sender, LayoutAnswer answer) {
        if (_loaded is not { } loaded || _pair is not { } pair || !ReferenceEquals(sender, Comparison)) return;

        var (left, right) = (loaded.LeftEntry.Id, loaded.RightEntry.Id);
        try {
            if (answer.IsSame is { } isSame)
                _repository.SaveConfirmation(left, right, new LayoutConfirmation(answer.Pair, isSame, DateTime.UtcNow));
            else
                _repository.RemoveConfirmation(left, right, answer.Pair);

            var confirmations = _repository.ListConfirmations(left, right);
            loaded = loaded with {
                Confirmations = confirmations,
                Pairs = PairUp(loaded.LeftDocument, loaded.RightDocument, confirmations),
            };
        } catch (Exception ex) {
            _dialogs.ShowError("Your Answer Could Not Be Saved", "Nothing has changed. Try again.", ErrorDetails.Of(ex));
            return;
        }

        _loaded = loaded;
        _pair = Pairs.First(p => p.LeftName == pair.LeftName && p.RightName == pair.RightName);
        Comparison!.Update(BuildMap(loaded, _pair));
        RefreshScopes();
        RefreshList();

        // Another pair on its way, or this one swapped, may have been read without the answer.
        LoadIfNeeded();
    }

    // ---- choosing another counterpart ----------------------------------------------------------

    public ObservableCollection<CounterpartOption> Counterparts { get; } = new();

    public string CounterpartPrompt => $"Find in {OtherSide?.Name}";

    public bool IsCounterpartOpen {
        get => _isCounterpartOpen;
        set {
            if (!SetProperty(ref _isCounterpartOpen, value) || !value) return;

            _counterpartSearch = "";
            OnPropertyChanged(nameof(CounterpartSearch));
            RefreshCounterparts();
        }
    }

    public string CounterpartSearch {
        get => _counterpartSearch;
        set { if (SetProperty(ref _counterpartSearch, value)) RefreshCounterparts(); }
    }

    public bool HasNoCounterparts => Counterparts.Count == 0;

    private void RefreshCounterparts() {
        var needle = CounterpartSearch.Trim();

        Counterparts.Clear();
        foreach (var name in Pairs
                     .Select(p => IsOpenFromRight ? p.LeftName : p.RightName)
                     .OfType<string>()
                     .Where(name => name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(ClassName.Leaf, StringComparer.OrdinalIgnoreCase)) {
            Counterparts.Add(new CounterpartOption(name));
        }

        OnPropertyChanged(nameof(HasNoCounterparts));
    }

    private void ChooseCounterpart(CounterpartOption? option) {
        if (option is not null) Compare(option.QualifiedName);
    }

    // ---- export --------------------------------------------------------------------------------

    private void Export() {
        if (_loaded is not { } loaded || Comparison is not { HasMembers: true } comparison) return;

        var map = comparison.Map;
        var classes = new[] { map.LeftClassName, map.RightClassName }.OfType<string>().Select(ClassName.Leaf);
        var suggested = $"{string.Join("-to-", classes)}-{(map.Kind == ClassKind.Object ? "attributes" : "parameters")}.xlsx";

        var saved = ExcelExport.Save(_dialogs, suggested, path => AttributePairExporter.WriteXlsx(
            AttributePairExporter.Build(map, comparison.ShownRows, loaded.LeftDocument, loaded.RightDocument), path));

        if (saved is not null) NoticeRequested?.Invoke(this, saved);
    }
}
