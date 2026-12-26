using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.ViewModels;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// The Export window: what its ticks mean, and what the export does with the three answers it can come
/// back with: cancelled, nothing ticked, and something ticked.
/// </summary>
public sealed class ExportSelectionTests {
    private static ExportSelectionViewModel Window() => new(Tree(), "Harbour");

    private static ExportClassItem Item(ExportSelectionViewModel model, string name) => model.Items.Single(i => i.Name == name);

    // ------------------------------------------------------------------- the list and its ticks

    [Fact]
    public void ItOpensOnTheObjectClassesWithNothingTicked() {
        var model = Window();

        Assert.Equal("Export Harbour to Excel", model.Heading);
        Assert.Equal(new[] { ("ObjectRoot", 0, 1), ("Vessel", 1, 2), ("ContainerShip", 2, 3) },
            model.Items.Select(i => (i.Name, i.Depth, i.MemberCount)));
        Assert.True(model.ToSelection().IsEmpty);
        Assert.Equal("2 sheets.", model.Total);
    }

    /// <summary>Ticking a class ticks what is under it; after that each one stands alone.</summary>
    [Fact]
    public void ATickReachesDownAndNeverUp() {
        var model = Window();

        Item(model, "Vessel").IsTicked = true;
        Assert.Equal(new[] { "ObjectRoot.Vessel", "ObjectRoot.Vessel.ContainerShip" }, model.ToSelection().ObjectClasses.Order());
        Assert.False(Item(model, "ObjectRoot").IsTicked);

        Item(model, "ContainerShip").IsTicked = false;
        Assert.Equal(new[] { "ObjectRoot.Vessel" }, model.ToSelection().ObjectClasses);

        Item(model, "ObjectRoot").IsTicked = false;
        Assert.True(model.ToSelection().IsEmpty);
    }

    /// <summary>During a search the two buttons reach the matches and nothing else, and say so.</summary>
    [Fact]
    public void TheButtonsReachOnlyWhatTheListShows() {
        var model = Window();
        Assert.Equal(("Tick All", "Untick All"), (model.TickAllLabel, model.UntickAllLabel));

        Item(model, "ObjectRoot").IsTicked = true;
        model.SearchText = "container";
        Assert.Equal(("Tick Matches", "Untick Matches"), (model.TickAllLabel, model.UntickAllLabel));
        Assert.Equal(0, Assert.Single(model.Items).Indent);

        model.UntickAllCommand.Execute(null);
        Assert.Equal(new[] { "ObjectRoot", "ObjectRoot.Vessel" }, model.ToSelection().ObjectClasses.Order());

        model.SearchText = "";
        model.TickAllCommand.Execute(null);
        Assert.Equal(3, model.ToSelection().ObjectClasses.Count);
        Assert.Empty(model.ToSelection().InteractionClasses);
    }

    /// <summary>Each kind keeps its ticks while the other is shown, and the preview follows the kind.</summary>
    [Fact]
    public void TheTwoKindsAreTickedSeparately() {
        var model = Window();
        Item(model, "ContainerShip").IsTicked = true;
        model.SearchText = "container";

        model.IsInteractionsShown = true;
        Assert.Equal(new[] { "InteractionRoot", "BerthRequest" }, model.Items.Select(i => i.Name));
        Assert.Equal("Also List the Parameters of These Interactions", model.ListHeading);
        Assert.True(model.Hierarchy.IsPreviewingInteractions);

        Item(model, "InteractionRoot").IsTicked = true;
        Assert.Equal(("Object Classes (1 ticked)", "Interactions (2 ticked)"), (model.ObjectsLabel, model.InteractionsLabel));
        Assert.Equal("4 sheets, including the attributes of 1 object class and the parameters of 2 interactions.", model.Total);

        model.IsObjectsShown = true;
        Assert.True(Item(model, "ContainerShip").IsTicked);
    }

    [Fact]
    public void AnEmptyListSaysWhy() {
        var builder = new FomDocumentBuilder(FomStandard.Unknown);
        builder.AddObjectClass(new FomObjectClass("Alone"));
        var model = new ExportSelectionViewModel(builder.Build(), "Sparse");

        model.SearchText = "nothing like this";
        Assert.True(model.HasNoItems);
        Assert.Equal("Nothing matches. Clear the search.", model.EmptyText);

        model.IsInteractionsShown = true;
        Assert.Equal("This FOM has none.", model.EmptyText);
    }

    // ------------------------------------------------------------------- the export flow

