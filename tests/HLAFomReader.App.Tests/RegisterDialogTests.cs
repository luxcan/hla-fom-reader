using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HLAFomReader.App.Views;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// What the registration dialog turns a file selection into.
/// </summary>
/// <remarks>
/// Reached reflectively rather than by widening the production API for a test's benefit, which is
/// how the other tests get at this window: its constructor is private because callers are meant to
/// use Prompt(), and the request builder is private because nothing but the click handler calls it.
/// </remarks>
[Collection(WpfCollection.Name)]
public sealed class RegisterDialogTests {
    private readonly WpfAppFixture _wpf;

    public RegisterDialogTests(WpfAppFixture wpf) => _wpf = wpf;

    /// <summary>
    /// Several 1516 files are the modules of one FOM, compiled in the order shown.
    /// </summary>
    /// <remarks>
    /// This used to be a question, with "register each one on its own" as the other answer. That
    /// answer produced a registry of modules, and a module read alone is not a small FOM but a
    /// misleading one — most of an extension module's classes can look empty, so comparing it
    /// against a complete FOM reports the absent modules' attributes as deletions somebody authored.
    /// Nothing about the resulting entry says which kind it is, so the rule has to hold at the door.
    /// </remarks>
    [Fact]
    public void SeveralEvolvedFilesBecomeOneEntryCompiledInTheOrderGiven() {
        var modules = new[] {
            @"X:\example\HARBOUR-BASE.xml",
            @"X:\example\Core-FOM-2010.xml",
            @"X:\example\Cargo-Module.xml",
        };

        var requests = BuildRequests(isHla13: false, evolvedPaths: modules, name: "Module stack");

        var request = Assert.Single(requests);

        Assert.True(request.IsCompiled);
        Assert.Equal(modules, request.ModulePaths!.ToArray());
        Assert.Equal("Module stack", request.DisplayName);

        // The entry is filed under the last module, which is where the merged model takes its
        // identity from — the same file an RTI would name the resulting FDD after.
        Assert.Equal(modules[^1], request.PrimaryPath);
    }

    /// <summary>One 1516 file is one plain registration, not a compile of one module.</summary>
    /// <remarks>
    /// A single-file entry carrying a module list would read as composed, which matters once
    /// anything reports on how an entry was assembled or notices that a base it was built from has
    /// been re-registered.
    /// </remarks>
    [Fact]
    public void OneEvolvedFileIsNotACompile() {
        var requests = BuildRequests(
            isHla13: false, evolvedPaths: new[] { @"X:\example\Core-FOM-2010.xml" }, name: null);

        var request = Assert.Single(requests);

        Assert.False(request.IsCompiled);
        Assert.Null(request.ModulePaths);
        Assert.Equal(@"X:\example\Core-FOM-2010.xml", request.PrimaryPath);
    }

    /// <summary>
    /// An HLA 1.3 registration never carries a module list, whatever else is selected.
    /// </summary>
    /// <remarks>
    /// Modules arrived with IEEE 1516-2010. A 1.3 federation loads one FED and that is the whole
    /// model; the FED/OMT pairing is a different operation that happens to also be a merge — two
    /// views of one model rather than several models.
    /// </remarks>
    [Fact]
    public void AnHla13RegistrationIsTheFedAndItsCompanionAndNothingElse() {
        var requests = BuildRequests(
            isHla13: true,
            evolvedPaths: new[] { @"X:\example\ignored.xml", @"X:\example\also-ignored.xml" },
            name: null,
            fedPath: @"X:\example\Harbour.fed",
            omtPath: @"X:\example\Harbour.omt");

        var request = Assert.Single(requests);

        Assert.True(request.IsHla13);
        Assert.False(request.IsCompiled);
        Assert.Null(request.ModulePaths);
        Assert.Equal(@"X:\example\Harbour.fed", request.PrimaryPath);
        Assert.Equal(@"X:\example\Harbour.omt", request.CompanionPath);
    }

    /// <summary>
    /// The dialog no longer offers to register a multi-file selection as separate entries.
    /// </summary>
    /// <remarks>
    /// Named elements are the dialog's contract with its own code-behind, so their absence is the
    /// cheapest honest check that the choice is gone rather than merely hidden — a collapsed radio
    /// button still answers <c>IsChecked</c> and would keep the old path alive.
    /// </remarks>
    [Fact]
    public void TheSeparateRegistrationChoiceIsGone() {
        _wpf.Invoke(() => {
            var window = (Window)Activator.CreateInstance(typeof(RegisterFomWindow), nonPublic: true)!;
            window.ApplyTemplate();

            Assert.Null(window.FindName("SeparateChoice"));
            Assert.Null(window.FindName("CompileChoice"));

            // The order list stayed, because ordering the modules is still the whole input.
            Assert.NotNull(window.FindName("ModuleList"));
            Assert.NotNull(window.FindName("CompileSection"));
        });
    }

