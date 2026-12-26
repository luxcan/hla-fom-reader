using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Microsoft.Win32;
using HLAFomReader.App.Infrastructure;

namespace HLAFomReader.App.Views;

/// <summary>
/// One registration the user asked for in <see cref="RegisterFomWindow"/>.
/// </summary>
/// <param name="IsHla13">True for an HLA 1.3 federation, false for HLA Evolved / IEEE 1516.</param>
/// <param name="PrimaryPath">The <c>.fed</c> for 1.3, or the <c>.xml</c> for Evolved.</param>
/// <param name="CompanionPath">The <c>.omt</c>/<c>.omd</c> object model that carries the datatypes
/// for an HLA 1.3 federation. <c>null</c> for Evolved, and also for 1.3 when the user chose to
/// register the FED on its own.</param>
/// <param name="DisplayName">Name to register the model under, or <c>null</c> to use the model's
/// own name as parsed out of the file.</param>
/// <param name="ModulePaths">
/// When set, the ordered list of IEEE 1516 FOM modules to compile into this one entry — bases
/// first, exactly as the module list handed to <c>createFederationExecution</c>. <c>PrimaryPath</c>
/// is the last of them, which is the file the entry is filed and named under. <c>null</c> for a
/// registration built from a single file.
/// </param>
/// <param name="ComposedFrom">
/// The modules this registration's file was compiled from, in compile order — file names, not
/// paths. Set once the compile has been written out, at which point <c>PrimaryPath</c> names the
/// saved model rather than a module. Deliberately separate from <c>ModulePaths</c>: that one says
/// "compile these", this one says "remember it came from these", and a request that has been
/// compiled must not look like a request still asking to be.
/// </param>
/// <param name="ShortName">What the Compare screen calls this FOM, or <c>null</c> for its full name.</param>
public sealed record FomRegistrationRequest(
    bool IsHla13,
    string PrimaryPath,
    string? CompanionPath,
    string? DisplayName,
    IReadOnlyList<string>? ModulePaths = null,
    IReadOnlyList<string>? ComposedFrom = null,
    string? ShortName = null) {
    /// <summary>True when this registration compiles several modules into one FOM.</summary>
    public bool IsCompiled => ModulePaths is { Count: > 1 };
}

/// <summary>
/// Guided dialog for adding FOMs to the registry: it asks which standard the model follows and
/// then collects the file — or, for HLA 1.3, the pair of files — that describes it.
/// </summary>
/// <remarks>
/// This holds dialog plumbing only. It never parses or stores anything; the single call into
/// <see cref="FomLoader.DetectStandard"/> exists purely to stop an obviously wrong file being
/// handed over as an OMT. Everything else is the caller's job, driven by the returned requests.
/// </remarks>
/// <summary>One module in the merge-order list, numbered as the user sees it.</summary>
/// <param name="Position">1-based place in the merge order.</param>
/// <param name="FileName">File name alone, which is what the merged entry records itself as built from.</param>
/// <param name="Folder">
/// Name of the folder the file sits in, shown beside it because the list can now hold files from
/// several folders and a file name on its own no longer identifies one. The leaf only: the row has
/// space for a word, and the whole path is on the tooltip.
/// </param>
/// <param name="FullPath">The path, kept for the tooltip and for the request.</param>
/// <param name="CanMoveUp">False for the first file, which has nowhere earlier to go.</param>
/// <param name="CanMoveDown">False for the last file.</param>
public sealed record ModuleRow(
    int Position, string FileName, string Folder, string FullPath, bool CanMoveUp, bool CanMoveDown);

public sealed partial class RegisterFomWindow : Window {
    /// <summary>The FED half of HLA 1.3, as the reader describes it.</summary>
    private static readonly FomFileFormat FedFormat =
        FomLoader.SupportedFormats.First(f => f.Standard == FomStandard.Hla13 && f.HasExtension(".fed"));

    /// <summary>The OMT half of HLA 1.3; its extensions also drive the auto-pairing search.</summary>
    private static readonly FomFileFormat OmtFormat =
        FomLoader.SupportedFormats.First(f => f.Standard == FomStandard.Hla13 && f.HasExtension(".omt"));

