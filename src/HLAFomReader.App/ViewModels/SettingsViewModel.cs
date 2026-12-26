using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core.Registry;
using HLAFomReader.Core;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// The Settings screen: how the app looks, which registry database it is pointed at, and which
/// build it is.
/// </summary>
/// <remarks>
/// The database facts are pushed in by the shell rather than read here. Answering "is this file
/// encrypted?" means opening it, so it is worth doing once when it changes and handing the answer
/// to whoever needs it, not once per view that asks.
/// </remarks>
public sealed class SettingsViewModel : ViewModelBase, IDisposable {
    private const string CopyLink = "Copy Link";

    /// <summary>How long the copy button confirms for before going back to naming its action.</summary>
    private static readonly TimeSpan CopyConfirmation = TimeSpan.FromSeconds(2);

    private readonly DispatcherTimer _copyReset;

    private string _databasePath = "";
    private EncryptionScheme? _scheme;
    private int _fomCount;
    private string _copyLinkLabel = CopyLink;

    public SettingsViewModel() {
        OpenReleasesCommand = new RelayCommand(OpenReleases);
        CopyReleasesLinkCommand = new RelayCommand(CopyReleasesLink);

        _copyReset = new DispatcherTimer { Interval = CopyConfirmation };
        _copyReset.Tick += (_, _) => {
            _copyReset.Stop();
            CopyLinkLabel = CopyLink;
        };

        // The manager is the authority on which theme is merged, not this property. Following its
        // event rather than assuming keeps the two from drifting if anything else ever applies one.
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    // ---- appearance ---------------------------------------------------------------------------

    // Each choice is a radio button's IsChecked, so only true is an answer: false is the button that
    // was left. What is on screen is read back from ThemeManager, never assumed.

    public bool FollowsWindows {
        get => ThemeManager.FollowsSystem;
        set { if (value) ThemeManager.FollowSystem(); }
    }

    public bool IsLight {
        get => IsChosen(AppTheme.Light);
        set { if (value) ThemeManager.Apply(AppTheme.Light); }
    }

    public bool IsDark {
        get => IsChosen(AppTheme.Dark);
        set { if (value) ThemeManager.Apply(AppTheme.Dark); }
    }

    private static bool IsChosen(AppTheme theme) => !ThemeManager.FollowsSystem && ThemeManager.Current == theme;

    // ---- registry database --------------------------------------------------------------------

    /// <summary>Absolute path of the open registry database.</summary>
    public string DatabasePath {
        get => _databasePath;
        private set {
            if (SetProperty(ref _databasePath, value))
                OnPropertyChanged(nameof(DatabaseName), nameof(DatabaseFolder));
        }
    }

    public string DatabaseName => Path.GetFileName(DatabasePath);

    /// <summary>The folder the database sits in, shown under the file name rather than beside it.</summary>
    public string DatabaseFolder => Path.GetDirectoryName(DatabasePath) ?? "";

    /// <summary>How the open database is encrypted, or null when it is not.</summary>
    public EncryptionScheme? Scheme {
        get => _scheme;
        private set {
            if (SetProperty(ref _scheme, value))
                OnPropertyChanged(nameof(HasPassword), nameof(PasswordState), nameof(PasswordDetail));
        }
    }

    public bool HasPassword => Scheme is not null;

    public string PasswordState => HasPassword ? "Password set" : "No password";

    public string PasswordDetail => Scheme is { } scheme
        ? $"The registry file is encrypted with {scheme.DisplayName()}. You enter the password each time the app opens. "
          + "To change the encryption type, choose Change Password. You can keep the same password."
        : "Anyone who can open the registry file can read every FOM in it.";

    /// <summary>How many FOMs the file holds.</summary>
    public string FomCountLabel => CountText.Of(_fomCount, "FOM", "FOMs");

    /// <summary>Takes the registry's size from the shell, which counts it whenever the list reloads.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    public void UpdateFomCount(int count) {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (_fomCount == count) return;

        _fomCount = count;
        OnPropertyChanged(nameof(FomCountLabel));
    }

    /// <summary>Takes the database facts from the shell, which works them out once per change.</summary>
    /// <param name="path">The open database.</param>
    /// <param name="scheme">How it is encrypted, or null when it is not.</param>
    public void UpdateDatabase(string path, EncryptionScheme? scheme) {
        DatabasePath = path;
        Scheme = scheme;
    }

    // ---- about ---------------------------------------------------------------------------------

    /// <summary>The app and its version.</summary>
    public string ProductLine => $"{BuildInfo.ProductName} {BuildInfo.Version}";

    /// <summary>When this copy was built, or empty when it does not say.</summary>
    public string BuiltLine => DateTime.TryParse(BuildInfo.BuildDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var built)
        ? $"Built {built.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}"
        : "";

    public string ReleasesUrl => BuildInfo.ReleasesUrl;

    public RelayCommand OpenReleasesCommand { get; }
    public RelayCommand CopyReleasesLinkCommand { get; }

    /// <summary>The copy button's own label, which confirms briefly instead of raising a dialog.</summary>
    public string CopyLinkLabel {
        get => _copyLinkLabel;
        private set => SetProperty(ref _copyLinkLabel, value);
    }

    /// <summary>
    /// Hands the URL to the shell rather than fetching anything. This application makes no network
    /// call of its own and this is not the place to start.
    /// </summary>
    private void OpenReleases() {
        try {
            Process.Start(new ProcessStartInfo(ReleasesUrl) { UseShellExecute = true });
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) {
            // No browser registered, or the shell refused. The button beside this one copies the
            // address, so a link that would not open is not worth an error dialog.
        }
    }

    private void CopyReleasesLink() {
        try {
            Clipboard.SetText(ReleasesUrl);
            CopyLinkLabel = "Copied";
        } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) {
            // Another process is holding the clipboard open. Say so on the button rather than in a
            // dialog, since the URL is right there to select by hand.
            CopyLinkLabel = "Could Not Copy";
        }

        _copyReset.Stop();
        _copyReset.Start();
    }

    private void OnThemeChanged(object? sender, EventArgs e) {
        OnPropertyChanged(nameof(FollowsWindows), nameof(IsLight), nameof(IsDark));
    }

    /// <summary>
    /// Detaches from the theme manager.
    /// </summary>
    /// <remarks>
    /// The shell is rebuilt from scratch whenever the database changes, and <see cref="ThemeManager"/>
    /// is static — without this, every settings view model ever built would be kept alive by that
    /// event for the life of the process.
    /// </remarks>
    public void Dispose() {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        _copyReset.Stop();
    }
}