    /// <summary>
    /// A second browse adds to the list rather than replacing it, which is the only way a module
    /// list can hold files from more than one folder.
    /// </summary>
    /// <remarks>
    /// One OpenFileDialog returns files from the folder it is looking at and no other, so a list
    /// filled by a single browse is a list from a single folder however many files it holds. Module
    /// stacks are not filed that way: a base FOM and the extension modules built on it arrive as
    /// separate drops. Replacing on each browse made "put them all in one folder first" a
    /// precondition of using the app, which is the app asking the user to rearrange their FOM
    /// library to suit a dialog.
    /// </remarks>
    [Fact]
    public void EachBrowseAddsToTheListInsteadOfReplacingIt() {
        _wpf.Invoke(() => {
            var window = NewDialog();

            AddFiles(window, @"X:\drop-one\Core-FOM-2010.xml");
            AddFiles(window, @"Y:\drop-two\HARBOUR-BASE.xml", @"Y:\drop-two\Cargo-Module.xml");

            Assert.Equal(
                new[] {
                    @"X:\drop-one\Core-FOM-2010.xml",
                    @"Y:\drop-two\HARBOUR-BASE.xml",
                    @"Y:\drop-two\Cargo-Module.xml",
                },
                StagedPaths(window));
        });
    }

    /// <summary>A file already on the list is left where it is rather than staged a second time.</summary>
    /// <remarks>
    /// The merge would not mind — absorbing a module twice is a no-op by design, because dependency
    /// graphs hand it the same base repeatedly. The record of it is what breaks: the entry's
    /// list of modules would name one file twice, a provenance claim nobody made. Easy to hit now that adding is incremental, since re-browsing a folder shows the
    /// files already taken from it.
    /// </remarks>
    [Fact]
    public void AFileAlreadyOnTheListIsNotAddedAgain() {
        _wpf.Invoke(() => {
            var window = NewDialog();

            AddFiles(window, @"X:\example\HARBOUR-BASE.xml", @"X:\example\Cargo-Module.xml");

            // Same file by a different spelling of the same path, which is what a second browse
            // through the same folder produces.
            AddFiles(window, @"X:\example\..\example\harbour-base.XML", @"X:\example\Fleet-Module.xml");

            Assert.Equal(
                new[] {
                    @"X:\example\HARBOUR-BASE.xml",
                    @"X:\example\Cargo-Module.xml",
                    @"X:\example\Fleet-Module.xml",
                },
                StagedPaths(window));
        });
    }

    /// <summary>Files come back off the list one at a time, and the rest keep their order.</summary>
    [Fact]
    public void RemovingTakesOneFileOffAndLeavesTheOrderAlone() {
        _wpf.Invoke(() => {
            var window = NewDialog();
            var list = (ListBox)window.FindName("ModuleList")!;

            AddFiles(window, @"X:\example\a.xml", @"X:\example\b.xml", @"X:\example\c.xml");

            list.SelectedIndex = 1;
            Invoke(window, "RemoveSelectedEvolved");

            Assert.Equal(new[] { @"X:\example\a.xml", @"X:\example\c.xml" }, StagedPaths(window));

            // The row that moved up into the removed one's place, so a run can be cleared with
            // repeated clicks rather than re-aimed after each one.
            Assert.Equal(1, list.SelectedIndex);

            Invoke(window, "RemoveSelectedEvolved");
            Invoke(window, "RemoveSelectedEvolved");

            Assert.Empty(StagedPaths(window));
            Assert.Equal(-1, list.SelectedIndex);
        });
    }