    /// <summary>
    /// Every 1516 file staged so far, in the order they will be merged. Added to rather than
    /// replaced by each browse, which is what lets one list hold files from several folders.
    /// </summary>
    private readonly List<string> _evolvedPaths = new();

    /// <summary>
    /// How many files the last add left out for being on the list already, so the dialog can say so
    /// rather than appearing to have ignored the click. Cleared by anything that changes the list
    /// some other way, since the note would then be describing a list that no longer exists.
    /// </summary>
    private int _duplicatesSkipped;

    /// <summary>
    /// Why the chosen OMT cannot be used, or <c>null</c> when there is no OMT or it is fine.
    /// Cached because working it out touches the disk, while the state refresh does not.
    /// </summary>
    private string? _omtError;

    /// <summary>True while the OMT box holds a path this dialog filled in rather than one the user browsed to.</summary>
    private bool _omtWasAutoPaired;

    /// <summary>What the user asked for, or <c>null</c> while the dialog is open or was cancelled.</summary>
    private IReadOnlyList<FomRegistrationRequest>? Requests { get; set; }

    private RegisterFomWindow() {
        InitializeComponent();
        UpdateState();
    }

    /// <summary>Fills the dialog with an earlier answer, so one wrong file does not mean choosing them all again.</summary>
    private void StartFrom(FomRegistrationRequest request) {
        NameBox.Text = request.DisplayName ?? "";
        ShortNameBox.Text = request.ShortName ?? "";

        if (request.IsHla13) {
            Hla13Choice.IsChecked = true;
            SetPath(FedPathBox, request.PrimaryPath);
            SetPath(OmtPathBox, request.CompanionPath ?? "");

            // An OMT found beside the FED goes on following it when another FED is chosen.
            _omtWasAutoPaired = FindCompanionOmt(request.PrimaryPath) is { } beside && SamePath(beside, OmtPathBox.Text);
            ValidateOmt();
        } else {
            AddEvolvedFiles(request.ModulePaths ?? new[] { request.PrimaryPath });
        }

        UpdateState();
    }

    // ---------------------------------------------------------------- events

    private void Standard_Checked(object sender, RoutedEventArgs e) => UpdateState();

    /// <summary>Delete takes the selected file off the list, and Alt with an arrow moves it.</summary>
    private void ModuleList_PreviewKeyDown(object sender, KeyEventArgs e) {
        if (ModuleList.SelectedIndex < 0) return;

        // With Alt held, the arrow arrives as a system key.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var isAltHeld = e.KeyboardDevice.Modifiers == ModifierKeys.Alt;

        if (key == Key.Delete) RemoveSelectedEvolved();
        else if (isAltHeld && key == Key.Up) Move(-1);
        else if (isAltHeld && key == Key.Down) Move(+1);
        else return;

        FocusSelectedRow();
        e.Handled = true;
    }

    /// <summary>The label of the button that takes a file off the list.</summary>
    private const string RemoveLabel = "✕";

    private void Name_Changed(object sender, TextChangedEventArgs e) => UpdateState();

    private void MoveRowUp_Click(object sender, RoutedEventArgs e) => ActOnRow(sender, () => Move(-1));

    private void MoveRowDown_Click(object sender, RoutedEventArgs e) => ActOnRow(sender, () => Move(+1));

    private void RemoveRow_Click(object sender, RoutedEventArgs e) => ActOnRow(sender, RemoveSelectedEvolved);

    /// <summary>
    /// Selects the row whose button was pressed and acts on it. Acting rebuilds the list and the button
    /// goes with it, so the keyboard is put back on the same button of the row now selected: left on the
    /// row itself, a second Enter would press Register.
    /// </summary>
    private void ActOnRow(object sender, Action action) {
        if (sender is not Button { DataContext: ModuleRow row } pressed) return;

        ModuleList.SelectedIndex = row.Position - 1;
        action();

        if (FocusSelectedRow() is not { } container) return;

        // A file that reached the top or bottom has that arrow disabled. The keyboard then goes to the
        // other arrow, never to Remove, which a repeated key press must not trigger.
        var buttons = Descendants<Button>(container).Where(button => button.IsEnabled).ToList();
        (buttons.Find(button => Equals(button.Content, pressed.Content))
         ?? buttons.Find(button => !Equals(button.Content, RemoveLabel)))?.Focus();
    }

