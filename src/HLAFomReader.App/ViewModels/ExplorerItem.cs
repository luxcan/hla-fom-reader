using System;
using System.Collections.Generic;
using System.Linq;
using HLAFomReader.App.Infrastructure;

namespace HLAFomReader.App.ViewModels;

/// <summary>The four lists the Explore screen switches between.</summary>
public enum ExplorerKind {
    ObjectClasses = 0,
    Interactions,
    DataTypes,

    /// <summary>The smaller tables of a FOM, such as dimensions and tags.</summary>
    Other,
}

/// <summary>One of the four lists, with how many of its items the search finds.</summary>
public sealed class ExplorerKindOption : ObservableObject {
    private bool _isActive;
    private int _count;

    public ExplorerKindOption(ExplorerKind kind, string label) {
        Kind = kind;
        Label = label;
    }

    public ExplorerKind Kind { get; }
    public string Label { get; }

    public int Count {
        get => _count;
        set => SetProperty(ref _count, value);
    }

    public bool IsActive {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}

/// <summary>One entry of the list on the left.</summary>
public sealed class ExplorerItem : ObservableObject {
    private const double Step = 14;

    private readonly IReadOnlyList<string> _searchable;
    private double _indent;

    /// <param name="searchable">Every name the search should find it by, besides its own.</param>
    /// <param name="open">Builds its page. Called each time it is opened.</param>
    public ExplorerItem(
        string fullName, string name, string badge, int depth, IReadOnlyList<string> searchable, Func<ExplorerPage> open) {
        FullName = fullName;
        Name = name;
        Badge = badge;
        Depth = depth;
        Open = open;
        _searchable = searchable;
        ShowAsTree(true);
    }

    public string FullName { get; }
    public string Name { get; }

    /// <summary>How many attributes, parameters or rows it has, or which kind of type it is.</summary>
    public string Badge { get; }

    public int Depth { get; }
    public Func<ExplorerPage> Open { get; }

    /// <summary>How far in the name starts. A search result stands at the edge: its parents may be missing.</summary>
    public double Indent {
        get => _indent;
        private set => SetProperty(ref _indent, value);
    }

    /// <summary>What a screen reader says for the row.</summary>
    public string Description => $"{Name}, {Badge}";

    public void ShowAsTree(bool asTree) => Indent = asTree ? Depth * Step : 0;

    public bool Matches(string needle) =>
        FullName.Contains(needle, StringComparison.OrdinalIgnoreCase)
        || _searchable.Any(name => name.Contains(needle, StringComparison.OrdinalIgnoreCase));
}