    /// <summary>Cancelling the picker abandons the export before it asks where to save.</summary>
    /// <remarks>
    /// The two answers the picker can give that look alike from a distance — cancelled, and ticked
    /// nothing — must not be confused. Cancelling means no workbook at all.
    /// </remarks>
    [Fact]
    public void CancellingThePickerWritesNothing() {
        WithDetailScreen((detail, dialogs) => {
            dialogs.ExportSelection = null;

            detail.ExportHierarchyCommand.Execute(null);

            Assert.Single(dialogs.ExportPrompts);
            Assert.Empty(dialogs.SaveSuggestions);
            Assert.Empty(dialogs.Errors);
        });
    }

    /// <summary>Ticking nothing still exports, and gives the two-tab workbook.</summary>
    [Fact]
    public void TickingNothingStillExports() {
        WithDetailScreen((detail, dialogs) => {
            var path = Path.Combine(Path.GetTempPath(), $"hlafomreader-export-{Guid.NewGuid():N}.xlsx");
            dialogs.ExportSelection = ClassExportSelection.None;
            dialogs.SavePath = path;

            try {
                detail.ExportHierarchyCommand.Execute(null);

                Assert.Empty(dialogs.Errors);
                Assert.True(File.Exists(path), "no workbook was written");
                Assert.Equal(2, SheetNames(path).Count);
            } finally {
                if (File.Exists(path)) File.Delete(path);
            }
        });
    }

    /// <summary>A ticked class earns its own tab in the written file.</summary>
    [Fact]
    public void ATickedClassEarnsATabInTheWrittenFile() {
        WithDetailScreen((detail, dialogs) => {
            var path = Path.Combine(Path.GetTempPath(), $"hlafomreader-export-{Guid.NewGuid():N}.xlsx");

            var names = detail.Document!.AllObjectClasses()
                .Select(c => c.QualifiedName)
                .ToArray();

            dialogs.ExportSelection = new ClassExportSelection(names, null);
            dialogs.SavePath = path;

            try {
                detail.ExportHierarchyCommand.Execute(null);

                Assert.Empty(dialogs.Errors);
                Assert.Equal(
                    new[] {
                        ClassHierarchyExporter.ObjectSheetName,
                        ClassHierarchyExporter.InteractionSheetName,
                        ClassMemberExporter.AttributeSheetName,
                    },
                    SheetNames(path));
            } finally {
                if (File.Exists(path)) File.Delete(path);
            }
        });
    }

    /// <summary>The picker is opened on the FOM the screen is showing.</summary>
    [Fact]
    public void ThePickerIsOpenedOnTheFomBeingExported() {
        WithDetailScreen((detail, dialogs) => {
            dialogs.ExportSelection = null;

            detail.ExportHierarchyCommand.Execute(null);

            Assert.Equal("Kestrel Bay", Assert.Single(dialogs.ExportPrompts));
        });
    }

    // ------------------------------------------------------------------- fixtures and helpers

    /// <summary>
    /// Opens a real FOM detail screen over a temporary registry, with scripted dialogs.
    /// </summary>
    /// <remarks>
    /// No WPF fixture: nothing here builds a view, and the view models are deliberately free of
    /// window dependencies — which is the whole point of putting the picker behind
    /// <see cref="IDialogService"/> rather than opening it from the view model itself.
    /// </remarks>
    private static void WithDetailScreen(Action<FomDetailViewModel, RegistryHarness.ScriptedDialogs> body) {
        var databasePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-export-{Guid.NewGuid():N}.db");

        try {
            using (var repository = new SqliteFomRepository(databasePath)) {
                var sample = TestData.PathOf(TestData.Ieee2010);
                var entry = repository.Register(FomLoader.Load(sample).Document, "Kestrel Bay", sample);

                var dialogs = new RegistryHarness.ScriptedDialogs();
                body(new FomDetailViewModel(repository, dialogs, entry), dialogs);
            }
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix);
        }
    }

    /// <summary>The tab captions of a written workbook, in tab order.</summary>
    private static List<string> SheetNames(string path) {
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        using var part = zip.GetEntry("xl/workbook.xml")!.Open();

        var main = System.Xml.Linq.XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");

        return System.Xml.Linq.XDocument.Load(part).Root!
            .Descendants(main + "sheet")
            .Select(s => (string)s.Attribute("name")!)
            .ToList();
    }

    /// <summary>A three-deep object tree and a two-deep interaction tree, with attributes to count.</summary>
    private static FomDocument Tree() {
        var builder = new FomDocumentBuilder(FomStandard.Unknown);

        var root = new FomObjectClass("ObjectRoot", attributes: new[] { new FomAttribute("privilegeToDelete") });
        var vessel = new FomObjectClass("Vessel", attributes: new[] { new FomAttribute("GrossTonnage") });

        builder.AddObjectClass(root);
        builder.AddObjectClass(vessel, root);
        builder.AddObjectClass(new FomObjectClass("ContainerShip", attributes: new[] { new FomAttribute("ContainerCapacity") }), vessel);

        var interactionRoot = new FomInteractionClass("InteractionRoot");
        builder.AddInteractionClass(interactionRoot);
        builder.AddInteractionClass(new FomInteractionClass("BerthRequest"), interactionRoot);

        return builder.Build();
    }
}

