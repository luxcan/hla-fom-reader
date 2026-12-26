using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Diagnostics;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.ViewModels;
using HLAFomReader.Core.Reporting;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Comparison;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom;
using Xunit;
using Xunit.Abstractions;

namespace HLAFomReader.App.Tests;

/// <summary>
/// Builds both screens for real on an STA thread with the app's resource dictionaries loaded, then
/// runs a full layout pass. This catches what XAML compilation cannot: missing StaticResource keys,
/// broken ControlTemplate parts, and binding paths that do not exist on the view model.
/// </summary>
[Collection(WpfCollection.Name)]
public sealed class ViewSmokeTests {
    private readonly ITestOutputHelper _output;
    private readonly WpfAppFixture _wpf;

    public ViewSmokeTests(ITestOutputHelper output, WpfAppFixture wpf) {
        _output = output;
        _wpf = wpf;
    }

    [Fact]
    public void BothScreensLayOutWithNoResourceOrBindingFailures() {
        var failures = _wpf.Invoke(() => {
            var problems = new List<string>();

            // Capture WPF's own binding diagnostics while the views are built.
            var listener = new CollectingTraceListener();
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error | SourceLevels.Warning;

            var databasePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-ui-{Guid.NewGuid():N}.db");

            try {
                using var repository = new SqliteFomRepository(databasePath);

                foreach (var file in Directory.GetFiles(TestData.Folder)
                             .Where(f => f.EndsWith(".fed", StringComparison.OrdinalIgnoreCase)
                                      || f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))) {
                    var parsed = FomLoader.Load(file).Document;
                    repository.Register(parsed, Path.GetFileNameWithoutExtension(file), file);
                }

                var dialogs = new SilentDialogService();
                var shell = new MainViewModel(repository, dialogs);
                shell.Initialize();

                // --- Registry screen -------------------------------------------------------
                shell.Navigate(AppScreen.Registry);
                var registryView = new RegistryView { DataContext = shell.Registry };
                Layout(registryView);

                Assert.Equal(4, shell.Registry.Entries.Count);
                Assert.NotNull(shell.Registry.SelectedEntry);
                Assert.NotEmpty(shell.Registry.Facts);

                // Selecting each entry rebuilds the details panel.
                foreach (var entry in shell.Registry.Entries.ToList()) {
                    shell.Registry.SelectedEntry = entry;
                    Layout(registryView);
                    Assert.NotNull(shell.Registry.SelectedDocument);
                }

                // --- Compare screen --------------------------------------------------------
                shell.Navigate(AppScreen.Compare);
                var compareView = new CompareView { DataContext = shell.Compare };
                Layout(compareView);

                var compare = shell.Compare;
                Assert.True(compare.HasEnoughSources);

                // Every pair of standards, both kinds of class, and every row of the first few: each has a
                // different panel, and a binding that fails in only one of them has to fail here.
                foreach (var left in compare.Sources.ToList()) {
                    compare.Left = left;
                    RunTask(compare.PendingWork);
                    Layout(compareView);

                    foreach (var interactions in new[] { true, false }) {
                        compare.IsInteractionsShown = interactions;
                        compare.IsObjectsShown = !interactions;
                        Assert.NotEmpty(compare.Classes);

                        foreach (var item in compare.Classes.Take(6).ToList()) {
                            compare.SelectedClass = item;
                            Settle(compareView);

                            foreach (var filter in compare.Comparison!.Filters) {
                                filter.IsActive = true;
                                Settle(compareView);
                            }
                        }
                    }
                }

                // --- Detail screen (double-click drill-down) -------------------------------
                shell.Navigate(AppScreen.Registry);
                shell.Registry.SelectedEntry = shell.Registry.Entries
                    .First(e => e.FileName.Contains("2010.xml", StringComparison.Ordinal));

                shell.Registry.OpenDetailCommand.Execute(null);

                var detail = Assert.IsType<FomDetailViewModel>(shell.CurrentView);
                var detailView = new FomDetailView { DataContext = detail };
                Layout(detailView);

                // Every item of every list, and the panel of its last row: each kind has rows and facts
                // of its own, and a binding that fails in only one of them has to fail here.
                foreach (var kind in detail.Kinds) {
                    kind.IsActive = true;
                    Assert.NotEmpty(detail.Items);

                    foreach (var item in detail.Items.Take(40).ToList()) {
                        detail.SelectedItem = item;
                        Settle(detailView);
                        Assert.Same(item, detail.SelectedItem);

                        if (!detail.Page!.HasRows) continue;
                        detail.Page.Selected = detail.Page.Rows[^1];
                        Settle(detailView);
                        Assert.Equal(detail.Page.Rows[^1].Name, detail.Page.Detail!.Name);
                    }
                }

                detail.SearchText = "Vessel";
                Layout(detailView);
                detail.SearchText = "";
                Layout(detailView);

                // Back returns to the registry list.
                detail.CloseCommand.Execute(null);
                Assert.Same(shell.Registry, shell.CurrentView);
            } finally {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (File.Exists(databasePath)) File.Delete(databasePath);
            }

            problems.AddRange(listener.Messages);
            return problems;
        });

