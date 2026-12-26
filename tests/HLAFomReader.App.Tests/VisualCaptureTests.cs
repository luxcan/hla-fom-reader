using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.ViewModels;
using HLAFomReader.Core.Reporting;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom;
using Xunit;
using Xunit.Abstractions;

namespace HLAFomReader.App.Tests;

/// <summary>
/// Renders a screen offscreen to a PNG so its layout can be inspected without launching the app and
/// clicking through it. Not an assertion of pixels — it exists so a layout change can be eyeballed,
/// and so a broken render (a throw during measure/arrange) fails loudly.
/// </summary>
[Collection(WpfCollection.Name)]
public sealed class VisualCaptureTests {
    private readonly ITestOutputHelper _output;
    private readonly WpfAppFixture _wpf;

    public VisualCaptureTests(ITestOutputHelper output, WpfAppFixture wpf) {
        _output = output;
        _wpf = wpf;
    }

    /// <summary>Where the capture lands. Overridable so a run can direct it somewhere specific.</summary>
    private static string OutputDirectory =>
        Environment.GetEnvironmentVariable("HLAFOMREADER_CAPTURE_DIR")
        ?? Path.Combine(Path.GetTempPath(), "hlafomreader-capture");

    [Fact]
    public void CaptureCompareScreen() {
        var file = _wpf.Invoke(() => {
            var databasePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-shot-{Guid.NewGuid():N}.db");

            try {
                using var repository = new SqliteFomRepository(databasePath);

                foreach (var sample in Directory.GetFiles(TestData.Folder)
                             .Where(f => f.EndsWith(".fed", StringComparison.OrdinalIgnoreCase)
                                      || f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))) {
                    repository.Register(FomLoader.Load(sample).Document,
                        Path.GetFileNameWithoutExtension(sample), sample);
                }

                var shell = new MainViewModel(repository, new SilentDialogs());
                shell.Initialize();
                shell.Navigate(AppScreen.Compare);

                var compare = shell.Compare;
                compare.Left = compare.Sources.First(s => s.FileName.EndsWith(".fed", StringComparison.OrdinalIgnoreCase));
                compare.Right = compare.Sources.First(s => s.FileName.Contains("2010.xml", StringComparison.Ordinal));

                RunTask(compare.PendingWork);

                // Hosted in a real Window rather than measured detached: a TabControl's content
                // region only lays out the way the app shows it once it has a presentation source,
                // so a detached Measure/Arrange renders a screen nobody would ever see.
                var view = new CompareView { DataContext = compare };
                return RenderInWindow(view, 1280, 820, "compare-screen.png");
            } finally {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                    if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix);
            }
        });

        _output.WriteLine($"capture written to {file}");
        Assert.True(File.Exists(file));
        Assert.True(new FileInfo(file).Length > 10_000, "the render looks empty");
    }

    [Fact]
    public void CaptureDetailScreen() {
        var file = _wpf.Invoke(() => {
            var databasePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-detail-{Guid.NewGuid():N}.db");

            try {
                using var repository = new SqliteFomRepository(databasePath);

                var sample = TestData.PathOf(TestData.Ieee2010);
                var entry = repository.Register(FomLoader.Load(sample).Document, "Kestrel Bay", sample);

                var detail = new FomDetailViewModel(repository, new SilentDialogs(), entry);

                var view = new FomDetailView { DataContext = detail };
                return Render(view, 1280, 820, "detail-screen.png");
            } finally {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                    if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix);
            }
        });

        _output.WriteLine($"capture written to {file}");
        Assert.True(File.Exists(file));
    }

    /// <summary>
    /// Builds the registration dialog and renders it. Constructing it at all proves the XAML parses
    /// and every StaticResource key it names resolves; laying it out proves the bindings bind. The
    /// constructor is private because callers are meant to use Prompt(), so the test reaches it
    /// reflectively rather than widening the production API for a test's benefit.
    /// </summary>
    [Fact]
    public void CaptureRegisterDialog() {
        var file = _wpf.Invoke(() => {
            var window = (Window)Activator.CreateInstance(typeof(RegisterFomWindow), nonPublic: true)!;

            window.ApplyTemplate();
            if (window.Content is FrameworkElement content) {
                content.Measure(new Size(540, 720));
                content.Arrange(new Rect(0, 0, 540, content.DesiredSize.Height));
                content.UpdateLayout();

                var height = (int)Math.Max(320, Math.Ceiling(content.ActualHeight));
                return Render(content, 540, height, "register-dialog.png");
            }

            return null;
        });

        _output.WriteLine(file is null ? "no content to render" : $"capture written to {file}");
        Assert.NotNull(file);
        Assert.True(File.Exists(file!));
    }

    /// <summary>
    /// The registration dialog with several 1516 files chosen, which is the module-order state.
    /// </summary>
    /// <remarks>
    /// The selection is pushed in reflectively because the only other way to reach this state is an
    /// OpenFileDialog, and the private members it goes through are the same ones the other tests on
    /// this window use rather than widening the production API for a test's benefit.
    /// </remarks>
    [Fact]
    public void CaptureRegisterDialogWithModules() {
        var file = _wpf.Invoke(() => {
            var window = (Window)Activator.CreateInstance(typeof(RegisterFomWindow), nonPublic: true)!;

            var paths = (List<string>)typeof(RegisterFomWindow)
                .GetField("_evolvedPaths", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(window)!;

            paths.AddRange(new[] {
                TestData.PathOf(TestData.Ieee2000),
                TestData.PathOf(TestData.Ieee2010),
                TestData.PathOf(TestData.Ieee2010V2),
            });

            foreach (var name in new[] { "RebuildModuleList", "UpdateState" }) {
                typeof(RegisterFomWindow)
                    .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(window, null);
            }

            window.ApplyTemplate();
            if (window.Content is FrameworkElement content) {
                content.Measure(new Size(540, 900));
                content.Arrange(new Rect(0, 0, 540, content.DesiredSize.Height));
                content.UpdateLayout();

                var height = (int)Math.Max(320, Math.Ceiling(content.ActualHeight));
                return Render(content, 540, height, "register-dialog-modules.png");
            }

            return null;
        });

        _output.WriteLine(file is null ? "no content to render" : $"capture written to {file}");
        Assert.NotNull(file);
        Assert.True(File.Exists(file!));
    }

    /// <summary>
    /// Renders a screen the way the shell actually hosts it: inside a realised window, off-screen.
    /// </summary>
    /// <remarks>
    /// Some layout only settles once there is a presentation source behind it — a TabControl's
    /// content region is one — so measuring a detached control captures an arrangement the running
    /// app never produces.
    /// </remarks>

    /// <summary>
    /// The whole shell, every screen, in both themes and at both sidebar widths.
    /// </summary>
    /// <remarks>
    /// The light and dark dictionaries expose the same keys, so nothing here can fail to build —
    /// what goes wrong instead is a colour that was only ever checked against one background. This
    /// renders the pair so the other one can be looked at.
    /// </remarks>
    [Fact]
    public void CaptureShellInBothThemes() {
        var files = _wpf.Invoke(() => {
            var written = new List<string>();
            var databasePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-themes-{Guid.NewGuid():N}.db");
            var startingTheme = ThemeManager.Current;

            try {
                using var repository = new SqliteFomRepository(databasePath);

                foreach (var sample in Directory.GetFiles(TestData.Folder)
                             .Where(f => f.EndsWith(".fed", StringComparison.OrdinalIgnoreCase)
                                      || f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))) {
                    repository.Register(FomLoader.Load(sample).Document,
                        Path.GetFileNameWithoutExtension(sample), sample);
                }

                foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark }) {
                    ThemeManager.Apply(theme, persist: false);

                    var shell = new MainViewModel(repository, new SilentDialogs());
                    shell.Initialize();

                    var compare = shell.Compare;
                    compare.Left = compare.Sources.First(s => s.FileName.EndsWith(".fed", StringComparison.OrdinalIgnoreCase));
                    compare.Right = compare.Sources.First(s => s.FileName.Contains("2010.xml", StringComparison.Ordinal));
                    RunTask(compare.PendingWork);

                    var mode = theme.ToString().ToLowerInvariant();

                    shell.IsSidebarCollapsed = false;
                    shell.Navigate(AppScreen.Registry);
                    written.Add(RenderShell(shell, $"shell-{mode}-registry.png"));

                    shell.Navigate(AppScreen.Compare);
                    written.Add(RenderShell(shell, $"shell-{mode}-compare.png"));

                    shell.Navigate(AppScreen.Settings);
                    written.Add(RenderShell(shell, $"shell-{mode}-settings.png"));

                    shell.IsSidebarCollapsed = true;
                    shell.Navigate(AppScreen.Registry);
                    written.Add(RenderShell(shell, $"shell-{mode}-rail.png"));

                    shell.Dispose();
                }
            } finally {
                ThemeManager.Apply(startingTheme, persist: false);

                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                    if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix);
            }

            return written;
        });

        foreach (var file in files) {
            _output.WriteLine($"capture written to {file}");
            Assert.True(new FileInfo(file).Length > 10_000, $"the render looks empty: {file}");
        }
    }

    /// <summary>Renders the real shell window, chrome and all, rather than a screen on its own.</summary>
    private static string RenderShell(MainViewModel shell, string fileName) {
        const int width = 1280;
        const int height = 820;

        var window = new MainWindow {
            DataContext = shell,
            Width = width,
            Height = height,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000,
            Top = -10000,
        };

        window.Show();
        try {
            // The sidebar animates its width, so the layout has to be given time to arrive before
            // anything is measured off it.
            for (var i = 0; i < 12; i++) {
                window.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Thread.Sleep(30);
            }

            var content = (FrameworkElement)window.Content;
            content.UpdateLayout();

            var bitmap = new RenderTargetBitmap(
                (int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content);

            Directory.CreateDirectory(OutputDirectory);
            var path = Path.Combine(OutputDirectory, fileName);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);

            return path;
        } finally {
            window.Close();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }
    }

    /// <summary>
    /// What to paint behind a control that is transparent in places. Read from the live theme
    /// rather than fixed, so a capture taken in the light theme is not sitting on a dark slab.
    /// </summary>
    private static Brush ThemeSurface =>
        Application.Current?.TryFindResource("SurfaceBackground") as Brush
        ?? new SolidColorBrush(Color.FromRgb(0x1B, 0x20, 0x26));

    private static string RenderInWindow(
        FrameworkElement content, int width, int height, string fileName,
        bool scrim = false) {
        var window = new Window {
            Content = content,
            Width = width,
            Height = height,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000,
            Top = -10000,
            Background = ThemeSurface,
        };

        window.Show();
        try {
            content.Width = double.NaN;
            content.Height = double.NaN;

            // Shows what the shell looks like while a modal is open over it.
            using (scrim ? ModalScrim.Cover(window) : null) {
                if (scrim) {
                    content.UpdateLayout();
                    for (var i = 0; i < 4; i++) {
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        Thread.Sleep(20);
                    }
                }

                // The adorner layer is a sibling of the content inside the window's template, so a
                // VisualBrush of the content alone would omit the scrim entirely. Render the
                // template root instead, which contains both.
                var root = scrim && VisualTreeHelper.GetChildrenCount(window) > 0
                    ? (FrameworkElement)VisualTreeHelper.GetChild(window, 0)
                    : (FrameworkElement)window.Content;

                return Render(root, width, height, fileName);
            }
        } finally {
            window.Close();
        }
    }

    private static string Render(FrameworkElement element, int width, int height, string fileName) {
        element.Width = width;
        element.Height = height;
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        for (var i = 0; i < 8; i++) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Thread.Sleep(20);
        }

        element.UpdateLayout();

        // Paint the theme background first; the control itself is transparent in places.
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) {
            context.DrawRectangle(ThemeSurface, null, new Rect(0, 0, width, height));
            context.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None }, null,
                new Rect(0, 0, width, height));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        Directory.CreateDirectory(OutputDirectory);
        var path = Path.Combine(OutputDirectory, fileName);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);

        return path;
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

    private sealed class SilentDialogs : IDialogService {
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
