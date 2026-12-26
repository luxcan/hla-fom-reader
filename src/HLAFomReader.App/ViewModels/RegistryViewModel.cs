using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.Converters;
using HLAFomReader.App.Views;
using HLAFomReader.Core;
using HLAFomReader.Core.Registry;
using HLAFomReader.Core.Serialization;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.ViewModels;

/// <summary>One chip in the standard filter row.</summary>
public sealed class StandardFilter : ObservableObject {
    private bool _isActive;
    private int _count;

    public StandardFilter(string label, FomStandard? standard, bool errorsOnly = false) {
        Label = label;
        Standard = standard;
        ErrorsOnly = errorsOnly;
    }

    public string Label { get; }

    /// <summary>Null means "all standards".</summary>
    public FomStandard? Standard { get; }

    /// <summary>When true this chip selects entries that failed to parse cleanly, regardless of standard.</summary>
    public bool ErrorsOnly { get; }

    public bool IsActive {
        get => _isActive;
        set {
            if (SetProperty(ref _isActive, value)) OnPropertyChanged(nameof(IsShown));
        }
    }

    public int Count {
        get => _count;
        set {
            if (SetProperty(ref _count, value)) OnPropertyChanged(nameof(IsShown));
        }
    }

    /// <summary>A standard no registered FOM follows is left off the row, unless it is the one in use.</summary>
    public bool IsShown => Standard is null || Count > 0 || IsActive;

    public bool Matches(FomRegistryEntry entry) =>
        ErrorsOnly ? entry.HasErrors
        : Standard is null || entry.Standard == Standard.Value;
}

/// <summary>One line of the details panel, such as "Version" and "1.0".</summary>
public sealed record DetailFact(string Label, string Value);

/// <summary>
/// The Registry screen: register FOM/FED files into the SQLite store, then inspect exactly what
/// the parser understood.
/// </summary>
public sealed class RegistryViewModel : ViewModelBase {
    /// <summary>How many undefined datatype names a refused registration lists.</summary>
    private const int UndefinedNamesShown = 6;

    private readonly IFomRepository _repository;
    private readonly IDialogService _dialogs;

    private FomRegistryEntry? _selectedEntry;
    private FomDocument? _selectedDocument;
    private string? _storedReadError;
    private string _searchText = "";
    private StandardFilter _activeFilter;
    private bool _isProblemsChosen;

    public RegistryViewModel(IFomRepository repository, IDialogService dialogs) {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        Filters = new ObservableCollection<StandardFilter> {
            new("All", null),
            new("HLA 1.3", FomStandard.Hla13),
            new("IEEE 1516-2000", FomStandard.Ieee1516_2000),
            new("IEEE 1516-2010", FomStandard.Ieee1516_2010),
            new("IEEE 1516-2025", FomStandard.Ieee1516_2025),
            new("With Errors", null, errorsOnly: true),
        };

        _activeFilter = Filters[0];
        _activeFilter.IsActive = true;
        foreach (var filter in Filters)
            filter.PropertyChanged += OnFilterChanged;

        EntriesView = CollectionViewSource.GetDefaultView(Entries);
        EntriesView.Filter = FilterEntry;

        RegisterCommand = new AsyncRelayCommand(RegisterAsync);
        ReparseCommand = new AsyncRelayCommand(ReparseSelectedAsync, () => SelectedEntry is not null);
        FindFileCommand = new RelayCommand(() => FindMissingFile());
        RenameCommand = new RelayCommand(RenameSelected, () => SelectedEntry is not null);
        UnregisterCommand = new RelayCommand(UnregisterSelected, () => SelectedEntry is not null);
        ClearSearchCommand = new RelayCommand(() => SearchText = "");
        OpenContainingFolderCommand = new RelayCommand(OpenContainingFolder, () => SelectedEntry is not null);
        CopyPathCommand = new RelayCommand(CopyPath, () => SelectedEntry is not null);
        OpenDetailCommand = new RelayCommand(OpenDetail, () => SelectedEntry is not null);
    }

    /// <summary>Raised whenever the set of registered FOMs changes, so the shell and Compare screen refresh.</summary>
    public event EventHandler? RegistryChanged;

    /// <summary>
    /// Raised when the user asks to inspect one FOM in full — by double-clicking its row. The shell
    /// answers by swapping in the detail screen; this view model does not own navigation.
    /// </summary>
    public event EventHandler<FomRegistryEntry>? DetailRequested;

    /// <summary>Raised with something to tell the user in passing, for the shell to show.</summary>
    public event EventHandler<Notice>? NoticeRequested;

    public ObservableCollection<FomRegistryEntry> Entries { get; } = new();
    public ICollectionView EntriesView { get; }
    public ObservableCollection<StandardFilter> Filters { get; }

    /// <summary>The selected FOM's facts, one per line of the details panel.</summary>
    public ObservableCollection<DetailFact> Facts { get; } = new();

    /// <summary>What was wrong with the selected FOM's files, gathered by kind of problem.</summary>
    public ObservableCollection<ProblemGroup> Problems { get; } = new();

