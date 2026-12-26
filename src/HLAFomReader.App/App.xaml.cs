using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.ViewModels;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;

namespace HLAFomReader.App;

/// <summary>
/// Composition root. Decides which registry database to open, unlocks it if it is encrypted, and
/// owns that repository for the process lifetime.
/// </summary>
public partial class App : Application {
    private static SqliteFomRepository? _repository;

    /// <summary>Absolute path of the database currently open, or null before startup finishes.</summary>
    public static string? CurrentDatabasePath { get; private set; }

    protected override void OnStartup(StartupEventArgs e) {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        // Before anything reads a FOM. .NET knows only ASCII, Latin-1 and the Unicode encodings out of
        // the box, so an XML FOM declared as windows-1252 would not load without the code-page provider.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        // Before any window exists. The database picker and the unlock prompt can both be the first
        // thing a user sees, and a startup dialog painted in the wrong theme is the one flash of the
        // wrong colours that no later switch can undo.
        ThemeManager.Initialize();

        // Keep the process alive across the startup dialogs. Without this, closing the picker or the
        // password window — the only window open at that point — trips OnLastWindowClose and shuts
        // the app down before the shell is ever shown.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        SqliteFomRepository? repository = null;
        var choice = ResolveStartupDatabase(e.Args);
        while (repository is null && choice is not null) {
            repository = OpenRepository(owner: null, choice.Path, out var wasCancelled, choice.Password, choice.Scheme);

            // A file that will not open, or a folder that cannot be written to, must not be the end of it.
            if (repository is null)
                choice = wasCancelled ? null : DatabasePickerWindow.Prompt(FomDatabase.GetDefaultDatabasePath());
        }

        if (repository is null) {
            Shutdown();
            return;
        }

        // From the repository, not from what was asked for: the password window can switch files.
        _repository = repository;
        CurrentDatabasePath = repository.DatabasePath;
        AppConfig.SetLastDatabasePath(repository.DatabasePath);

        var shell = new MainViewModel(repository, new DialogService());
        var window = new MainWindow { DataContext = shell };

        MainWindow = window;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        window.Show();

        shell.Initialize();
    }

    /// <summary>
    /// Works out which database to open: an explicit <c>--db</c> argument, else the one remembered in
    /// <c>config.json</c>, else asks the user to open or create one.
    /// </summary>
    private static DatabaseChoice? ResolveStartupDatabase(string[] args) {
        if (ReadDatabaseArgument(args) is { } explicitPath)
            return new DatabaseChoice(explicitPath);

        var remembered = AppConfig.GetLastDatabasePath();

        if (remembered is not null && File.Exists(remembered)) return new DatabaseChoice(remembered);

        // Remembered but gone. Said rather than answered with a new empty registry somewhere else: a
        // missing file is usually a disconnected drive, not a request to start over.
        if (remembered is not null) {
            var wantsToChoose = MessageWindow.Show(owner: null, new Message("Your Registry File Was Not Found",
                $"It was last here: {remembered}\n\n"
                + "If it is on a drive that is not connected, connect the drive and open the app again. "
                + "If you moved the file, choose Find the File.",
                "Find the File", "Exit"));
            if (!wantsToChoose) return null;

            if (RegistryFileDialogs.ChooseExisting(owner: null, remembered) is { } moved) return new DatabaseChoice(moved);
        }

        // The first run, or a file that could not be found again: the window can also start a new one.
        return DatabasePickerWindow.Prompt(FomDatabase.GetDefaultDatabasePath());
    }

