using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HLAFomReader.App.ViewModels;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>What the Registry says about a FOM: its status in the list, its facts and its problems.</summary>
[Collection(WpfCollection.Name)]
public sealed class RegistryDetailsTests {
    private const string UnbalancedFed = "(FED\n (Federation Harbour)\n (FEDversion v1.3)\n (objects (class ObjectRoot))\n (interactions (class InteractionRoot BEST_EFFORT RECEIVE))\n))\n";

    private readonly WpfAppFixture _wpf;

    public RegistryDetailsTests(WpfAppFixture wpf) => _wpf = wpf;

    [Fact]
    public void AFomWithoutProblemsOffersNoProblemsTab() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, Path.Combine(work, TestData.Ieee2010));

            Assert.False(vm.HasProblems);
            Assert.True(vm.IsAboutShown);
            Assert.False(IsDetailsChoiceShown(vm));
            Assert.Equal("No problems", vm.SelectedEntry!.StatusText);
        });
    }

    [Fact]
    public void AFomWithProblemsOffersThemWithTheirNumber() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, WriteUnbalancedFed(work));

            Assert.True(vm.HasProblems);
            Assert.True(IsDetailsChoiceShown(vm));
            Assert.Equal(vm.SelectedEntry!.WarningCount + vm.SelectedEntry.ErrorCount, vm.ProblemCount);
            Assert.False(vm.HasErrorProblems);
            Assert.Contains("warning", vm.SelectedEntry.StatusText, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// Going from a FOM's problems to one that has none shows its facts, not an empty panel, and
    /// coming back returns to the problems.
    /// </summary>
    [Fact]
    public void ChoosingAFomWithoutProblemsShowsItsFacts() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, Path.Combine(work, TestData.Ieee2010));
            var clean = vm.SelectedEntry!.FilePath;
            Register(vm, dialogs, WriteUnbalancedFed(work));
            var damaged = vm.SelectedEntry!.FilePath;

            vm.IsProblemsShown = true;
            Assert.False(vm.IsAboutShown);

            vm.SelectedEntry = vm.Entries.Single(e => e.FilePath == clean);
            Assert.True(vm.IsAboutShown);
            Assert.NotEmpty(vm.Facts);

            vm.SelectedEntry = vm.Entries.Single(e => e.FilePath == damaged);
            Assert.True(vm.IsProblemsShown);
        });
    }

    /// <summary>
    /// Navigating away leaves the old screen alive until it is collected, still bound to the same view
    /// model. Two of those must not keep undoing each other's choice: that loop never ends, so this test then hangs rather than fails.
    /// </summary>
    [Fact]
    public void ScreensLeftBehindDoNotFightOverTheChoice() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, WriteUnbalancedFed(work));
            var leftBehind = new[] { LayOut(vm), LayOut(vm), LayOut(vm) };

            var changes = 0;
            vm.PropertyChanged += (_, e) => {
                if (e.PropertyName == nameof(vm.IsProblemsShown)) changes++;
            };

            vm.IsProblemsShown = true;
            Drain();

            Assert.True(vm.IsProblemsShown);
            Assert.Equal(1, changes);
            GC.KeepAlive(leftBehind);
        });
    }

    [Fact]
    public void ProblemsAreGatheredByKindWithErrorsFirst() {
        var groups = ProblemGroup.Gather(new[] {
            Problem(FomDiagnosticCodes.OmtUnterminatedString, DiagnosticSeverity.Warning, "first"),
            Problem(FomDiagnosticCodes.PairMerged, DiagnosticSeverity.Info, "only a note"),
            Problem(FomDiagnosticCodes.OmtUnterminatedString, DiagnosticSeverity.Warning, "second"),
            Problem(FomDiagnosticCodes.ClassCycle, DiagnosticSeverity.Error, "third"),
        });

        Assert.Equal(2, groups.Count);
        Assert.True(groups[0].HasErrors);
        Assert.Equal("A Closing Quote Is Missing", groups[1].Title);
        Assert.Equal(new[] { "first", "second" }, groups[1].Details);
    }

    [Theory]
    [InlineData(false, false, 0, 0, "No problems", false)]
    [InlineData(false, false, 0, 1, "1 warning", true)]
    [InlineData(false, false, 1, 4, "1 error", false)]
    [InlineData(false, false, 2, 0, "2 errors", false)]
    [InlineData(false, true, 2, 1, "File changed", true)]
    [InlineData(true, false, 2, 1, "File missing", true)]
    public void TheStatusSaysWhatNeedsAttentionFirst(
        bool missing, bool stale, int errors, int warnings, string expected, bool isCaution) {
        var entry = new FomRegistryEntry {
            IsMissing = missing,
            IsStale = stale,
            ErrorCount = errors,
            WarningCount = warnings,
        };

        Assert.Equal(expected, entry.StatusText);
        Assert.Equal(isCaution, entry.NeedsAttention);
    }

    [Fact]
    public void SortingByStatusPutsWhatNeedsAttentionFirst() {
        var clean = new FomRegistryEntry();
        var warnings = new FomRegistryEntry { WarningCount = 10 };
        var oneError = new FomRegistryEntry { ErrorCount = 1, WarningCount = 30 };
        var twoErrors = new FomRegistryEntry { ErrorCount = 2 };
        var missing = new FomRegistryEntry { IsMissing = true };

        Assert.Equal(
            new[] { missing, twoErrors, oneError, warnings, clean },
            new[] { clean, warnings, oneError, twoErrors, missing }.OrderBy(entry => entry.StatusRank));
    }

    [Theory]
    [InlineData("Harbour.xml", null, "Harbour.xml")]
    [InlineData("Harbour.fed", @"C:\FOMs\harbour.omt", "Harbour.fed and .omt")]
    [InlineData("Harbour.fed", @"C:\FOMs\Model.omt", "Harbour.fed and Model.omt")]
    public void TheListNamesEveryFileOfAnEntry(string file, string? companion, string expected) =>
        Assert.Equal(expected, new FomRegistryEntry { FileName = file, CompanionPath = companion }.FilesText);

    /// <summary>A search moves the details on to what it found, and says so when it found nothing.</summary>
    [Fact]
    public void SearchingKeepsTheDetailsOnAListedFom() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, Path.Combine(work, TestData.Ieee2010));
            Register(vm, dialogs, WriteUnbalancedFed(work));
            Assert.EndsWith("unbalanced.fed", vm.SelectedEntry!.FilePath, StringComparison.Ordinal);

            vm.SearchText = TestData.Ieee2010;
            Assert.Equal(TestData.Ieee2010, vm.SelectedEntry!.FileName);
            Assert.False(vm.HasNoMatches);

            vm.SearchText = "no such fom";
            Assert.Null(vm.SelectedEntry);
            Assert.True(vm.HasNoMatches);

            vm.SearchText = "";
            Assert.NotNull(vm.SelectedEntry);
            Assert.False(vm.HasNoMatches);
        });
    }

    [Fact]
    public void ChoosingAFilterAppliesItAndLeavesTheOthers() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, Path.Combine(work, TestData.Ieee2010));
            Register(vm, dialogs, WriteUnbalancedFed(work));

            vm.Filters.Single(f => f.Label == "HLA 1.3").IsActive = true;

            Assert.Equal("unbalanced.fed", Assert.Single(vm.EntriesView.Cast<FomRegistryEntry>()).FileName);
            Assert.Equal("HLA 1.3", Assert.Single(vm.Filters, f => f.IsActive).Label);
        });
    }

    [Fact]
    public void ProblemsTheHeadingExplainsOnlyNameTheirElement() {
        var groups = ProblemGroup.Gather(new[] {
            new FomDiagnostic(DiagnosticSeverity.Warning, FomDiagnosticCategory.Hla13Merge, "long message",
                FomDiagnosticCodes.PairMismatch, sourceFile: @"C:\FOMs\Harbour.fed", subject: "ObjectRoot.Crane"),
            new FomDiagnostic(DiagnosticSeverity.Warning, FomDiagnosticCategory.Completeness, "long message",
                FomDiagnosticCodes.DataTypeNotDefined, subject: "LoadTonnes",
                relatedElements: new[] { "A.a", "B.b", "C.c", "D.d", "E.e" }),
        });

        Assert.Equal("Only in Harbour.fed: ObjectRoot.Crane", Assert.Single(groups[0].Details));
        Assert.Equal("LoadTonnes, used by A.a, B.b, C.c and 2 more", Assert.Single(groups[1].Details));
    }

    [Fact]
    public void AMissingOmtFileIsTheOneNamed() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var omt = Path.Combine(work, TestData.Hla13Omt);
            dialogs.Next = new List<FomRegistrationRequest> { new(true, Path.Combine(work, TestData.Hla13Fed), omt, null) };
            RegistryHarness.Execute(vm.RegisterCommand);
            Assert.Null(vm.FileNotice);

            File.Delete(omt);
            vm.Load();

            Assert.Equal($"{Path.GetFileName(omt)} was not found.", vm.FileNotice);
            Assert.False(vm.CanUpdateFromFile);
        });
    }

    [Fact]
    public void OnlyTheStandardsInUseAreOfferedAsFilters() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, Path.Combine(work, TestData.Ieee2010));

            Assert.Equal(
                new[] { "All", "IEEE 1516-2010", "With Errors" },
                vm.Filters.Where(f => f.IsShown).Select(f => f.Label));
        });
    }

    [Fact]
    public void UnregisteringNamesTheActionAndSaysWhenItIsDone() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            Register(vm, dialogs, Path.Combine(work, TestData.Ieee2010));
            var name = vm.SelectedEntry!.DisplayName;
            var notices = new List<string>();
            vm.NoticeRequested += (_, notice) => notices.Add(notice.Text);

            dialogs.ConfirmAnswer = true;
            vm.UnregisterCommand.Execute(null);

            Assert.Equal("Unregister", Assert.Single(dialogs.Actions));
            Assert.Equal($"{name} was unregistered", Assert.Single(notices));
            Assert.Empty(vm.Entries);
        });
    }

    /// <summary>What the Registry reports is shown by the shell, and goes when it is dismissed.</summary>
    [Fact]
    public void TheShellShowsWhatTheRegistryReports() {
        RegistryHarness.Run(_wpf, (_, dialogs, work, repository) => {
            using var shell = new MainViewModel(repository, dialogs);
            shell.Initialize();
            Assert.Null(shell.Notice);

            Register(shell.Registry, dialogs, Path.Combine(work, TestData.Ieee2010));
            Assert.Equal($"{shell.Registry.SelectedEntry!.DisplayName} was registered", shell.Notice?.Text);

            shell.DismissNoticeCommand.Execute(null);
            Assert.Null(shell.Notice);

            Register(shell.Registry, dialogs, WriteUnbalancedFed(work));
            shell.NoticeActionCommand.Execute(null);
            Assert.Null(shell.Notice);
            Assert.IsType<FomDetailViewModel>(shell.CurrentView);
        });
    }

    private static FomDiagnostic Problem(string code, DiagnosticSeverity severity, string message) =>
        new(severity, FomDiagnosticCategory.Content, message, code);

    private static string WriteUnbalancedFed(string work) {
        var path = Path.Combine(work, "unbalanced.fed");
        File.WriteAllText(path, UnbalancedFed);
        return path;
    }

    private static void Register(RegistryViewModel vm, RegistryHarness.ScriptedDialogs dialogs, string path) {
        dialogs.Next = new List<FomRegistrationRequest> {
            new(path.EndsWith(".fed", StringComparison.OrdinalIgnoreCase), path, null, null),
        };
        RegistryHarness.Execute(vm.RegisterCommand);
        Assert.Empty(dialogs.Errors);
    }

    /// <summary>Whether the screen itself shows the About and Problems choice, not just the view model.</summary>
    private static bool IsDetailsChoiceShown(RegistryViewModel vm) {
        return ((StackPanel)LayOut(vm).FindName("DetailsChoice")!).Visibility == Visibility.Visible;
    }

    private static RegistryView LayOut(RegistryViewModel vm) {
        var view = new RegistryView { DataContext = vm };
        view.Measure(new Size(1280, 800));
        view.Arrange(new Rect(0, 0, 1280, 800));
        Drain();
        return view;
    }

    private static void Drain() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
}