    /// <summary>Puts the keyboard on the selected row, or on Add files when the list is empty.</summary>
    /// <returns>The row, or null when there is none.</returns>
    private ListBoxItem? FocusSelectedRow() {
        ModuleList.UpdateLayout();

        if (ModuleList.ItemContainerGenerator.ContainerFromIndex(ModuleList.SelectedIndex) is ListBoxItem container) {
            container.Focus();
            return container;
        }

        AddFilesButton.Focus();
        return null;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;

            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    /// <summary>
    /// Moves the selected module one place through the merge order.
    /// </summary>
    /// <remarks>
    /// The order is the input, not a presentation detail: an RTI merges a module list in the order
    /// it is given, so a base placed after the module extending it produces a different — and wrong
    /// — result. Selection and the keyboard follow the row, so a module can be walked several places
    /// with Alt and an arrow, or by pressing its button again.
    /// </remarks>
    private void Move(int delta) {
        var index = ModuleList.SelectedIndex;
        var target = index + delta;

        if (index < 0 || target < 0 || target >= _evolvedPaths.Count) return;

        (_evolvedPaths[index], _evolvedPaths[target]) = (_evolvedPaths[target], _evolvedPaths[index]);

        RebuildModuleList();
        SelectModule(target);
    }

    private void BrowseFed_Click(object sender, RoutedEventArgs e) {
        var dialog = new OpenFileDialog {
            Title = "Choose the FED File",
            Filter = BuildFilter("HLA 1.3 FED File", FedFormat),
            InitialDirectory = StartingDirectory(FedPathBox.Text),
            CheckFileExists = true,
            CheckPathExists = true,
        };

        if (ModalScrim.ShowModal(dialog, this) != true) return;

        SetPath(FedPathBox, dialog.FileName);

        // Auto-pairing: the OMT almost always sits next to the FED under the same base name, so
        // offer it rather than making the user find the second half of a pair they already have.
        // A path the user browsed to themselves is never overwritten.
        if (OmtPathBox.Text.Length == 0 || _omtWasAutoPaired) {
            var companion = FindCompanionOmt(dialog.FileName);
            SetPath(OmtPathBox, companion ?? "");
            _omtWasAutoPaired = companion is not null;
        }

        ValidateOmt();
        UpdateState();
    }

    private void BrowseOmt_Click(object sender, RoutedEventArgs e) {
        var dialog = new OpenFileDialog {
            Title = "Choose the OMT File",
            Filter = BuildFilter("HLA 1.3 OMT File", OmtFormat),
            InitialDirectory = StartingDirectory(OmtPathBox.Text.Length != 0 ? OmtPathBox.Text : FedPathBox.Text),
            CheckFileExists = true,
            CheckPathExists = true,
        };

        if (ModalScrim.ShowModal(dialog, this) != true) return;

        SetPath(OmtPathBox, dialog.FileName);
        _omtWasAutoPaired = false;

        ValidateOmt();
        UpdateState();
    }

    private void ClearOmt_Click(object sender, RoutedEventArgs e) {
        SetPath(OmtPathBox, "");
        _omtWasAutoPaired = false;

        ValidateOmt();
        UpdateState();
    }

    private void BrowseEvolved_Click(object sender, RoutedEventArgs e) {
        var dialog = new OpenFileDialog {
            Title = "Add FOM Files",
            Filter = BuildFilter(
                "IEEE 1516 FOM",
                FomLoader.SupportedFormats.Where(f => f.Standard != FomStandard.Hla13).ToArray()),
            // Beside the file added last rather than the first: building a list across folders is a
            // walk through them, and the folder just visited is the best guess at where the next
            // file lives.
            InitialDirectory = StartingDirectory(_evolvedPaths.LastOrDefault()),
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = true,
        };

        if (ModalScrim.ShowModal(dialog, this) != true) return;

        AddEvolvedFiles(dialog.FileNames);
        UpdateState();
    }

    /// <summary>
    /// Appends files to the staged list, in the order given, skipping any already on it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Appending rather than replacing is the whole point: one <see cref="OpenFileDialog"/> can only
    /// return files from the folder it is looking at, so a list built by a single browse is a list
    /// from a single folder. Module stacks are not filed that way — a vendor FOM and the
    /// extension modules built on it usually arrive as separate drops, in separate folders, and asking the
    /// user to copy them together first is asking them to edit their FOM library to suit a dialog.
    /// </para>
    /// <para>
    /// The same file twice is dropped rather than staged twice. The merge would not mind; absorbing
    /// a module a second time is a no-op by design, because dependency graphs hand it the same base
    /// repeatedly. What would go wrong is the record of it — the entry's list of
    /// modules would name one file twice, which is a claim about provenance that nobody made.
    /// </para>
    /// </remarks>
    private void AddEvolvedFiles(IEnumerable<string> paths) {
        var added = 0;
        var skipped = 0;

        foreach (var path in paths) {
            if (_evolvedPaths.Any(staged => SamePath(staged, path))) {
                skipped++;
                continue;
            }

            _evolvedPaths.Add(path);
            added++;
        }

        _duplicatesSkipped = skipped;
        RebuildModuleList();

        // Land on the newest file, so the list shows what was just added.
        if (added > 0) SelectModule(_evolvedPaths.Count - 1);
    }

    /// <summary>Takes the selected file off the list and leaves the selection somewhere useful.</summary>
    private void RemoveSelectedEvolved() {
        var index = ModuleList.SelectedIndex;
        if (index < 0) return;

        _evolvedPaths.RemoveAt(index);

        // The skipped-duplicates note described the list as the last add left it. Once a file has
        // been taken back off, it is reporting on a list the user has since taken apart.
        _duplicatesSkipped = 0;

        RebuildModuleList();

        // Whatever moved up into the removed row's place, so a run of files can be cleared with
        // repeated clicks rather than re-aimed after each one. Count - 1 is -1 on the last removal,
        // which is the empty list's correct selection anyway.
        SelectModule(Math.Min(index, _evolvedPaths.Count - 1));

        UpdateState();
    }

    private void ClearEvolved_Click(object sender, RoutedEventArgs e) {
        _evolvedPaths.Clear();
        _duplicatesSkipped = 0;

        RebuildModuleList();
        UpdateState();
    }

    private void Register_Click(object sender, RoutedEventArgs e) {
        // The button is only enabled when this holds, but re-checking costs nothing and keeps
        // Enter-on-default from ever producing a half-filled request.
        if (!IsValid()) return;

        Requests = BuildRequests(
            Hla13Choice.IsChecked == true,
            FedPathBox.Text,
            OmtPathBox.Text.Length == 0 ? null : OmtPathBox.Text,
            _evolvedPaths,
            string.IsNullOrWhiteSpace(NameBox.Text) ? null : NameBox.Text.Trim())
            .Select(request => request with {
                ShortName = string.IsNullOrWhiteSpace(ShortNameBox.Text) ? null : ShortNameBox.Text.Trim(),
            })
            .ToArray();

        DialogResult = true;
    }

    /// <summary>
    /// The registrations a given selection describes. Always exactly one.
    /// </summary>
    /// <remarks>
    /// Separated from the click handler so the rule it encodes can be checked without a window —
    /// setting <see cref="Window.DialogResult"/> throws on anything that was not shown as a dialog,
    /// which puts the assertion on the far side of an exception. The rule is worth pinning because
    /// changing it is silent: several 1516 files are the modules of one FOM, compiled in the order
    /// given, and never one entry each. A registry of modules looks exactly like a registry of small
    /// FOMs, and only reveals itself as wrong once something is compared against one of them.
    /// </remarks>
    private static FomRegistrationRequest[] BuildRequests(
        bool isHla13,
        string fedPath,
        string? omtPath,
        IReadOnlyList<string> evolvedPaths,
        string? name) {
        if (isHla13)
            return new[] { new FomRegistrationRequest(true, fedPath, omtPath, name) };

        // PrimaryPath is the last path because the merged model takes its identity from the last
        // module, and that is the file the entry is filed under. ModulePaths stays null for a single
        // file so nothing downstream treats a lone FOM as a one-module compile.
        return new[] {
            new FomRegistrationRequest(
                false, evolvedPaths[^1], null, name,
                evolvedPaths.Count > 1 ? evolvedPaths.ToArray() : null),
        };
    }

    /// <summary>Refills the order list from the current paths, keeping the numbers in step.</summary>
    private void RebuildModuleList() {
        ModuleList.ItemsSource = _evolvedPaths
            .Select((path, index) => new ModuleRow(
                index + 1, System.IO.Path.GetFileName(path), LeafFolderOf(path), path,
                CanMoveUp: index > 0, CanMoveDown: index < _evolvedPaths.Count - 1))
            .ToList();
    }

    /// <summary>Selects a row and brings it into view. Pass -1 to select nothing.</summary>
    /// <remarks>
    /// The scroll is not a nicety. Setting <see cref="Selector.SelectedIndex"/> does not move a
    /// <see cref="ListBox"/>'s viewport, and this one shows five rows of however many are staged, so
    /// a selection made in code can sit below the fold, where the Delete key would act on a row
    /// nobody can see. Adding a sixth file would then leave the list looking
    /// untouched and the next press of remove would take off a file the user never pointed at.
    /// </remarks>
    private void SelectModule(int index) {
        ModuleList.SelectedIndex = index;

        if (index < 0 || index >= ModuleList.Items.Count) return;

        // Laid out first so the rows exist. ScrollIntoView on a list whose containers have not been
        // generated yet does not scroll; it posts itself back to the dispatcher and hopes, which is
        // a promise this method cannot keep to a caller that returns straight into more work.
        ModuleList.UpdateLayout();
        ModuleList.ScrollIntoView(ModuleList.Items[index]);
    }

    /// <summary>
    /// True when the selection is a module list rather than a single file.
    /// </summary>
    /// <remarks>
    /// Several 1516 files chosen at once are the modules of one FOM, always. This used to be a
    /// question put to the user, with registering them separately as the other answer; that answer
    /// produced a registry of modules, and a module on its own is not a small FOM but a misleading
    /// one. Registering unrelated FOMs is one file at a time.
    /// </remarks>
    private bool IsCompiling => Hla13Choice.IsChecked != true && _evolvedPaths.Count > 1;

    /// <summary>Closing from the caption button leaves <see cref="Window.DialogResult"/> null, which reads as a cancel.</summary>
    // ---------------------------------------------------------------- state

    /// <summary>
    /// Brings every conditional part of the window into line with the current selection: which
    /// standard's file rows are on show, which notes apply, and whether Register can be pressed.
    /// </summary>
    private void UpdateState() {
        // Checked fires while the XAML is still being loaded, before the later named elements exist.
        if (!IsInitialized) return;

        var isHla13 = Hla13Choice.IsChecked == true;

        Hla13Files.Visibility = isHla13 ? Visibility.Visible : Visibility.Collapsed;
        EvolvedFiles.Visibility = isHla13 ? Visibility.Collapsed : Visibility.Visible;

        // --- HLA 1.3 annotations
        var hasOmt = OmtPathBox.Text.Length != 0;
        ClearOmtButton.Visibility = hasOmt ? Visibility.Visible : Visibility.Collapsed;
        OmtPairedNote.Visibility = hasOmt && _omtWasAutoPaired ? Visibility.Visible : Visibility.Collapsed;
        OmtMissingWarning.Visibility = hasOmt ? Visibility.Collapsed : Visibility.Visible;
        ShowText(Hla13Error, _omtError);

        // --- Evolved annotations
        var staged = _evolvedPaths.Count;

        EmptyListNote.Visibility = staged == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearEvolvedButton.IsEnabled = staged != 0;

        // Selection is what the Delete key acts on, so a list with rows in it must never be sitting
        // on none of them.
        if (staged > 0 && ModuleList.SelectedIndex < 0) SelectModule(0);

        ShowText(EvolvedAddNote, _duplicatesSkipped switch {
            0 => null,
            1 => "One file was already on the list and was not added again.",
            var n => $"{n} files were already on the list and were not added again.",
        });

        // Files can come from anywhere now, so two modules can share a name without being the same
        // file. What the entry remembers being compiled from is file names alone — deliberately, as
        // paths stop being true the moment somebody moves the files — so the clash is allowed but
        // leaves the entry unable to say which was which.
        var clashes = AmbiguousModuleNames();
        ShowText(EvolvedNameWarning, clashes.Length == 0
            ? null
            : $"More than one file is called {string.Join(", ", clashes)}. The registry lists modules "
              + "by file name only, so you will not be able to tell them apart.");

        // --- Compiling several modules into one FOM.
        //
        // HLA 1.3 never offers this. Modules arrived with IEEE 1516-2010; a 1.3 federation loads one
        // FED and that is the whole model. The FED/OMT pairing above is a different operation that
        // happens to also be a merge — two views of one model rather than several models — and
        // conflating them would suggest a 1.3 FOM could be assembled from parts, which it cannot.
        var compiling = IsCompiling;
        CompileSection.Visibility = compiling ? Visibility.Visible : Visibility.Collapsed;

        // The name box is always shown — every registration this dialog produces is a single entry,
        // so there is no longer a case where one name would have to describe several of them — but
        // what it is for changes. A single file carries its own model name to fall back on; a
        // compiled set does not, and would otherwise be filed under whichever module came last.
        NameLabel.Text = compiling ? "Name" : "Name (optional)";
        NameBox.Tag = compiling
            ? "Name the joined FOM"
            : "Leave blank to use the FOM's own name";

        // --- Footer
        RegisterButton.IsEnabled = IsValid();
        ShowText(BlockedHint, RegisterButton.IsEnabled ? null : BlockedReason(isHla13));
    }

    /// <summary>True when the current selection describes at least one registration that can go ahead.</summary>
    private bool IsValid() => Hla13Choice.IsChecked == true
        ? FedPathBox.Text.Length != 0 && _omtError is null
        : _evolvedPaths.Count != 0 && (!IsCompiling || NameBox.Text.Trim().Length != 0);

    /// <summary>The line shown beside a disabled Register button, saying what is still missing.</summary>
    private string BlockedReason(bool isHla13) {
        if (!isHla13) {
            return _evolvedPaths.Count == 0
                ? "Add at least one file."
                : "Give the joined FOM a name.";
        }

        return _omtError is not null ? "Choose another OMT file." : "Choose the FED file.";
    }

    /// <summary>
    /// Decides whether the chosen OMT can be used, caching the answer in <see cref="_omtError"/>.
    /// </summary>
    /// <remarks>
    /// The reader reports both HLA 1.3 dialects as <see cref="FomStandard.Hla13"/>, so the check is
    /// deliberately coarse: it rejects anything that is not a 1.3 document at all — an Evolved XML,
    /// say — and anything that is plainly the FED again. Whether the file is a well-formed object
    /// model is for the parser to say, not this dialog.
    /// </remarks>
    private void ValidateOmt() {
        _omtError = null;

        var omt = OmtPathBox.Text;
        if (omt.Length == 0) return;

        if (SamePath(omt, FedPathBox.Text)) {
            _omtError = "This is the FED file again. Choose the .omt or .omd file that goes with it.";
            return;
        }

        if (FedFormat.HasExtension(System.IO.Path.GetExtension(omt))) {
            _omtError = "This is a FED file. Choose the .omt or .omd file that goes with it.";
            return;
        }

        if (FomLoader.DetectStandard(omt) != FomStandard.Hla13)
            _omtError = "This is not an HLA 1.3 OMT file. Choose the .omt or .omd file that goes with the FED file.";
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// Builds an <c>OpenFileDialog.Filter</c> from the reader's own format table, so the masks can
    /// never drift from the extensions the parser actually accepts.
    /// </summary>
    private static string BuildFilter(string label, params FomFileFormat[] formats) {
        // The three 1516 revisions share .xml/.fdd, so they collapse into one group: separate
        // entries would filter identically and detection is by content anyway.
        var extensions = formats
            .SelectMany(f => f.Extensions)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var mask = string.Join(";", extensions.Select(e => "*" + e));

        return $"{label} ({mask})|{mask}|All Files (*.*)|*.*";
    }

    /// <summary>
    /// File names staged more than once, which only became reachable once the list could span
    /// folders — within one folder a repeated name is the same file, and those are dropped on the
    /// way in.
    /// </summary>
    private string[] AmbiguousModuleNames() => _evolvedPaths
        .Select(path => System.IO.Path.GetFileName(path))
        .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
        .Where(group => group.Count() > 1)
        .Select(group => group.Key)
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    /// <summary>
    /// The name of the folder holding <paramref name="path"/>, or "" when it has none.
    /// </summary>
    /// <remarks>
    /// Deliberately not <see cref="DirectoryOf"/>: this is for a label, so it must not depend on the
    /// folder still being there, and it wants the leaf rather than the whole path — the row has
    /// space for a word, and the tooltip already carries the path in full.
    /// </remarks>
    private static string LeafFolderOf(string path) {
        try {
            var folder = System.IO.Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder)) return "";

            // A root such as C:\ has no name of its own; trimming leaves "C:" to show instead.
            var leaf = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(folder));
            return leaf.Length != 0 ? leaf : folder;
        } catch (ArgumentException) {
            return "";
        }
    }

    /// <summary>The sibling OMT of <paramref name="fedPath"/>, or <c>null</c> when there is none.</summary>
    private static string? FindCompanionOmt(string fedPath) {
        foreach (var extension in OmtFormat.Extensions) {
            string candidate;
            try {
                candidate = System.IO.Path.ChangeExtension(fedPath, extension);
            } catch (ArgumentException) {
                return null;
            }

            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>Puts a path in a read-only box and keeps its tooltip in step, since long paths are clipped.</summary>
    private static void SetPath(System.Windows.Controls.TextBox box, string path) {
        box.Text = path;
        box.ToolTip = path.Length == 0 ? null : path;
    }

    /// <summary>Shows a message line, or hides it entirely when there is nothing to say.</summary>
    private static void ShowText(System.Windows.Controls.TextBlock block, string? message) {
        block.Text = message ?? "";
        block.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Where a file dialog should open: next to what is already chosen, or nowhere in particular —
    /// an empty string leaves Windows to fall back on its own last-used location.
    /// </summary>
    private static string StartingDirectory(string? knownPath) =>
        string.IsNullOrEmpty(knownPath) ? "" : DirectoryOf(knownPath);

    /// <summary>The folder holding <paramref name="path"/>, or "" when it has none or does not exist.</summary>
    private static string DirectoryOf(string path) {
        try {
            var folder = System.IO.Path.GetDirectoryName(path);
            return !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : "";
        } catch (ArgumentException) {
            return "";
        }
    }

    /// <summary>True when two paths name the same file, allowing for casing and relative segments.</summary>
    private static bool SamePath(string left, string right) {
        if (left.Length == 0 || right.Length == 0)
            return false;

        try {
            return string.Equals(
                System.IO.Path.GetFullPath(left),
                System.IO.Path.GetFullPath(right),
                StringComparison.OrdinalIgnoreCase);
        } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---------------------------------------------------------------- entry point

    /// <summary>
    /// Shows the dialog and returns the registrations the user asked for, or <c>null</c> if they
    /// cancelled. Always exactly one: an HLA 1.3 FED with its OMT, a single 1516 FOM, or the module
    /// list that compiles into one.
    /// </summary>
    /// <param name="owner">Window to centre on; <c>null</c> centres on the screen.</param>
    /// <param name="startFrom">An earlier answer to begin with, or <c>null</c> to start empty.</param>
    public static IReadOnlyList<FomRegistrationRequest>? Prompt(Window? owner, FomRegistrationRequest? startFrom = null) {
        var dialog = new RegisterFomWindow();
        if (startFrom is not null) dialog.StartFrom(startFrom);

        if (owner is not null)
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        return ModalScrim.ShowModal(dialog) == true ? dialog.Requests : null;
    }
}
