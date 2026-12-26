using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core.Registry;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// The Explore screen: one registered FOM, its classes, interactions, data types and smaller tables,
/// each opened as a page.
/// </summary>
/// <remarks>
/// It works from the stored copy, so it opens whether or not the FOM's file is still there.
/// </remarks>
public sealed class FomDetailViewModel : ViewModelBase {
    private readonly IFomRepository _repository;
    private readonly IDialogService _dialogs;

    /// <summary>The item last opened in each list, so switching back returns to it.</summary>
    private readonly Dictionary<ExplorerKind, ExplorerItem> _opened = new();

    /// <summary>Where each opened type was opened from, latest on top.</summary>
    private readonly Stack<Visited> _visited = new();

    private ExplorerCatalog? _catalog;
    private ExplorerKindOption _kind;
    private ExplorerItem? _open;
    private ExplorerPage? _page;
    private string _searchText = "";

    public FomDetailViewModel(IFomRepository repository, IDialogService dialogs, FomRegistryEntry entry) {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));

        Kinds = new[] {
            new ExplorerKindOption(ExplorerKind.ObjectClasses, "Object Classes"),
            new ExplorerKindOption(ExplorerKind.Interactions, "Interactions"),
            new ExplorerKindOption(ExplorerKind.DataTypes, "Data Types"),
            new ExplorerKindOption(ExplorerKind.Other, "Other"),
        };
        _kind = Kinds[0];
        _kind.IsActive = true;
        foreach (var kind in Kinds) kind.PropertyChanged += OnKindChanged;

        ExportHierarchyCommand = new RelayCommand(ExportHierarchy, () => Document is not null);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));
        OpenTypeCommand = new RelayCommand<string>(OpenType);
        BackCommand = new RelayCommand(GoBack);

        Load();
    }

    /// <summary>Raised when the user asks to go back to the registry list.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Raised to show a short message without stopping the user.</summary>
    public event EventHandler<Notice>? NoticeRequested;

    public FomRegistryEntry Entry { get; }

    /// <summary>The FOM being explored, or null when its stored copy could not be read.</summary>
    public FomDocument? Document { get; private set; }

    public string Title => Entry.DisplayName;

    public RelayCommand ExportHierarchyCommand { get; }
    public RelayCommand CloseCommand { get; }

    /// <summary>Opens a data type of this FOM by name.</summary>
    public RelayCommand<string> OpenTypeCommand { get; }

    public RelayCommand BackCommand { get; }

    // ---- the list ------------------------------------------------------------------------------

    public IReadOnlyList<ExplorerKindOption> Kinds { get; }

    public ObservableCollection<ExplorerItem> Items { get; } = new();

    /// <summary>What a screen reader calls the list.</summary>
    public string ListName => _kind.Label;

    public bool HasNoMatches => Document is not null && Items.Count == 0;

    public string EmptyListText => SearchText.Trim().Length > 0
        ? "Nothing matches. Clear the search."
        : "This FOM has none.";

    /// <summary>Finds a name in all four lists at once; the number beside each says where the matches are.</summary>
    public string SearchText {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value ?? "")) RefreshList(); }
    }

    public ExplorerItem? SelectedItem {
        get => _open is not null && Items.Contains(_open) ? _open : null;

        // A list that no longer shows the open item clears its selection. The item stays open.
        set { if (value is not null && value != _open) Choose(value); }
    }

    // ---- the open item -------------------------------------------------------------------------

    public ExplorerPage? Page {
        get => _page;
        private set {
            if (SetProperty(ref _page, value)) OnPropertyChanged(nameof(HasPage));
        }
    }

    public bool HasPage => Page is not null;

    /// <summary>The name "Back" returns to, or null when no type was opened from another page.</summary>
    public string? BackTo => _visited.TryPeek(out var last) ? last.Item.Name : null;

    private sealed record Visited(ExplorerKindOption Kind, ExplorerItem Item, ExplorerPage Page, string SearchText);

    private void Load() {
        try {
            Document = _repository.LoadDocument(Entry.Id);
            _catalog = new ExplorerCatalog(Document);
        } catch (Exception ex) {
            // The screen stays empty, with the way back to Registry, rather than taking the app down.
            Document = null;
            _catalog = null;
            _dialogs.ShowError("The FOM Could Not Be Opened",
                $"{Entry.DisplayName} could not be read from the registry. Choose Read Again in Registry to store it afresh.", ErrorDetails.Of(ex));
        }

        ShowKind();
    }

    private IReadOnlyList<ExplorerItem> ItemsOf(ExplorerKind kind) =>
        _catalog?.Items[kind] ?? Array.Empty<ExplorerItem>();

    private void OnKindChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName != nameof(ExplorerKindOption.IsActive)
            || sender is not ExplorerKindOption { IsActive: true } chosen || chosen == _kind) return;

        _visited.Clear();
        SetKind(chosen);
        ShowKind();
    }

    private void SetKind(ExplorerKindOption kind) {
        _kind = kind;
        foreach (var option in Kinds) option.IsActive = option == kind;
        OnPropertyChanged(nameof(ListName));
    }

    /// <summary>Fills the list and opens what was last open in it, or the first entry worth reading.</summary>
    private void ShowKind() {
        var items = ItemsOf(_kind.Kind);
        var opened = _opened.GetValueOrDefault(_kind.Kind);
        var needle = SearchText.Trim();

        // During a search, the first match: the number on the button promised one.
        if (needle.Length > 0 && opened?.Matches(needle) != true)
            opened = items.FirstOrDefault(i => i.Matches(needle)) ?? opened;

        // The root class usually holds one attribute of the RTI's own, which is a poor place to start.
        Show(opened
             ?? (_kind.Kind is ExplorerKind.ObjectClasses or ExplorerKind.Interactions
                 ? items.FirstOrDefault(i => i.Depth > 0 && i.Badge != "0") : null)
             ?? items.FirstOrDefault());
        RefreshList();
    }

    private void Choose(ExplorerItem item) {
        _visited.Clear();
        Show(item);
    }

    private void Show(ExplorerItem? item) => Show(item, item?.Open());

    private void Show(ExplorerItem? item, ExplorerPage? page) {
        _open = item;
        if (item is not null) _opened[_kind.Kind] = item;

        Page = page;
        OnPropertyChanged(nameof(SelectedItem), nameof(BackTo));
    }

    private void RefreshList() {
        var needle = SearchText.Trim();
        var asTree = needle.Length == 0;

        foreach (var kind in Kinds)
            kind.Count = asTree ? ItemsOf(kind.Kind).Count : ItemsOf(kind.Kind).Count(i => i.Matches(needle));

        Items.Clear();
        foreach (var item in ItemsOf(_kind.Kind).Where(i => asTree || i.Matches(needle))) {
            item.ShowAsTree(asTree);
            Items.Add(item);
        }

        OnPropertyChanged(nameof(SelectedItem), nameof(HasNoMatches), nameof(EmptyListText));
    }

    // ---- following a type ----------------------------------------------------------------------

    private void OpenType(string? name) {
        if (_catalog?.FindType(name) is not { } type) return;

        // A record can hold itself. It is already open, so its panel turns to the type.
        if (type == _open) {
            Page?.ShowAboutCommand.Execute(null);
            return;
        }

        if (_open is { } from && Page is { } page) _visited.Push(new Visited(_kind, from, page, SearchText));

        SetKind(Kinds.First(k => k.Kind == ExplorerKind.DataTypes));
        Show(type);

        // The search found where the user came from, not the type they just opened.
        SetSearch("");
    }

    private void GoBack() {
        if (!_visited.TryPop(out var last)) return;

        SetKind(last.Kind);
        Show(last.Item, last.Page);
        SetSearch(last.SearchText);
    }

    private void SetSearch(string text) {
        _searchText = text;
        OnPropertyChanged(nameof(SearchText));
        RefreshList();
    }

    // ---- export --------------------------------------------------------------------------------

    /// <summary>Asks what to include and where to save, then writes the FOM's classes to Excel.</summary>
    private void ExportHierarchy() {
        if (Document is not { } document) return;

        var choices = new ExportSelectionViewModel(document, Entry.DisplayName);
        if (_dialogs.RequestExportSelection(choices) is not { } selection) return;

        // Painted in whichever theme is on screen, so the sheet and the app it came out of look like the
        // same piece of work.
        var saved = ExcelExport.Save(_dialogs, $"{Sanitize(Entry.DisplayName)}-class-hierarchy.xlsx", path =>
            ClassHierarchyExporter.Export(document, path, selection, choices.Hierarchy.ToOptions(), ExportPalette.Current()));

        if (saved is not null) NoticeRequested?.Invoke(this, saved);
    }

    /// <summary>A FOM name can hold characters a file name can't; replace rather than reject them.</summary>
    private static string Sanitize(string name) {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "fom" : cleaned;
    }
}
