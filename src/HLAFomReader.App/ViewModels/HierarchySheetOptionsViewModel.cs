using System;
using System.Collections.Generic;
using System.Linq;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom.Model;
using HLAFomReader.Core;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// The export window's choices for the two hierarchy sheets, with a preview of the sheet they give.
/// </summary>
/// <remarks>
/// The preview is the exporter's own output, the same sheet the workbook will hold, so what the
/// window shows and what Excel opens cannot disagree, merged cells included.
/// </remarks>
public sealed class HierarchySheetOptionsViewModel : ObservableObject {
    /// <summary>The most body rows the preview shows; the workbook always has every row.</summary>
    public const int PreviewRowLimit = 40;

    private readonly FomDocument _document;
    private readonly IReadOnlyList<int> _objectLevels;
    private readonly IReadOnlyList<int> _interactionLevels;

    private FirstLevelChoice _firstLevel;
    private bool _includeParentRows = true;
    private bool _includeQualifiedName = true;
    private bool _includeSharing = true;
    private bool _includeLevel = true;
    private bool _includeMemberCounts = true;
    private bool _isPreviewingInteractions;
    private SheetPreview _preview = SheetPreview.Empty;
    private string _previewNote = "";

    /// <summary>Builds the choices for <paramref name="document"/>, starting at Level 1 so the whole tree shows.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public HierarchySheetOptionsViewModel(FomDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;

        _objectLevels = Levels(document.ObjectClasses, cls => cls.Children);
        _interactionLevels = Levels(document.InteractionClasses, cls => cls.Children);

        var deepest = Math.Max(1, _objectLevels.Concat(_interactionLevels).DefaultIfEmpty(1).Max());
        FirstLevelChoices = Enumerable.Range(1, deepest)
            .Select(level => new FirstLevelChoice(level, level == 1 ? "Level 1 (the whole tree)" : $"Level {level}"))
            .ToList();

        _firstLevel = FirstLevelChoices[0];
        Refresh();
    }

    /// <summary>The levels the tree can start at, from 1 to the deepest class.</summary>
    public IReadOnlyList<FirstLevelChoice> FirstLevelChoices { get; }

    /// <summary>The shallowest level the sheets show.</summary>
    public FirstLevelChoice FirstLevel {
        get => _firstLevel;
        set { if (value is not null && SetProperty(ref _firstLevel, value)) Refresh(); }
    }

    /// <summary>False to give a class that has subclasses no row of its own.</summary>
    public bool IncludeParentRows {
        get => _includeParentRows;
        set { if (SetProperty(ref _includeParentRows, value)) Refresh(); }
    }

    /// <summary>Whether the sheets have a Qualified Name column.</summary>
    public bool IncludeQualifiedName {
        get => _includeQualifiedName;
        set { if (SetProperty(ref _includeQualifiedName, value)) Refresh(); }
    }

    /// <summary>Whether the sheets have a Sharing column.</summary>
    public bool IncludeSharing {
        get => _includeSharing;
        set { if (SetProperty(ref _includeSharing, value)) Refresh(); }
    }

    /// <summary>Whether the sheets have the numeric Level column.</summary>
    public bool IncludeLevel {
        get => _includeLevel;
        set { if (SetProperty(ref _includeLevel, value)) Refresh(); }
    }

    /// <summary>Whether the sheets have the declared, inherited and total counts.</summary>
    public bool IncludeMemberCounts {
        get => _includeMemberCounts;
        set { if (SetProperty(ref _includeMemberCounts, value)) Refresh(); }
    }

    /// <summary>True when the preview shows the interaction class sheet rather than the object class one.</summary>
    public bool IsPreviewingInteractions {
        get => _isPreviewingInteractions;
        set {
            if (!SetProperty(ref _isPreviewingInteractions, value)) return;
            OnPropertyChanged(nameof(CountsLabel), nameof(ParentRowsLabel));
            Refresh();
        }
    }

    /// <summary>What the choice about counts is called for the kind being previewed.</summary>
    public string CountsLabel => _isPreviewingInteractions ? "Parameter Counts" : "Attribute Counts";

    public string ParentRowsLabel => _isPreviewingInteractions ? "Rows for Parent Interactions" : "Rows for Parent Classes";


    /// <summary>The previewed sheet: its header, then up to <see cref="PreviewRowLimit"/> rows with their merges.</summary>
    public SheetPreview Preview {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    /// <summary>What the choices leave out of the previewed sheet, in a sentence.</summary>
    public string PreviewNote {
        get => _previewNote;
        private set => SetProperty(ref _previewNote, value);
    }

    /// <summary>The choices, in the form the exporter takes.</summary>
    public HierarchySheetOptions ToOptions() => new() {
        FirstLevel = _firstLevel.Level,
        IncludeParentRows = _includeParentRows,
        IncludeQualifiedName = _includeQualifiedName,
        IncludeSharing = _includeSharing,
        IncludeLevel = _includeLevel,
        IncludeMemberCounts = _includeMemberCounts,
    };

    private void Refresh() {
        var options = ToOptions();
        var sheet = ClassHierarchyExporter.BuildSheets(_document, options)[_isPreviewingInteractions ? 1 : 0];

        Preview = SheetPreview.From(sheet, PreviewRowLimit);
        PreviewNote = Describe(_isPreviewingInteractions ? _interactionLevels : _objectLevels, options);
    }

    /// <summary>How many classes get a row, in one or two sentences.</summary>
    private string Describe(IReadOnlyList<int> levels, HierarchySheetOptions options) {
        if (levels.Count == 0) return "";

        // In tree order, so a class has children when the next one is deeper.
        var rows = levels
            .Where((level, i) => level >= options.FirstLevel
                                 && (options.IncludeParentRows || i + 1 == levels.Count || levels[i + 1] <= level))
            .Count();
        var (one, many) = _isPreviewingInteractions ? ("interaction", "interactions") : ("class", "classes");

        if (rows == 0) return $"No {one} is this deep, so the sheet would be empty.";
        if (rows == levels.Count) return rows == 1 ? $"The only {one} is included." : $"All {rows} {many} are included.";

        return $"{rows} of {levels.Count} {many} {CountText.Noun(rows, "gets", "get")} a row."
               + (options.IncludeMemberCounts ? $" Counts still include inherited {(_isPreviewingInteractions ? "parameters" : "attributes")}." : "");
    }

    /// <summary>The depth of every class, in the depth-first order the sheets use.</summary>
    private static IReadOnlyList<int> Levels<T>(IEnumerable<T?> roots, Func<T, IEnumerable<T?>> children)
        where T : class {
        var levels = new List<int>();
        var visited = new HashSet<T>(ReferenceEqualityComparer.Instance);

        void Visit(T? node, int level) {
            if (node is null || !visited.Add(node)) return;
            levels.Add(level);
            foreach (var child in children(node)) Visit(child, level + 1);
        }

        foreach (var root in roots) Visit(root, 1);
        return levels;
    }
}

/// <summary>One level the hierarchy sheets can start at, with the label the window shows for it.</summary>
public sealed record FirstLevelChoice(int Level, string Label) {
    /// <summary>The label, so a control that shows the item itself shows the label.</summary>
    public override string ToString() => Label;
}