    /// <summary>Each row's own buttons act on that row, whichever one was selected.</summary>
    [Fact]
    public void TheButtonsOnARowActOnThatRow() {
        _wpf.Invoke(() => {
            var window = ShowOffScreen();
            try {
                var list = (ListBox)window.FindName("ModuleList")!;
                AddFiles(window, @"X:\example\a.xml", @"X:\example\b.xml", @"X:\example\c.xml");
                Settle(window);

                Press(list, row: 0, "↓");
                Settle(window);
                Assert.Equal(new[] { @"X:\example\b.xml", @"X:\example\a.xml", @"X:\example\c.xml" }, StagedPaths(window));

                Press(list, row: 2, "↑");
                Settle(window);
                Assert.Equal(new[] { @"X:\example\b.xml", @"X:\example\c.xml", @"X:\example\a.xml" }, StagedPaths(window));

                Press(list, row: 0, "✕");
                Settle(window);
                Assert.Equal(new[] { @"X:\example\c.xml", @"X:\example\a.xml" }, StagedPaths(window));

                // The keyboard follows the file that moved, so the same key press moves it again
                // instead of reaching the window's default button.
                Press(list, row: 0, "↓");
                Settle(window);
                Assert.Same(RowButton(list, row: 1, "↑"), FocusManager.GetFocusedElement(window));
                Press(list, row: 1, "↑");
                Settle(window);

                Assert.False(RowButton(list, row: 0, "↑").IsEnabled, "the first file can be moved up");
                Assert.False(RowButton(list, row: 1, "↓").IsEnabled, "the last file can be moved down");
            } finally {
                window.Close();
            }
        });
    }

    /// <summary>Removing every file leaves the dialog as unfinished as it started.</summary>
    [Fact]
    public void AnEmptiedListBlocksRegisterAgain() {
        _wpf.Invoke(() => {
            var window = NewDialog();
            var register = (Button)window.FindName("RegisterButton")!;

            AddFiles(window, @"X:\example\a.xml");
            Assert.True(register.IsEnabled);

            Invoke(window, "ClearEvolved_Click", window, new RoutedEventArgs());

            Assert.Empty(StagedPaths(window));
            Assert.False(register.IsEnabled);
        });
    }

    /// <summary>The staged list is what the request is built from, in the order it ended up in.</summary>
    [Fact]
    public void WhatIsLeftOnTheListIsWhatGetsCompiled() {
        _wpf.Invoke(() => {
            var window = NewDialog();
            var list = (ListBox)window.FindName("ModuleList")!;

            AddFiles(window, @"X:\a\one.xml", @"X:\b\two.xml");
            AddFiles(window, @"X:\c\three.xml");

            list.SelectedIndex = 1;
            Invoke(window, "RemoveSelectedEvolved");

            var staged = StagedPaths(window);
            var request = Assert.Single(BuildRequests(isHla13: false, evolvedPaths: staged, name: "Stack"));

            Assert.True(request.IsCompiled);
            Assert.Equal(new[] { @"X:\a\one.xml", @"X:\c\three.xml" }, request.ModulePaths!.ToArray());
            Assert.Equal(@"X:\c\three.xml", request.PrimaryPath);
        });
    }