    public AsyncRelayCommand RegisterCommand { get; }
    public AsyncRelayCommand ReparseCommand { get; }
    public RelayCommand FindFileCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand UnregisterCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand OpenContainingFolderCommand { get; }
    public RelayCommand CopyPathCommand { get; }

    /// <summary>Opens the full-width explorer for the selected entry. Bound to row double-click.</summary>
    public RelayCommand OpenDetailCommand { get; }

    public string Title => "Registry";

    public FomRegistryEntry? SelectedEntry {
        get => _selectedEntry;
        set {
            if (!SetProperty(ref _selectedEntry, value)) return;

            LoadSelectedDocument();
            ReparseCommand.RaiseCanExecuteChanged();
            UnregisterCommand.RaiseCanExecuteChanged();
            RenameCommand.RaiseCanExecuteChanged();
            OpenContainingFolderCommand.RaiseCanExecuteChanged();
            CopyPathCommand.RaiseCanExecuteChanged();
            OpenDetailCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    public bool HasSelection => SelectedEntry is not null;

    /// <summary>The fully rehydrated document for <see cref="SelectedEntry"/>, read back from SQLite.</summary>
    public FomDocument? SelectedDocument {
        get => _selectedDocument;
        private set => SetProperty(ref _selectedDocument, value);
    }

    /// <summary>
    /// Why the selected entry could not be read back from the registry database, or null when it was.
    /// </summary>
    /// <remarks>
    /// Kept apart from <see cref="Problems"/>: those are what the library found in the FOM, and
    /// this is the app failing to read its own store, which says nothing about the FOM.
    /// </remarks>
    public string? StoredReadError {
        get => _storedReadError;
        private set => SetProperty(ref _storedReadError, value);
    }

    /// <summary>How many warnings and errors the selected FOM has.</summary>
    public int ProblemCount => Problems.Sum(group => group.Details.Count);

    /// <summary>False for a FOM with nothing wrong, which is then shown with no Problems choice at all.</summary>
    public bool HasProblems => Problems.Count > 0;

    /// <summary>True when any of the selected FOM's problems is an error rather than a warning.</summary>
    public bool HasErrorProblems => Problems.Any(group => group.HasErrors);

    /// <summary>
    /// Whether the panel lists the problems instead of the facts. The choice is kept from one FOM to
    /// the next, but a FOM without problems always shows its facts.
    /// </summary>
    public bool IsProblemsShown {
        get => _isProblemsChosen && HasProblems;
        set {
            if (SetProperty(ref _isProblemsChosen, value)) OnPropertyChanged(nameof(IsAboutShown));
        }
    }

    public bool IsAboutShown {
        get => !IsProblemsShown;
        set => IsProblemsShown = !value;
    }

    /// <summary>The selected FOM's own account of itself: its description, or failing that its purpose.</summary>
    /// <remarks>Without the indenting that lines carry over from the way a FOM file is laid out.</remarks>
    public string? About {
        get {
            var text = string.IsNullOrWhiteSpace(SelectedEntry?.Description)
                ? SelectedEntry?.Purpose
                : SelectedEntry.Description;

            return text is null ? null : string.Join("\n", text.Split('\n', StringSplitOptions.TrimEntries)).Trim();
        }
    }

    /// <summary>What is wrong with the selected FOM's file on disk, or null when it is there and unchanged.</summary>
    public string? FileNotice => SelectedEntry switch {
        { IsMissing: true } entry => $"{Path.GetFileName(MissingPath(entry) ?? entry.FilePath)} was not found.",
        { IsStale: true } => "The file has changed since you registered it.",
        _ => null,
    };

    /// <summary>What to do about <see cref="FileNotice"/>.</summary>
    public string FileNoticeDetail => SelectedEntry is { IsMissing: true }
        ? "It may have been moved, renamed or deleted, or its drive may not be connected. "
          + "You can still explore and compare the copy in the registry."
        : "Read it again to update the registry.";

    /// <summary>True when reading the file again would bring a changed file up to date.</summary>
    public bool CanUpdateFromFile => SelectedEntry is { IsStale: true };

    /// <summary>True when one of the files is gone, so the user can say where it is now.</summary>
    public bool CanFindFile => SelectedEntry is { IsMissing: true };

    public string SearchText {
        get => _searchText;
        set {
            if (SetProperty(ref _searchText, value)) {
                RefreshList();
                OnPropertyChanged(nameof(HasSearchText));
            }
        }
    }

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    public StandardFilter ActiveFilter {
        get => _activeFilter;
        private set => SetProperty(ref _activeFilter, value);
    }

    public bool IsEmpty => Entries.Count == 0;

    /// <summary>True when there are FOMs but the search and filter leave none of them.</summary>
    public bool HasNoMatches => Entries.Count > 0 && EntriesView.IsEmpty;

    /// <summary>Reloads every entry from the database and re-checks the files on disk.</summary>
    public void Load() {
        var previous = SelectedEntry;

        var entries = _repository.ListEntries();
        _repository.RefreshFileState(entries);

        Entries.Clear();
        foreach (var entry in entries)
            Entries.Add(entry);

        UpdateFilterCounts();

        // Reading a FOM again stores it as a new entry, so then only its file says which one it was.
        SelectedEntry = previous is null
            ? null
            : Entries.FirstOrDefault(e => e.Id == previous.Id)
              ?? Entries.FirstOrDefault(e => string.Equals(e.FilePath, previous.FilePath, StringComparison.OrdinalIgnoreCase));
        RefreshList();

        OnPropertyChanged(nameof(IsEmpty));
        RegistryChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task RegisterAsync() {
        FomRegistrationRequest? startFrom = null;

        do {
            var chosen = _dialogs.RequestRegistrations(startFrom);
            if (chosen is null || chosen.Count == 0) return;

            // A refusal that other files could put right reopens the window with this answer in it.
            startFrom = await RegisterAsync(chosen).ConfigureAwait(true) ? null : chosen[0];
        }
        while (startFrom is not null);
    }

    /// <returns>False when the user wants to change which files they chose.</returns>
    private async Task<bool> RegisterAsync(IReadOnlyList<FomRegistrationRequest> chosen) {
        // Compiling comes first and separately, because it produces a file that did not exist a
        // moment ago. Everything past this line is registering files off disk, which is what it
        // always was.
        if (await CompileAndSaveAsync(chosen).ConfigureAwait(true) is not { } requests) return false;
        if (requests.Count == 0) return true;

        List<RegistrationOutcome> outcomes;
        using (BeginBusy("Reading the FOM")) {
            outcomes = await Task.Run(() => RegisterRequests(requests)).ConfigureAwait(true);
            outcomes = await RetryFilesInUseAsync(requests, outcomes).ConfigureAwait(true);
        }

        var isSettled = ReportFailures(outcomes);

        foreach (var entry in outcomes.Select(o => o.Entry).OfType<FomRegistryEntry>())
            Announce($"{entry.DisplayName} was registered", "Explore", () => DetailRequested?.Invoke(this, entry));

        Load();

        // Land the user on something they just registered.
        var firstNew = Entries.FirstOrDefault(e =>
            requests.Any(r => string.Equals(r.PrimaryPath, e.FilePath, StringComparison.OrdinalIgnoreCase)));
        if (firstNew is not null) Reveal(firstNew);

        return isSettled;
    }

    /// <summary>
    /// Turns each compiled request into an ordinary one by building the model its modules describe
    /// and writing it out as a file the user names and places.
    /// </summary>
    /// <returns>
    /// The requests to go on and register. A compile the user cancelled or that failed is dropped
    /// from the list rather than registered from its modules. Null when the user wants to change
    /// which modules they chose.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The compiled FOM becomes a real file for a reason that outlasts this method. Registering the
    /// merge from memory left the entry's path pointing at the last module, so the registry said a
    /// model was a file that did not contain it: re-parsing that entry would quietly reload one
    /// module in place of the whole model, and every count on screen would drop without anything
    /// having gone wrong. Saving it makes the entry's file and the entry's contents the same thing
    /// again, and a re-parse re-reads the compiled model because that is now what is on disk.
    /// </para>
    /// <para>
    /// The prompt comes after the merge, not before it, so nobody is asked where to put a file that
    /// then turns out not to be buildable.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<FomRegistrationRequest>?> CompileAndSaveAsync(
        IReadOnlyList<FomRegistrationRequest> requests) {
        if (!requests.Any(r => r.IsCompiled)) return requests;

        var resolved = new List<FomRegistrationRequest>(requests.Count);

        foreach (var request in requests) {
            if (!request.IsCompiled) {
                resolved.Add(request);
                continue;
            }

            var modulePaths = request.ModulePaths!;
            FomLoadResult merged;

            using (BeginBusy($"Joining {modulePaths.Count} modules")) {
                try {
                    merged = await Task.Run(() => FomLoader.Load(modulePaths)).ConfigureAwait(true);
                } catch (Exception ex) {
                    _dialogs.ShowError(JoinFailedTitle, "Nothing was saved or registered. Check the files, then register them again.", ErrorDetails.Of(ex));
                    return null;
                }
            }

            // A module that could not be read leaves a model with a hole in it, and saving that
            // would put a file on disk that looks like the whole federation and is not. The same goes
            // for a set that leaves datatypes undefined, which registering the saved file would refuse.
            if ((WhyNotCompiled(merged) ?? WhyIncomplete(merged)) is { } failure) {
                if (Offer(failure)) return null;
                continue;
            }

            // Two modules defining the same element differently is a problem with the module set,
            // not with the merge. First-writer-wins already resolved it; saying so is the only way
            // the user finds out that one of the two definitions is not in the file they are about
            // to save.
            var conflicts = merged.Diagnostics
                .Where(d => d.Code == FomDiagnosticCodes.ModuleMergeConflict)
                .Select(DescribeConflict)
                .ToList();

            if (conflicts.Count > 0 && !ConfirmDespiteConflicts(conflicts)) return null;

            // The merge inherits the last module's identification, dependency references included,
            // so without this the compiled file would go on asking for the very modules it now
            // contains.
            var compiled = CompiledFomStamp.Stamp(merged.Document, request.DisplayName,
                modulePaths.Select(Path.GetFileName).ToList()!);

            var target = _dialogs.SaveFile(
                "Save the Joined FOM",
                "IEEE 1516 FOM (*.xml)|*.xml|All Files (*.*)|*.*",
                SuggestedFileName(request),
                "xml");

            if (target is null) return null;

            try {
                await Task.Run(() => Ieee1516XmlWriter.Write(compiled, target)).ConfigureAwait(true);
            } catch (Exception ex) {
                _dialogs.ShowError("The Joined FOM Could Not Be Saved",
                    $"{Path.GetFileName(target)} could not be written, so nothing was registered. "
                    + "Try again, or choose another name or folder.", ErrorDetails.Of(ex));
                return null;
            }

            // From here it is a FOM file like any other, and is registered as one. Nothing
            // downstream needs to know it was compiled, because nothing downstream has to reassemble
            // it — the file on disk is the whole model.
            resolved.Add(new FomRegistrationRequest(
                false, target, null, request.DisplayName,
                ModulePaths: null,
                ComposedFrom: modulePaths.Select(Path.GetFileName).ToList()!,
                ShortName: request.ShortName));
        }

        return resolved;
    }

    private bool ConfirmDespiteConflicts(IReadOnlyList<string> conflicts) =>
        _dialogs.Confirm(
            $"{CountText.Of(conflicts.Count, "Item Is", "Items Are")} Defined Differently in Your Modules",
            "If you continue, the FOM uses the definition from whichever module comes first in your list.\n\n"
            + FirstLines(conflicts),
            "Continue");

    /// <summary>Which module's definition is used, and which is not.</summary>
    private static string DescribeConflict(FomDiagnostic conflict) => conflict.RelatedElements is [var kept, var other]
        ? $"{conflict.Subject}: uses {Path.GetFileName(kept)}, not {Path.GetFileName(other)}"
        : conflict.Message;

    /// <summary>
    /// Why the result of loading a module set cannot be saved as a compiled FOM, or null when it can.
    /// </summary>
    /// <remarks>
    /// Refused when nothing was read, or when a module could not be read — missing, undecodable or
    /// not well-formed XML — or the set could not be put together at all. A problem inside one
    /// module's content is not a refusal: the readers recover what they can, as they do when one
    /// file is registered.
    /// </remarks>
    private static Refusal? WhyNotCompiled(FomLoadResult result) {
        var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        var unreadable = errors.Where(d => d.Category is FomDiagnosticCategory.Reading or FomDiagnosticCategory.Loader).ToList();

        if (!result.IsEmpty && unreadable.Count == 0) return null;

        var files = unreadable.Select(d => d.SourceFile).OfType<string>().Select(Path.GetFileName).Distinct().ToList();

        return new Refusal(JoinFailedTitle,
            files.Count == 0
                ? "Nothing could be read from these modules."
                : $"{string.Join(", ", files)} could not be read, so the FOM would have parts missing.",
            "Choose Other Files",
            errors.Count == 0 ? null : FirstLines(errors.Select(d => d.SourceFile is null
                ? d.Message
                : $"{Path.GetFileName(d.SourceFile)}: {d.Message}").ToList()));
    }

    /// <summary>The first eight of <paramref name="lines"/>, one per line, saying how many more there are.</summary>
    private static string FirstLines(IReadOnlyList<string> lines) {
        const int shownAtMost = 8;

        var shown = string.Join("\n", lines.Take(shownAtMost));
        var more = lines.Count > shownAtMost ? $"\n\nAnd {lines.Count - shownAtMost} more." : "";
        return shown + more;
    }

    /// <summary>The file name the save dialog opens with, taken from the name the user gave.</summary>
    /// <remarks>
    /// Characters a path cannot hold are dropped rather than substituted. A FOM called "Harbour 2.0 /
    /// Cranes" is not improved by becoming "Harbour 2.0 _ Cranes"; the user is standing in front of the save
    /// dialog and can type whatever they want.
    /// </remarks>
    private static string SuggestedFileName(FomRegistrationRequest request) {
        var name = new string((request.DisplayName ?? "")
            .Where(c => !Path.GetInvalidFileNameChars().Contains(c))
            .ToArray())
            .Trim();

        if (name.Length == 0)
            name = Path.GetFileNameWithoutExtension(request.PrimaryPath) + "-compiled";

        return name + ".xml";
    }

    /// <summary>
    /// Parses and stores each requested registration. An HLA 1.3 request may name two files, in
    /// which case the FED supplies the structure and the OMT supplies the datatypes and they are
    /// merged into a single entry — neither 1.3 file is complete on its own.
    /// </summary>
    private List<RegistrationOutcome> RegisterRequests(IReadOnlyList<FomRegistrationRequest> requests) {
        var outcomes = new List<RegistrationOutcome>();

        foreach (var request in requests) {
            try {
                // A compiled request never reaches here: CompileAndSaveAsync has already built the
                // model, written it out and handed back a request naming that file. What arrives is
                // always a file on disk holding the whole model.
                var companionPath = string.IsNullOrWhiteSpace(request.CompanionPath) ? null : request.CompanionPath;
                var loaded = LoadEntry(request.PrimaryPath, companionPath);
                var document = loaded.Document;

                // A file another program holds open was not read, or only partly read with the
                // rest of its set. Closing it there is usually all it takes, so this is offered as
                // a retry rather than stored as whatever could be read.
                if (WhyInUse(document) is { } inUse) {
                    outcomes.Add(new RegistrationOutcome(request.PrimaryPath, null, inUse, FileInUse: true));
                    continue;
                }

                // The readers are deliberately forgiving, which is right for a damaged vendor file
                // that can still be mostly recovered — but a parse that recovered *nothing* is a
                // file that could not be read, and storing it produces an entry with no model in it
                // that nevertheless looks registered.
                if (WhyUnusable(document, request.PrimaryPath) is { } reason) {
                    outcomes.Add(new RegistrationOutcome(request.PrimaryPath, null, reason));
                    continue;
                }

                // A FOM that reaches for datatypes nothing defines is a module missing the modules
                // it was written against. Registering it anyway is what produced a screen reporting
                // an absent module's attributes as deletions somebody had authored, so it is refused
                // here with the names that say which module to go and add.
                if (WhyIncomplete(loaded) is { } missing) {
                    outcomes.Add(new RegistrationOutcome(request.PrimaryPath, null, missing));
                    continue;
                }

                var displayName = !string.IsNullOrWhiteSpace(request.DisplayName)
                    ? request.DisplayName!
                    : !string.IsNullOrWhiteSpace(document.Identification.Name)
                        ? document.Identification.Name!
                        : Path.GetFileNameWithoutExtension(request.PrimaryPath);

                var entry = _repository.Register(
                    document, displayName, request.PrimaryPath, companionPath, request.ComposedFrom, request.ShortName);
                outcomes.Add(new RegistrationOutcome(request.PrimaryPath, entry, null));
            } catch (Exception ex) {
                outcomes.Add(new RegistrationOutcome(request.PrimaryPath, null, new Refusal(NotRegisteredTitle,
                    $"{Path.GetFileName(request.PrimaryPath)} could not be read or added to the registry.", "Choose Another File", ErrorDetails.Of(ex))));
            }
        }

        return outcomes;
    }

    /// <summary>
    /// Asks to try the files another program held open again, for as long as some still are and the
    /// user says yes, and returns the outcomes with each retried request's latest result.
    /// </summary>
    private async Task<List<RegistrationOutcome>> RetryFilesInUseAsync(
        IReadOnlyList<FomRegistrationRequest> requests, List<RegistrationOutcome> outcomes) {
        while (outcomes.Where(o => o.FileInUse).ToList() is { Count: > 0 } inUse) {
            // Declining is an answer. Reporting the same file again after it would only ask twice.
            if (!Offer(inUse[0].Refusal!)) return outcomes.Where(o => !o.FileInUse).ToList();

            var again = requests
                .Where(r => inUse.Any(o => string.Equals(o.Path, r.PrimaryPath, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            var retried = await Task.Run(() => RegisterRequests(again)).ConfigureAwait(true);
            outcomes = outcomes.Where(o => !o.FileInUse).Concat(retried).ToList();
        }

        return outcomes;
    }

    private const string NotRegisteredTitle = "This File Could Not Be Registered";
    private const string JoinFailedTitle = "The Modules Could Not Be Joined";
    private const string ReadAgainFailedTitle = "The File Could Not Be Read Again";

    /// <summary>Why something was not done, and what may put it right.</summary>
    /// <param name="Action">The button that does what may put it right.</param>
    /// <param name="Details">What the reader reported, for somebody asked to help.</param>
    private sealed record Refusal(string Title, string Message, string Action, string? Details);

    /// <returns>True when the user chose the way on.</returns>
    private bool Offer(Refusal refusal) =>
        _dialogs.AskAfterError(refusal.Title, refusal.Message, refusal.Action, refusal.Details);

    /// <summary>
    /// What to say about the files another program held open while loading <paramref name="document"/>,
    /// or null when none was.
    /// </summary>
    private static Refusal? WhyInUse(FomDocument document) {
        var held = document.Diagnostics.Where(d => d.Code == FomDiagnosticCodes.FileInUse).ToList();
        if (held.Count == 0) return null;

        var files = held.Select(d => Path.GetFileName(d.SourceFile)).Distinct().ToList();

        return new Refusal(
            files.Count == 1 ? "The File Is in Use" : "The Files Are in Use",
            $"{string.Join(" and ", files)} {CountText.Noun(files.Count, "is", "are")} open in another program. "
            + $"Close {CountText.Noun(files.Count, "it", "them")} there, then try again.",
            "Try Again",
            string.Join("\n", held.Select(d => d.Message)));
    }

    /// <summary>
    /// Why <paramref name="document"/> cannot stand as a registration, or null when it can.
    /// </summary>
    /// <remarks>
    /// The distinction is between a file that was read and found wanting, and a file that was not
    /// read at all. The readers recover what they can and report the rest as diagnostics — a FOM
    /// with a broken block still yields every class outside it, and that entry is worth keeping.
    /// A parse that produced errors and <em>no model whatsoever</em> is the other thing: a file that is
    /// not a FOM, or one replaced by something else. Storing that gives an entry that lists as
    /// registered and holds nothing, which is worse than refusing it.
    /// </remarks>
    private static Refusal? WhyUnusable(FomDocument document, string path) {
        if (!document.IsEmpty || !document.HasErrors) return null;

        return new Refusal(NotRegisteredTitle,
            $"Nothing could be read from {Path.GetFileName(path)}. It may not be a FOM.", "Choose Another File",
            document.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.Message);
    }

    /// <summary>
    /// Why a load that uses datatypes it never defines cannot be registered, or null when it can.
    /// </summary>
    /// <remarks>
    /// The loader reports each undefined datatype once, with every element that uses it, so the
    /// counts and names here are read off those reports. HLA 1.3 is never refused: the loader does
    /// not judge it on datatypes, because a 1.3 FED has none to define.
    /// </remarks>
    private static Refusal? WhyIncomplete(FomLoadResult result) {
        var missing = result.Diagnostics.Where(d => d.Category == FomDiagnosticCategory.Completeness).ToList();
        if (missing.Count == 0) return null;

        var names = missing.Take(UndefinedNamesShown).Select(d => d.Subject);

        return new Refusal("This FOM Is Not Complete",
            $"{CountText.Of(missing.Count, "data type is", "data types are")} used but never defined, so a module is probably missing.\n\n"
            + $"{string.Join(", ", names)}{(missing.Count > UndefinedNamesShown ? " and more" : "")}\n\n"
            + "Add the missing module, then register again.",
            "Add Files", Details: null);
    }

    /// <summary>Loads the file an entry is built from, together with its companion when it has one.</summary>
    /// <remarks>
    /// A companion is the OMT of an HLA 1.3 FED. The two are two views of one model — structure and
    /// meaning — reconciled into a whole, which is not the same operation as a module merge despite
    /// also being a merge: HLA 1.3 has no module concept at all, so a 1.3 entry never carries a
    /// module list.
    /// </remarks>
    private static FomLoadResult LoadEntry(string primaryPath, string? companionPath) =>
        companionPath is null
            ? FomLoader.Load(primaryPath)
            : FomLoader.Load(primaryPath, companionPath);

    /// <summary>Says why a registration failed, and offers to change which files were chosen.</summary>
    /// <returns>False when the user wants to change them.</returns>
    private bool ReportFailures(IReadOnlyList<RegistrationOutcome> outcomes) {
        foreach (var refusal in outcomes.Select(o => o.Refusal).OfType<Refusal>())
            if (Offer(refusal)) return false;

        return true;
    }

    private async Task ReparseSelectedAsync() {
        if (SelectedEntry is not { } entry) return;

        // An HLA 1.3 entry is only whole as a pair. Reading the FED alone would strip the datatypes the
        // OMT contributed, so either file being gone has to be put right first.
        if (MissingPath(entry) is { } missing) {
            if (_dialogs.AskAfterError($"{Path.GetFileName(missing)} Was Not Found", $"It was last here: {missing}", "Find the File")
                && FindMissingFile())
                await ReparseSelectedAsync().ConfigureAwait(true);
            return;
        }

        using (BeginBusy($"Reading {entry.FileName} again")) {
            var path = entry.FilePath;
            var name = entry.DisplayName;
            var companionPath = string.IsNullOrWhiteSpace(entry.CompanionPath) ? null : entry.CompanionPath;

            Refusal? refusal;
            bool inUse;

            do {
                try {
                    (refusal, inUse) = await Task.Run(() => {
                        // An entry built from a FED and its OMT has to be rebuilt from both, otherwise
                        // re-parsing quietly strips the datatypes the OMT contributed. Undefined
                        // datatypes are not a refusal here: the entry is already registered, and the
                        // load's warnings naming them are stored with it.
                        var document = LoadEntry(path, companionPath).Document;

                        // Checked *before* storing. Register replaces the row, so a parse that read
                        // nothing, or missed a file another program held open, would otherwise
                        // replace the good copy already in the registry — while reporting success.
                        if (WhyInUse(document) is { } busy) return (busy, true);
                        if (WhyUnusable(document, path) is { } reason) return (reason, false);

                        _repository.Register(document, name, path, companionPath, entry.ComposedModules, entry.ShortName);
                        return ((Refusal?)null, false);
                    }).ConfigureAwait(true);
                } catch (Exception ex) {
                    // Same reasoning as ReportFailures: a re-parse that fails silently is
                    // indistinguishable from a button that does nothing.
                    _dialogs.ShowError(ReadAgainFailedTitle, KeptPreviousCopy(entry), ErrorDetails.Of(ex));
                    return;
                }
            }
            while (inUse && Offer(refusal!));

            if (inUse) return;

            if (refusal is not null) {
                _dialogs.ShowError(ReadAgainFailedTitle, KeptPreviousCopy(entry), refusal.Details);
                return;
            }
        }

        Load();
        Announce($"{entry.DisplayName} was read again");
    }

    private static string KeptPreviousCopy(FomRegistryEntry entry) =>
        $"{entry.FileName} could not be read. The registry still has the previous copy. Check the file, then choose Read Again.";

    /// <summary>Asks where a file that is gone is now, and records it.</summary>
    /// <returns>True when every file of the entry is in place.</returns>
    private bool FindMissingFile() {
        if (SelectedEntry is not { } entry) return false;

        // It can be back by now, on a drive that has since been connected.
        if (MissingPath(entry) is not { } missing) {
            Load();
            return true;
        }

        var name = Path.GetFileName(missing);
        var extension = Path.GetExtension(missing);
        if (_dialogs.OpenFiles($"Find {name}", $"{extension} Files (*{extension})|*{extension}|All Files (*.*)|*.*", multiSelect: false)
            is not [var found, ..]) return false;

        var isFirstFile = string.Equals(missing, entry.FilePath, StringComparison.OrdinalIgnoreCase);
        var (path, companion) = isFirstFile ? (found, entry.CompanionPath) : (entry.FilePath, found);

        // The two files of a pair are usually moved together.
        if (isFirstFile && companion is not null && !File.Exists(companion)) {
            var beside = Path.Combine(Path.GetDirectoryName(found) ?? "", Path.GetFileName(companion));
            if (File.Exists(beside)) companion = beside;
        }

        try {
            _repository.Relocate(entry.Id, path, companion);
        } catch (InvalidOperationException ex) {
            _dialogs.ShowError("That File Is Already Registered", ex.Message);
            return false;
        } catch (Exception ex) {
            _dialogs.ShowError("The Registry Could Not Be Updated", "Nothing has changed. Try again.", ErrorDetails.Of(ex));
            return false;
        }

        Load();
        if (SelectedEntry is not { IsMissing: false }) return false;

        Announce($"{Path.GetFileName(found)} was found");
        return true;
    }

    private void RenameSelected() {
        if (SelectedEntry is not { } entry) return;
        if (_dialogs.RequestNames(new FomNames(entry.DisplayName, entry.ShortName)) is not { } names) return;

        try {
            _repository.Rename(entry.Id, names.Name, names.ShortName);
        } catch (Exception ex) {
            _dialogs.ShowError("The FOM Could Not Be Renamed", $"It is still called {entry.DisplayName}. Try again.", ErrorDetails.Of(ex));
            return;
        }

        Load();
    }

    private void UnregisterSelected() {
        if (SelectedEntry is not { } entry) return;

        if (!_dialogs.Confirm($"Unregister {entry.DisplayName}?",
                "It will be removed from the registry. The file on your computer is not deleted.",
                "Unregister", isDestructive: true))
            return;

        try {
            _repository.Delete(entry.Id);
        } catch (Exception ex) {
            _dialogs.ShowError("The FOM Could Not Be Unregistered", $"{entry.DisplayName} is still in the registry. Try again.", ErrorDetails.Of(ex));
            return;
        }

        Load();
        Announce($"{entry.DisplayName} was unregistered");
    }

    private void LoadSelectedDocument() {
        Facts.Clear();
        Problems.Clear();
        StoredReadError = null;

        if (SelectedEntry is not { } entry) {
            SelectedDocument = null;
            RaiseDetailsChanged();
            return;
        }

        foreach (var fact in DescribeEntry(entry))
            Facts.Add(fact);

        try {
            var document = _repository.LoadDocument(entry.Id);
            SelectedDocument = document;

            foreach (var group in ProblemGroup.Gather(document.Diagnostics))
                Problems.Add(group);
        } catch (Exception ex) {
            SelectedDocument = null;
            StoredReadError = $"This FOM could not be read from the registry. Choose Read Again. ({ErrorDetails.Of(ex)})";
        }

        RaiseDetailsChanged();
    }

    private void RaiseDetailsChanged() =>
        OnPropertyChanged(nameof(ProblemCount), nameof(HasProblems), nameof(HasErrorProblems),
            nameof(IsProblemsShown), nameof(IsAboutShown), nameof(About),
            nameof(FileNotice), nameof(FileNoticeDetail), nameof(CanUpdateFromFile),
            nameof(CanFindFile));

    /// <summary>The lines of the details panel. A value the FOM does not give is left out.</summary>
    private static IEnumerable<DetailFact> DescribeEntry(FomRegistryEntry entry) {
        var facts = new (string Label, string? Value)[] {
            ("Standard", entry.StandardBadge),
            ("OMT File", entry.CompanionPath),
            ("Short Name", entry.ShortName),
            ("Model Name", entry.IdentificationName == entry.DisplayName ? null : entry.IdentificationName),
            ("Version", entry.Version),
            ("Last Changed", entry.ModificationDate),
            ("Application", entry.ApplicationDomain),
            ("Security", entry.SecurityClassification),
            ("Object Classes", $"{entry.ObjectClassCount}, with {CountText.Of(entry.AttributeCount, "attribute", "attributes")}"),
            ("Interactions", $"{entry.InteractionClassCount}, with {CountText.Of(entry.ParameterCount, "parameter", "parameters")}"),
            ("Data Types", entry.DataTypeCount.ToString(CultureInfo.CurrentCulture)),
            ("Dimensions", entry.DimensionCount.ToString(CultureInfo.CurrentCulture)),
            ("Registered", LocalTimeConverter.Format(entry.RegisteredUtc)),
            ("File Size", ByteSizeConverter.Format(entry.FileSizeBytes)),
        };

        return facts
            .Where(fact => !string.IsNullOrWhiteSpace(fact.Value))
            .Select(fact => new DetailFact(fact.Label, fact.Value!));
    }

    /// <summary>
    /// Where the first of an entry's files that is gone used to be, or null when all are in place. An
    /// HLA 1.3 pair can lose either.
    /// </summary>
    private static string? MissingPath(FomRegistryEntry entry) =>
        !File.Exists(entry.FilePath) ? entry.FilePath
        : entry.IsPair && !File.Exists(entry.CompanionPath) ? entry.CompanionPath
        : null;

    /// <summary>Says what just happened, without stopping the user.</summary>
    private void Announce(string message, string? actionLabel = null, Action? action = null) {
        StatusMessage = message;
        NoticeRequested?.Invoke(this, new Notice(message, actionLabel, action));
    }

    private void OnFilterChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(StandardFilter.IsActive) && sender is StandardFilter { IsActive: true } filter)
            ApplyFilter(filter);
    }

    private void ApplyFilter(StandardFilter filter) {
        foreach (var candidate in Filters)
            candidate.IsActive = ReferenceEquals(candidate, filter);

        ActiveFilter = filter;
        RefreshList();
    }

    /// <summary>
    /// Applies the search and filter, moving on to the first FOM left when the chosen one is no longer
    /// among them, so the details never go blank beside a list that has something in it.
    /// </summary>
    private void RefreshList() {
        EntriesView.Refresh();

        if (SelectedEntry is null || !FilterEntry(SelectedEntry))
            SelectedEntry = EntriesView.Cast<FomRegistryEntry>().FirstOrDefault();

        OnPropertyChanged(nameof(HasNoMatches));
    }

    /// <summary>Selects a FOM, clearing a search or filter that would leave it off the list.</summary>
    private void Reveal(FomRegistryEntry entry) {
        if (!FilterEntry(entry)) {
            SearchText = "";
            ApplyFilter(Filters[0]);
        }

        SelectedEntry = entry;
    }

    private void UpdateFilterCounts() {
        foreach (var filter in Filters)
            filter.Count = Entries.Count(filter.Matches);
    }

    private bool FilterEntry(object item) {
        if (item is not FomRegistryEntry entry) return false;
        if (!ActiveFilter.Matches(entry)) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;

        var needle = SearchText.Trim();
        return Contains(entry.DisplayName, needle)
            || Contains(entry.FileName, needle)
            || Contains(entry.FilePath, needle)
            || Contains(entry.IdentificationName, needle)
            || Contains(entry.Version, needle)
            || Contains(entry.StandardDisplayName, needle)
            || Contains(entry.ApplicationDomain, needle);
    }

    private static bool Contains(string? haystack, string needle) =>
        haystack is not null && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private void OpenContainingFolder() {
        if (SelectedEntry is not { } entry) return;

        if (!FileLocation.Show(entry.FilePath))
            _dialogs.ShowError("The Folder Was Not Found", $"It was last here: {Path.GetDirectoryName(entry.FilePath)}\n\n"
                + "If it is on a drive that is not connected, connect the drive and try again. If it was moved, choose Find the File.");
    }

    private void OpenDetail() {
        if (SelectedEntry is { } entry)
            DetailRequested?.Invoke(this, entry);
    }

    private void CopyPath() {
        if (SelectedEntry is not { } entry) return;

        try {
            System.Windows.Clipboard.SetText(entry.FilePath);
            Announce("Path copied");
        } catch (Exception ex) {
            _dialogs.ShowError("The Path Could Not Be Copied", "Another program may be using the clipboard. Try again.", ErrorDetails.Of(ex));
        }
    }

    /// <param name="FileInUse">True when the error is a file another program held open, which a retry may clear.</param>
    private sealed record RegistrationOutcome(
        string Path,
        FomRegistryEntry? Entry,
        Refusal? Refusal,
        bool FileInUse = false);
}