    /// <summary>Reads <c>--db &lt;path&gt;</c>, which bypasses the config file entirely.</summary>
    private static string? ReadDatabaseArgument(string[] args) {
        for (var i = 0; i < args.Length - 1; i++) {
            if (!string.Equals(args[i], "--db", StringComparison.OrdinalIgnoreCase)) continue;

            var candidate = args[i + 1];
            if (!string.IsNullOrWhiteSpace(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    /// <summary>
    /// Opens a repository, prompting for the password when the file turns out to be encrypted and
    /// one was not supplied. Returns null if the user cancelled or it could not be opened, having
    /// already reported why.
    /// </summary>
    /// <param name="wasCancelled">True when the user backed out of the password, rather than the file not opening.</param>
    /// <param name="newFileScheme">How a file created here with a password is encrypted.</param>
    /// <param name="offersAnotherFile">Whether the password window can lead to a different file.</param>
    private static SqliteFomRepository? OpenRepository(Window? owner, string path, out bool wasCancelled,
        string? password = null, EncryptionScheme newFileScheme = FomDatabase.DefaultScheme, bool offersAnotherFile = true) {
        wasCancelled = false;

        // Only a file that is encrypted needs to be asked about; one being created has its password in hand.
        while (password is null && FomDatabase.IsEncrypted(path)) {
            var file = path;
            var entry = PasswordWindow.Prompt(owner, new PasswordRequest("Enter the Password", "Open") {
                CurrentLabel = $"Password for {Path.GetFileName(path)}",
                Accepts = candidate => FomDatabase.CanOpen(file, candidate),
                Cancel = owner is null ? "Exit" : "Cancel",
                OffersAnotherFile = offersAnotherFile,
            });

            if (entry is null) {
                wasCancelled = true;
                return null;
            }

            if (entry.WantsAnotherFile) path = RegistryFileDialogs.ChooseExisting(owner, path) ?? path;
            else password = entry.Current;
        }

        var isNew = !File.Exists(path);
        try {
            return new SqliteFomRepository(path, password, newFileScheme);
        } catch (Exception ex) {
            MessageWindow.Show(owner, isNew
                ? new Message("The Registry File Could Not Be Created",
                    $"{path}\n\nYou may not be allowed to save files in this folder. Choose another folder.",
                    Details: ErrorDetails.Of(ex))
                : new Message("The Registry File Could Not Be Opened",
                    $"{path}\n\nIt may be open in another program, or made by a newer version of this app. "
                    + "Close the other program or update the app, then try again.",
                    Details: ErrorDetails.Of(ex)));
            return null;
        }
    }

    /// <summary>
    /// Opens another registry file, or creates one, and shows it in place of the current one.
    /// </summary>
    /// <param name="owner">The app's window.</param>
    /// <param name="path">The file. It is created when it does not exist.</param>
    /// <returns>False when nothing changed.</returns>
    public static bool SwitchDatabase(Window owner, string path) {
        if (IsCurrent(path)) return false;

        var replacement = OpenRepository(owner, path, out _);
        if (replacement is null) return false;

        // The password window can lead back to the file that is already open.
        if (IsCurrent(replacement.DatabasePath)) {
            replacement.Dispose();
            return false;
        }

        var previous = _repository;

        _repository = replacement;
        CurrentDatabasePath = replacement.DatabasePath;
        AppConfig.SetLastDatabasePath(replacement.DatabasePath);

        ReplaceShell(owner, replacement);

        previous?.Dispose();
        return true;
    }

    /// <summary>True when <paramref name="path"/> is the registry file that is open.</summary>
    public static bool IsCurrent(string path) =>
        CurrentDatabasePath is { } current
        && string.Equals(Path.GetFullPath(path), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Closes the connection so the file can be re-keyed, runs <paramref name="mutate"/>, then
    /// reopens with <paramref name="newPassword"/> and rebuilds the shell.
    /// </summary>
    /// <remarks>
    /// SQLCipher rekeys and exports need exclusive access to the file, so the live connection has to
    /// go first. If the mutation throws, the original database is reopened with its original password
    /// rather than leaving the app with no registry at all. Reopening never creates a file: if the
    /// database is gone, the app closes rather than start an empty registry in its place.
    /// </remarks>
    /// <param name="failureTitle">What to say when it did not work, such as "The Password Could Not Be Changed".</param>
    public static bool RekeyDatabase(Window owner, Action mutate, string? currentPassword, string? newPassword,
                                     string failureTitle) {
        if (CurrentDatabasePath is not { } path) return false;

        var previous = _repository;
        _repository = null;
        previous?.Dispose();

        try {
            mutate();
        } catch (Exception ex) {
            MessageWindow.Show(owner, new Message(failureTitle, "Nothing about the password has changed. Try again.", Details: ErrorDetails.Of(ex)));

            Reopen(currentPassword, "");
            return false;
        }

        Reopen(newPassword, newPassword is null ? "The password was removed. " : "Your new password is in force. ");
        return _repository is not null;

        // The same file or none: what the app remembers as open must stay true.
        void Reopen(string? password, string outcome) {
            _repository = File.Exists(path) ? OpenRepository(owner, path, out _, password, offersAnotherFile: false) : null;
            if (_repository is not null) {
                ReplaceShell(owner, _repository);
                return;
            }

            MessageWindow.Show(owner, new Message("The Registry File Could Not Be Opened Again",
                $"{outcome}HLA FOM Reader will close. Start it again to continue."));
            Current.Shutdown(1);
        }
    }

    /// <summary>
    /// Builds a shell around <paramref name="repository"/> and hands the window to it, leaving the
    /// reader on the screen they were already on.
    /// </summary>
    /// <remarks>
    /// Carrying the screen across matters most for the one that causes this: changing the database
    /// or its password is done from Settings, and being thrown back to the registry afterwards
    /// reads as the app having lost its place rather than as the change having worked.
    /// </remarks>
    private static void ReplaceShell(Window owner, SqliteFomRepository repository) {
        var previous = owner.DataContext as MainViewModel;
        var screen = previous?.SelectedNavigation.Screen;

        var shell = new MainViewModel(repository, new DialogService());
        owner.DataContext = shell;
        shell.Initialize();

        if (screen is { } destination) shell.Navigate(destination);

        previous?.Dispose();
    }

    protected override void OnExit(ExitEventArgs e) {
        (MainWindow?.DataContext as MainViewModel)?.Dispose();

        _repository?.Dispose();
        _repository = null;
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e) {
        // Keep the window alive for anything non-fatal — a malformed FOM should never close the app.
        ShowFault(new Message("Something Went Wrong",
            "The last thing you did may not have finished. You can carry on using the app.", Details: ErrorDetails.Of(e.Exception)));
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e) {
        if (e.ExceptionObject is Exception ex)
            ShowFault(new Message("HLA FOM Reader Has to Close",
                "It ran into an error it cannot recover from. Start it again to continue.", Details: ErrorDetails.Of(ex)));
    }

    /// <summary>Reports a fault on top of the shell window.</summary>
    /// <remarks>
    /// The owner matters more than it looks. An ownerless dialog is application-modal but is not
    /// guaranteed to sit above the main window, so it can end up behind it. The window then still
    /// repaints and reports itself as responding while refusing every click — indistinguishable from
    /// a hang. Owning the dialog, and activating the window first, keeps the error visible.
    /// </remarks>
    private static void ShowFault(Message message) {
        try {
            var owner = Current?.MainWindow;
            if (owner is not null && owner.IsLoaded) {
                if (owner.WindowState == WindowState.Minimized) owner.WindowState = WindowState.Normal;
                owner.Activate();

                MessageWindow.Show(owner, message);
                return;
            }
        } catch (InvalidOperationException) {
            // The shell is gone or lives on another thread; fall through to the ownerless dialog.
        }

        MessageWindow.Show(owner: null, message);
    }
}