    /// <summary>Adding brings the newest file into view, not just onto the end of the list.</summary>
    /// <remarks>
    /// Setting SelectedIndex does not move a ListBox's viewport, and this list shows about five rows
    /// of however many are staged. Left alone, a sixth file lands below the fold: the list looks
    /// untouched, the count note is the only sign anything happened, and the remove button — enabled,
    /// and aimed at a row nobody can see — takes off a file the user never pointed at. Cheap to lose
    /// again, since the selection line that causes it reads as complete on its own.
    /// </remarks>
    [Fact]
    public void AddingBringsTheNewestFileIntoView() {
        _wpf.Invoke(() => {
            // Shown, not merely measured: bringing a row into view is deferred work that only runs
            // behind a presentation source, so a detached window reports a scroll that never
            // happened rather than one that did.
            var window = ShowOffScreen();

            try {
                var list = (ListBox)window.FindName("ModuleList")!;

                AddFiles(window, Enumerable.Range(1, 9)
                    .Select(n => $@"X:\example\module-{n}.xml")
                    .ToArray());

                Settle(window);

                Assert.Equal(8, list.SelectedIndex);

                var scroller = FindScrollViewer(list);
                Assert.NotNull(scroller);

                Assert.True(scroller!.ViewportHeight < scroller.ExtentHeight,
                    "the list grew tall enough to show all nine files, so this no longer tests anything");

                Assert.True(scroller.VerticalOffset > 0,
                    "the newest file was selected but left below the fold");
            } finally {
                window.Close();
            }
        });
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// The dialog realised on a real presentation source, parked where nobody will see it.
    /// </summary>
    /// <remarks>
    /// Off-screen rather than hidden, and unactivated, which is how the capture tests host a window
    /// without stealing focus from whoever is running the suite. The caller closes it.
    /// </remarks>
    /// <summary>
    /// An OMT that was found beside the FED still follows it when the window opens again, and one the
    /// user chose from elsewhere stays.
    /// </summary>
    [Fact]
    public void AnOmtFoundBesideTheFedIsStillFollowedWhenTheWindowReopens() => _wpf.Invoke(() => {
        var folder = Directory.CreateTempSubdirectory("hlafomreader-pair-").FullName;
        try {
            var (fed, beside, other) = (Path.Combine(folder, "a.fed"), Path.Combine(folder, "a.omt"), Path.Combine(folder, "b.omt"));
            foreach (var file in new[] { fed, beside, other }) File.WriteAllText(file, "");

            Assert.True(IsPaired(beside));
            Assert.False(IsPaired(other));
            Assert.False(IsPaired(null));

            bool IsPaired(string? omt) {
                var window = NewDialog();
                Invoke(window, "StartFrom", new FomRegistrationRequest(true, fed, omt, null));
                var paired = (bool)typeof(RegisterFomWindow)
                    .GetField("_omtWasAutoPaired", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
                window.Close();
                return paired;
            }
        } finally {
            Directory.Delete(folder, recursive: true);
        }
    });

    private static Window ShowOffScreen() {
        var window = NewDialog();

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowActivated = false;
        window.Left = -10000;
        window.Top = -10000;

        window.Show();
        Settle(window);

        return window;
    }

    /// <summary>Lets deferred layout work finish before anything is measured off the window.</summary>
    /// <remarks>
    /// The dispatcher pump is load-bearing. ScrollIntoView defers whenever the row it is asked for
    /// has not been generated yet, which for a virtualising list is most of them, and UpdateLayout
    /// does not pump. Without this a scroll that has merely not happened yet reads as one that never
    /// will.
    /// </remarks>
    private static void Settle(Window window) {
        for (var i = 0; i < 4; i++) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Thread.Sleep(20);
        }

        window.UpdateLayout();
    }


    /// <summary>The first ScrollViewer inside <paramref name="root"/>, which for a ListBox is its own.</summary>
    private static ScrollViewer? FindScrollViewer(DependencyObject root) {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer) return viewer;

            if (FindScrollViewer(child) is { } found) return found;
        }

        return null;
    }

    private static void Press(ListBox list, int row, string label) =>
        RowButton(list, row, label).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>The button reading <paramref name="label"/> on one row of the file list.</summary>
    private static Button RowButton(ListBox list, int row, string label) =>
        Descendants<Button>(list.ItemContainerGenerator.ContainerFromIndex(row))
            .Single(button => Equals(button.Content, label));

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;

            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    /// <summary>A realised dialog, template applied so its named elements exist.</summary>
    private static Window NewDialog() {
        var window = (Window)Activator.CreateInstance(typeof(RegisterFomWindow), nonPublic: true)!;
        window.ApplyTemplate();
        return window;
    }

    /// <summary>
    /// Stages files the way a browse would, one call per trip through the file dialog.
    /// </summary>
    /// <remarks>
    /// Reflective because the only other way in is an OpenFileDialog, and a test cannot press one.
    /// This is the same seam VisualCaptureTests uses on this window rather than a wider production
    /// API kept open for the tests.
    /// </remarks>
    private static void AddFiles(Window window, params string[] paths) {
        Invoke(window, "AddEvolvedFiles", new object[] { paths });
        Invoke(window, "UpdateState");
    }

    /// <summary>The paths staged on the dialog right now, in merge order.</summary>
    private static string[] StagedPaths(Window window) =>
        ((List<string>)typeof(RegisterFomWindow)
            .GetField("_evolvedPaths", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(window)!)
        .ToArray();

    private static void Invoke(Window window, string name, params object?[] arguments) {
        var method = typeof(RegisterFomWindow)
            .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);

        Assert.NotNull(method);
        method!.Invoke(window, arguments.Length == 0 ? null : arguments);
    }

    /// <summary>Calls the dialog's private request builder.</summary>
    private static FomRegistrationRequest[] BuildRequests(
        bool isHla13,
        IReadOnlyList<string> evolvedPaths,
        string? name,
        string fedPath = "",
        string? omtPath = null) {
        var method = typeof(RegisterFomWindow)
            .GetMethod("BuildRequests", BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);

        return (FomRegistrationRequest[])method!
            .Invoke(null, new object?[] { isHla13, fedPath, omtPath, evolvedPaths, name })!;
    }
}