        foreach (var failure in failures)
            _output.WriteLine(failure);

        Assert.True(failures.Count == 0,
            $"WPF reported {failures.Count} binding/resource problem(s):\n" + string.Join("\n", failures));
    }

    /// <summary>
    /// Applies templates and arranges, which is what resolves resources, without the pauses of
    /// <see cref="Layout"/>. For a loop over many states of one view.
    /// </summary>
    private static void Settle(FrameworkElement element) {
        element.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        element.UpdateLayout();
    }

    /// <summary>A full pass at a fixed size, with time for the bindings that answer late.</summary>
    private static void Layout(FrameworkElement element) {
        element.Measure(new Size(1400, 900));
        element.Arrange(new Rect(0, 0, 1400, 900));
        element.UpdateLayout();
        DrainDispatcher();
    }

    /// <summary>
    /// Drives the dispatcher until <paramref name="task"/> finishes.
    /// </summary>
    /// <remarks>
    /// The test body runs inside a blocking <c>Dispatcher.Invoke</c>, so a continuation posted back
    /// to that dispatcher cannot run until something pumps it — awaiting here would deadlock, and
    /// sleeping would only pass for as long as the sleep happens to outlast the work.
    /// </remarks>
    private static void RunTask(Task task) {
        var deadline = DateTime.UtcNow.AddSeconds(60);

        while (!task.IsCompleted && DateTime.UtcNow < deadline) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }

        Assert.True(task.IsCompleted, "The operation did not finish within 60 seconds.");
        task.GetAwaiter().GetResult();
    }
    /// <summary>Lets queued dispatcher work (async commands, CollectionView refreshes) finish.</summary>
    private static void DrainDispatcher() {
        for (var i = 0; i < 6; i++) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Thread.Sleep(15);
        }
    }

    /// <summary>Dialog service that never shows UI, so the smoke test cannot block.</summary>
    private sealed class SilentDialogService : IDialogService {
        public string[]? OpenFiles(string title, string filter, bool multiSelect = true) => null;
        public IReadOnlyList<FomRegistrationRequest>? RequestRegistrations(FomRegistrationRequest? startFrom = null) => null;
        public FomNames? RequestNames(FomNames current) => null;
        public string? SaveFile(string title, string filter, string defaultFileName, string defaultExt) => null;
        public bool Confirm(string title, string message, string action, bool isDestructive = false) => false;
        public bool AskAfterError(string title, string message, string action, string? details = null) => false;
        public void ShowError(string title, string message, string? details = null) => throw new InvalidOperationException($"{title}: {message}");
        /// <summary>Cancelled rather than answered, so no test can start an export unattended.</summary>
        public ClassExportSelection? RequestExportSelection(ExportSelectionViewModel model) => null;
    }
}
