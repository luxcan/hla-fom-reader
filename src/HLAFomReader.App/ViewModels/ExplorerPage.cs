using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Data;
using HLAFomReader.App.Infrastructure;

namespace HLAFomReader.App.ViewModels;

/// <summary>What the Explore screen shows for one item: a class, an interaction, a data type or a table.</summary>
public sealed class ExplorerPage : ObservableObject {
    private readonly ExplorerDetail? _about;
    private ExplorerRow? _selected;

    /// <param name="rows">The rows, already in group order.</param>
    /// <param name="about">
    /// What the panel says about the item itself, or null when it only ever describes a row.
    /// </param>
    public ExplorerPage(IReadOnlyList<ExplorerRow> rows, ExplorerDetail? about = null) {
        Rows = rows;
        _about = about;

        var view = new ListCollectionView(rows.ToList());
        view.GroupDescriptions!.Add(new PropertyGroupDescription(nameof(ExplorerRow.Group)));
        RowsView = view;

        ShowAboutCommand = new RelayCommand(() => Selected = null);

        // A class has nothing of its own for the panel, so it opens on its first attribute.
        if (about is null) _selected = rows.FirstOrDefault();
    }

    public required string Title { get; init; }

    /// <summary>The dotted name of a class; the title again for anything else.</summary>
    public required string FullName { get; init; }

    /// <summary>What it is and how much it holds, in one line.</summary>
    public required string Summary { get; init; }

    /// <summary>What the FOM says it is for, or empty.</summary>
    public string About { get; init; } = "";

    /// <summary>How a class is shared and sent, or empty.</summary>
    public string Settings { get; init; } = "";

    public string NameHeading { get; init; } = "Name";
    public string ValueHeading { get; init; } = "Type";
    public string TextHeading { get; init; } = "Description";

    /// <summary>Said in place of the rows when there are none, or empty.</summary>
    public string EmptyText { get; init; } = "";

    public IReadOnlyList<ExplorerRow> Rows { get; }

    /// <summary><see cref="Rows"/> under their headings.</summary>
    public ListCollectionView RowsView { get; }

    public bool HasRows => Rows.Count > 0;

    public ExplorerRow? Selected {
        get => _selected;
        set {
            // Ctrl+click clears a list's selection. A class page would then have nothing to say.
            if (value is null && _about is null && HasRows) return;

            if (SetProperty(ref _selected, value))
                OnPropertyChanged(nameof(Detail), nameof(HasDetail), nameof(CanShowAbout));
        }
    }

    /// <summary>What the panel shows: the selected row, else the item itself.</summary>
    public ExplorerDetail? Detail => Selected?.Detail ?? _about;

    public bool HasDetail => Detail is not null;

    /// <summary>True when a row covers what the panel says about the item itself.</summary>
    public bool CanShowAbout => _about is not null && Selected is not null;

    public RelayCommand ShowAboutCommand { get; }
}

/// <summary>A heading rows stand under. Two classes on the way up can share a name, so it is not just its text.</summary>
public sealed class ExplorerGroup {
    public ExplorerGroup(string title) => Title = title;

    public string Title { get; }
}

/// <summary>One row of a page.</summary>
/// <param name="Value">Its type, or what the table's middle column holds.</param>
/// <param name="Text">Its description, or its size in the table of a record's fields.</param>
/// <param name="Group">The heading it stands under.</param>
/// <param name="Link">The data type <paramref name="Value"/> names, when this FOM has it.</param>
/// <param name="Describe">Works out what the panel says. Left until the row is selected, because it can be slow.</param>
public sealed record ExplorerRow(
    string Name, string Value, string Text, ExplorerGroup Group, string? Link, Func<ExplorerDetail> Describe) {
    private ExplorerDetail? _detail;

    public ExplorerDetail Detail => _detail ??= Describe();

    /// <summary>What a screen reader says for the row.</summary>
    public string Description => $"{Name}, {Value}, {Text}";
}

/// <summary>What the panel beside the rows says.</summary>
public sealed class ExplorerDetail {
    public required string Name { get; init; }

    /// <summary>The FOM's own description, or empty.</summary>
    public string Text { get; init; } = "";

    /// <summary>The data type it holds, or null when it has none.</summary>
    public string? Type { get; init; }

    /// <summary>The same name when this FOM has the type, so it can be opened.</summary>
    public string? TypeLink { get; init; }

    /// <summary>What kind of type that is and how large.</summary>
    public string TypeAbout { get; init; } = "";

    /// <summary>The fields or values of that type, up to a limit.</summary>
    public IReadOnlyList<DetailFact> Fields { get; init; } = Array.Empty<DetailFact>();

    /// <summary>How many fields were left out, in words, or empty.</summary>
    public string More { get; init; } = "";

    public IReadOnlyList<DetailFact> Facts { get; init; } = Array.Empty<DetailFact>();
}