/// <summary>
/// Builds the export picker for real, with the app's resource dictionaries loaded, and lays it out.
/// </summary>
/// <remarks>
/// XAML compilation cannot catch a mistyped <c>StaticResource</c> key, a binding path that does not
/// exist on the view model, or a <c>ControlTemplate</c> part that was renamed. Those surface the
/// first time somebody opens the window — which, for a dialog reached from one button on one screen,
/// could be a long way from the change that broke it.
/// </remarks>
[Collection(WpfCollection.Name)]
public sealed class ExportSelectionWindowTests {
    private readonly WpfAppFixture _wpf;

    public ExportSelectionWindowTests(WpfAppFixture wpf) => _wpf = wpf;

    /// <summary>The window realises and lays out against a real FOM, in both themes.</summary>
    [Fact]
    public void ThePickerLaysOutInBothThemes() {
        _wpf.Invoke(() => {
            var model = new ExportSelectionViewModel(FomLoader.Load(TestData.PathOf(TestData.Ieee2010)).Document, "Kestrel Bay");

            var starting = ThemeManager.Current;

            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark }) {
                ThemeManager.Apply(theme, persist: false);

                // Off-screen and closed straight away: a Window cannot be measured until it has been
                // realised, and a visible one would steal focus from the test run.
                var window = (Window)Activator.CreateInstance(typeof(ExportSelectionWindow), nonPublic: true)!;
                window.DataContext = model;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -10000;
                window.Top = -10000;
                window.ShowActivated = false;

                window.Show();
                window.Measure(new Size(900, 700));
                window.Arrange(new Rect(0, 0, 900, 700));
                window.UpdateLayout();

                Assert.True(window.ActualWidth > 0, $"the picker did not lay out under {theme}");

                // The classes reached the screen, rather than the list coming up empty. The
                // window has other tick boxes, so only those bound to a class count here.
                Assert.Contains(FindAll<CheckBox>(window), c => c.DataContext is ExportClassItem);

                window.Close();
            }

            ThemeManager.Apply(starting, persist: false);
        });
    }

    /// <summary>Ticking a class through the tree reaches the selection the exporter is handed.</summary>
    /// <remarks>
    /// The one thing the view-model tests cannot show: that the checkbox in the item template is
    /// bound to the property the cascade actually drives.
    /// </remarks>
    [Fact]
    public void TickingACheckBoxOnScreenReachesTheSelection() {
        _wpf.Invoke(() => {
            var sample = TestData.PathOf(TestData.Ieee2010);
            var model = new ExportSelectionViewModel(FomLoader.Load(sample).Document, "Kestrel Bay");

            var window = (Window)Activator.CreateInstance(typeof(ExportSelectionWindow), nonPublic: true)!;
            window.DataContext = model;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -10000;
            window.Top = -10000;
            window.ShowActivated = false;

            window.Show();
            window.Measure(new Size(900, 700));
            window.Arrange(new Rect(0, 0, 900, 700));
            window.UpdateLayout();

            try {
                var box = FindAll<CheckBox>(window).First(c => c.DataContext is ExportClassItem);
                var node = (ExportClassItem)box.DataContext;

                box.IsChecked = true;
                window.UpdateLayout();

                Assert.True(node.IsTicked);
                Assert.Contains(node.QualifiedName, model.ToSelection().ObjectClasses);
            } finally {
                window.Close();
            }
        });
    }

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject {
        var found = new List<T>();

        void Walk(DependencyObject node) {
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is T match) found.Add(match);
                Walk(child);
            }
        }

        Walk(root);
        return found;
    }
}
