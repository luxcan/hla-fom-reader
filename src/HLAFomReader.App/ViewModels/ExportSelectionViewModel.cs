using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// The Export window: which classes and interactions are listed in full, and how the two class sheets
/// are laid out.
/// </summary>
/// <remarks>
/// The sheets of object classes and interactions are always written. The ticks only add to them, so
/// ticking nothing is a complete answer.
/// </remarks>
public sealed class ExportSelectionViewModel : ViewModelBase {
    private readonly IReadOnlyList<ExportClassItem> _objectClasses;
    private readonly IReadOnlyList<ExportClassItem> _interactions;

    private string _searchText = "";

    /// <param name="document">The FOM being exported. Read here once and not held onto.</param>
    /// <param name="fomName">The name the FOM is registered under.</param>
    public ExportSelectionViewModel(FomDocument document, string? fomName = null) {
        ArgumentNullException.ThrowIfNull(document);

        FomName = string.IsNullOrWhiteSpace(fomName) ? "this FOM" : fomName.Trim();
        Hierarchy = new HierarchySheetOptionsViewModel(document);

        _objectClasses = Flatten(document.ObjectClasses, c => c.Children, c => c.EffectiveAttributes().Count);
        _interactions = Flatten(document.InteractionClasses, c => c.Children, c => c.EffectiveParameters().Count);
        foreach (var item in _objectClasses.Concat(_interactions)) item.TickedByUser += (_, _) => RaiseTicksChanged();

        TickAllCommand = new RelayCommand(() => TickShown(true));
        UntickAllCommand = new RelayCommand(() => TickShown(false));

        RefreshList();
    }

    public string FomName { get; }

    public string Heading => $"Export {FomName} to Excel";

    /// <summary>How the two class sheets are laid out, with a preview of the one for the chosen kind.</summary>
    public HierarchySheetOptionsViewModel Hierarchy { get; }

    // ---- object classes or interactions --------------------------------------------------------

    public bool IsObjectsShown {
        get => !Hierarchy.IsPreviewingInteractions;
        set { if (value) SetKind(interactions: false); }
    }

    public bool IsInteractionsShown {
        get => Hierarchy.IsPreviewingInteractions;
        set { if (value) SetKind(interactions: true); }
    }

    public string ObjectsLabel => KindLabel("Object Classes", _objectClasses);
    public string InteractionsLabel => KindLabel("Interactions", _interactions);

    public string ListHeading => IsObjectsShown
        ? "Also List the Attributes of These Classes"
        : "Also List the Parameters of These Interactions";

    public string SearchPrompt => IsObjectsShown ? "Find a class" : "Find an interaction";

    public string TickNote => IsObjectsShown
        ? "Ticking a class also ticks the classes under it."
        : "Ticking an interaction also ticks the ones under it.";

    private void SetKind(bool interactions) {
        if (Hierarchy.IsPreviewingInteractions == interactions) return;

        Hierarchy.IsPreviewingInteractions = interactions;
        _searchText = "";
        OnPropertyChanged(nameof(IsObjectsShown), nameof(IsInteractionsShown), nameof(ListHeading), nameof(SearchPrompt),
            nameof(TickNote), nameof(SearchText));
        RefreshList();
    }

    // ---- the list ------------------------------------------------------------------------------

    /// <summary>The classes on screen: all of the chosen kind, or those the search finds.</summary>
    public ObservableCollection<ExportClassItem> Items { get; } = new();

    public string SearchText {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value ?? "")) RefreshList(); }
    }

    private bool IsSearching => SearchText.Trim().Length > 0;

    public bool HasNoItems => Items.Count == 0;

    public string EmptyText => IsSearching ? "Nothing matches. Clear the search." : "This FOM has none.";

    /// <summary>Ticks what the list shows. During a search that is the matches alone, and the button says so.</summary>
    public RelayCommand TickAllCommand { get; }

    public RelayCommand UntickAllCommand { get; }

    public string TickAllLabel => IsSearching ? "Tick Matches" : "Tick All";
    public string UntickAllLabel => IsSearching ? "Untick Matches" : "Untick All";

    private void RefreshList() {
        var needle = SearchText.Trim();

        Items.Clear();
        foreach (var item in (IsObjectsShown ? _objectClasses : _interactions).Where(i => i.Matches(needle))) {
            item.ShowAsTree(needle.Length == 0);
            Items.Add(item);
        }

        OnPropertyChanged(nameof(HasNoItems), nameof(EmptyText), nameof(TickAllLabel), nameof(UntickAllLabel));
    }

    private void TickShown(bool value) {
        foreach (var item in Items) item.Tick(value);
        RaiseTicksChanged();
    }

    private void RaiseTicksChanged() =>
        OnPropertyChanged(nameof(ObjectsLabel), nameof(InteractionsLabel), nameof(Total));

    // ---- the result ----------------------------------------------------------------------------

    /// <summary>What the workbook will hold, in one line.</summary>
    public string Total {
        get {
            var (objects, interactions) = (CountTicked(_objectClasses), CountTicked(_interactions));
            var extra = new List<string>();
            if (objects > 0) extra.Add($"the attributes of {CountText.Of(objects, "object class", "object classes")}");
            if (interactions > 0) extra.Add($"the parameters of {CountText.Of(interactions, "interaction", "interactions")}");

            return $"{2 + extra.Count} sheets{(extra.Count == 0 ? "" : ", including " + string.Join(" and ", extra))}.";
        }
    }

    public ClassExportSelection ToSelection() => new(Ticked(_objectClasses), Ticked(_interactions));

    private static IEnumerable<string> Ticked(IEnumerable<ExportClassItem> items) =>
        items.Where(i => i.IsTicked).Select(i => i.QualifiedName);

    private static int CountTicked(IEnumerable<ExportClassItem> items) => items.Count(i => i.IsTicked);

    private static string KindLabel(string kind, IReadOnlyList<ExportClassItem> items) =>
        CountTicked(items) is > 0 and var ticked ? $"{kind} ({ticked} ticked)" : kind;

    /// <summary>One tree as a list, each class straight after its parent.</summary>
    private static List<ExportClassItem> Flatten<T>(
        IEnumerable<T> roots, Func<T, IEnumerable<T>> children, Func<T, int> memberCount) where T : FomNode {
        var items = new List<ExportClassItem>();
        var parents = new List<ExportClassItem>();

        void Visit(T node) {
            var item = new ExportClassItem(node.Name, node.QualifiedName, parents.Count, memberCount(node));
            items.Add(item);
            foreach (var parent in parents) parent.Descendants.Add(item);

            parents.Add(item);
            foreach (var child in children(node)) Visit(child);
            parents.RemoveAt(parents.Count - 1);
        }

        foreach (var root in roots) Visit(root);
        return items;
    }
}
