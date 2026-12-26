using System;
using System.Collections.Generic;
using System.Globalization;
using HLAFomReader.App.Infrastructure;

namespace HLAFomReader.App.ViewModels;

/// <summary>One class or interaction that the export can list in full, in the order of its tree.</summary>
public sealed class ExportClassItem : ObservableObject {
    private const double Step = 16;

    private bool _isTicked;
    private double _indent;

    internal ExportClassItem(string name, string qualifiedName, int depth, int memberCount) {
        Name = name;
        QualifiedName = qualifiedName;
        Depth = depth;
        MemberCount = memberCount;
        ShowAsTree(true);
    }

    /// <summary>Raised when this item, or any under it, was ticked or unticked by the user.</summary>
    public event EventHandler? TickedByUser;

    public string Name { get; }
    public string QualifiedName { get; }
    public int Depth { get; }

    /// <summary>How many attributes or parameters it has, inherited ones included.</summary>
    public int MemberCount { get; }

    /// <summary>The classes under it, at every depth.</summary>
    internal List<ExportClassItem> Descendants { get; } = new();

    /// <summary>True when its members go in the workbook. Ticking one ticks everything under it.</summary>
    public bool IsTicked {
        get => _isTicked;
        set {
            Tick(value);
            foreach (var item in Descendants) item.Tick(value);

            TickedByUser?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>How far in the name starts. A search result stands at the edge: its parents may be missing.</summary>
    public double Indent {
        get => _indent;
        private set => SetProperty(ref _indent, value);
    }

    /// <summary>What a screen reader says for the row.</summary>
    public string Description => $"{Name}, {MemberCount.ToString(CultureInfo.CurrentCulture)}";

    internal void ShowAsTree(bool asTree) => Indent = asTree ? Depth * Step : 0;

    /// <summary>Ticks this one alone.</summary>
    internal void Tick(bool value) => SetProperty(ref _isTicked, value, nameof(IsTicked));

    internal bool Matches(string needle) => Name.Contains(needle, StringComparison.OrdinalIgnoreCase);
}
