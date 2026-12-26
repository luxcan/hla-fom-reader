using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core.Registry;

namespace HLAFomReader.App.ViewModels;

/// <summary>Shell view model: owns navigation, the window chrome commands, the status bar and notices.</summary>
public sealed class MainViewModel : ViewModelBase, IDisposable {
    private readonly IFomRepository _repository;
    private readonly IDialogService _dialogs;

    private NavigationItem _selectedNavigation = null!;
    private object _currentView = null!;
    private Notice? _notice;
    private DispatcherTimer? _noticeTimer;
    private bool _isSidebarCollapsed;

    /// <summary>How long a notice stays up before it goes by itself.</summary>
    private static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(6);

    /// <summary>Sidebar width with the labels showing.</summary>
    private const double SidebarExpandedWidth = 196;

    /// <summary>Sidebar width collapsed to its icon rail, per the design reference.</summary>
    private const double SidebarCollapsedWidth = 52;

    public MainViewModel(IFomRepository repository, IDialogService dialogs) {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        Registry = new RegistryViewModel(repository, dialogs);
        Compare = new CompareViewModel(repository, dialogs);
        Settings = new SettingsViewModel();

        NavigationItems = new ObservableCollection<NavigationItem> {
            new(AppScreen.Registry, "Registry", "Register FOMs and look inside them"),
            new(AppScreen.Compare, "Compare", "See what differs between two FOMs"),
            new(AppScreen.Settings, "Settings", "Registry file, password, appearance and version"),
        };

        NavigateCommand = new RelayCommand<NavigationItem>(item => { if (item is not null) Navigate(item.Screen); });
        ShowSettingsCommand = new RelayCommand(() => Navigate(AppScreen.Settings));

        // Read rather than defaulted: on a laptop the sidebar is usually collapsed for good, and
        // re-collapsing it every launch is the kind of small tax that makes a tool tiring.
        _isSidebarCollapsed = AppConfig.GetSidebarCollapsed();
        ToggleSidebarCommand = new RelayCommand(() => IsSidebarCollapsed = !IsSidebarCollapsed);

        DismissNoticeCommand = new RelayCommand(DismissNotice);
        NoticeActionCommand = new RelayCommand(FollowNotice);

        MinimizeCommand = new RelayCommand(() => SetWindowState(WindowState.Minimized));
        MaximizeCommand = new RelayCommand(ToggleMaximize);
        CloseCommand = new RelayCommand(() => Application.Current.MainWindow?.Close());

        // The registry is the source of truth for the compare screen's two pickers.
        Registry.RegistryChanged += OnRegistryChanged;
        Registry.DetailRequested += OnDetailRequested;
        Registry.NoticeRequested += OnNoticeRequested;
        Compare.NoticeRequested += OnNoticeRequested;
        Compare.RegisterRequested += (_, _) => Registry.RegisterCommand.Execute(null);

        _selectedNavigation = NavigationItems[0];
        _selectedNavigation.IsSelected = true;
        _currentView = Registry;
    }

    public RegistryViewModel Registry { get; }
    public CompareViewModel Compare { get; }
    public SettingsViewModel Settings { get; }

    public ObservableCollection<NavigationItem> NavigationItems { get; }

    public RelayCommand<NavigationItem> NavigateCommand { get; }
    public RelayCommand ShowSettingsCommand { get; }
    public RelayCommand ToggleSidebarCommand { get; }
    public RelayCommand DismissNoticeCommand { get; }
    public RelayCommand NoticeActionCommand { get; }
    public RelayCommand MinimizeCommand { get; }
    public RelayCommand MaximizeCommand { get; }
    public RelayCommand CloseCommand { get; }

    public string Title => "HLA FOM Reader";

    public string DatabasePath => _repository.DatabasePath;

    public string DatabaseName => Path.GetFileName(_repository.DatabasePath);

    /// <summary>Re-reads the database's encryption state, e.g. after a password was set or removed.</summary>
    public void RefreshDatabaseState() {
        OnPropertyChanged(nameof(DatabasePath), nameof(DatabaseName));

        Settings.UpdateDatabase(_repository.DatabasePath, _repository.Encryption);
    }

    /// <summary>
    /// Whether the sidebar is reduced to its icon rail. On a laptop screen the labels cost 148 DIP
    /// that the record grids need more than the two destinations do.
    /// </summary>
    public bool IsSidebarCollapsed {
        get => _isSidebarCollapsed;
        set {
            if (!SetProperty(ref _isSidebarCollapsed, value)) return;

            OnPropertyChanged(nameof(SidebarWidth), nameof(SidebarToggleTooltip));
            AppConfig.SetSidebarCollapsed(value);
        }
    }

    /// <summary>
    /// The width the sidebar should be. A plain double rather than a <see cref="GridLength"/>
    /// because the panel animates between the two, and WPF ships no GridLength animation — the
    /// column is sized to its content and the panel itself carries the width.
    /// </summary>
    public double SidebarWidth => IsSidebarCollapsed ? SidebarCollapsedWidth : SidebarExpandedWidth;

    /// <summary>Names the action the toggle performs, not the state it is in.</summary>
    public string SidebarToggleTooltip =>
        IsSidebarCollapsed ? "Expand menu (Ctrl+B)" : "Collapse menu (Ctrl+B)";

    /// <summary>The build, short enough for the status bar corner to carry it permanently.</summary>
    public string VersionLabel => $"Version {BuildInfo.VersionSummary}";

    /// <summary>
    /// What the status bar's version control says on hover. The question behind it is usually just
    /// "which build is this?", which the label already answers without a click.
    /// </summary>
    public string VersionTooltip =>
        $"{BuildInfo.ProductName} {BuildInfo.VersionSummary}. Click to open Settings.";

    public NavigationItem SelectedNavigation {
        get => _selectedNavigation;
        private set => SetProperty(ref _selectedNavigation, value);
    }

    public object CurrentView {
        get => _currentView;
        private set => SetProperty(ref _currentView, value);
    }

    /// <summary>What just happened, or null when there is nothing to say.</summary>
    public Notice? Notice {
        get => _notice;
        private set => SetProperty(ref _notice, value);
    }

    public void Initialize() {
        RefreshDatabaseState();
        Registry.Load();
        OnRegistryChanged(this, EventArgs.Empty);
    }

    public void Navigate(AppScreen screen) {
        var target = NavigationItems.FirstOrDefault(n => n.Screen == screen);
        if (target is null) return;

        // Already on this screen — unless a drill-down is covering it, in which case clicking the
        // nav item is the natural way back out.
        if (ReferenceEquals(target, SelectedNavigation) && !IsShowingDetail) return;

        foreach (var item in NavigationItems)
            item.IsSelected = ReferenceEquals(item, target);

        SelectedNavigation = target;
        Compare.IsActive = screen == AppScreen.Compare;
        CurrentView = screen switch {
            AppScreen.Registry => Registry,
            AppScreen.Compare => Compare,
            _ => Settings,
        };
    }

    /// <summary>True while a drill-down screen is covering the selected section.</summary>
    private bool IsShowingDetail => CurrentView is FomDetailViewModel;

    /// <summary>
    /// Swaps in the full-width explorer for one FOM. The sidebar keeps Registry highlighted, because
    /// this is a drill-down within that section rather than a fourth destination.
    /// </summary>
    private void OnDetailRequested(object? sender, FomRegistryEntry entry) {
        var detail = new FomDetailViewModel(_repository, _dialogs, entry);
        detail.CloseRequested += OnDetailClosed;
        detail.NoticeRequested += OnNoticeRequested;

        // It can be asked for from another screen, through a notice, and closing it returns to Registry.
        Navigate(AppScreen.Registry);
        CurrentView = detail;
    }

    private void OnDetailClosed(object? sender, EventArgs e) {
        if (sender is FomDetailViewModel detail) {
            detail.CloseRequested -= OnDetailClosed;
            detail.NoticeRequested -= OnNoticeRequested;
        }

        CurrentView = Registry;
    }

    private void OnRegistryChanged(object? sender, EventArgs e) {
        var entries = Registry.Entries.ToList();

        NavigationItems[0].Count = entries.Count.ToString(CultureInfo.InvariantCulture);

        // Compare and Settings deliberately carry no badge. Registry's is a count — a number that
        // says how much is in there and changes as you work. "ready" was neither: it restated the
        // enabled state of a row you can already see is enabled, in a slot the eye reads as a count.
        // A badge that never counts anything is chrome pretending to be information.

        Compare.RefreshSources(entries);

        Settings.UpdateFomCount(entries.Count);
    }

    private void OnNoticeRequested(object? sender, Notice notice) => ShowNotice(notice);

    /// <summary>Shows a notice, replacing any already up, and starts its time over.</summary>
    public void ShowNotice(Notice notice) {
        Notice = notice;

        if (_noticeTimer is null) {
            _noticeTimer = new DispatcherTimer { Interval = NoticeDuration };
            _noticeTimer.Tick += (_, _) => DismissNotice();
        }

        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    private void DismissNotice() {
        _noticeTimer?.Stop();
        Notice = null;
    }

    private void FollowNotice() {
        var action = Notice?.Action;
        DismissNotice();
        action?.Invoke();
    }

    private static void SetWindowState(WindowState state) {
        if (Application.Current.MainWindow is { } window)
            window.WindowState = state;
    }

    /// <summary>
    /// Releases the screens that hold onto anything outliving the shell. The shell is rebuilt from
    /// scratch every time the registry database changes, so "outliving the shell" is a real
    /// lifetime and not a theoretical one.
    /// </summary>
    public void Dispose() {
        _noticeTimer?.Stop();
        Settings.Dispose();
    }

    private static void ToggleMaximize() {
        if (Application.Current.MainWindow is not { } window) return;

        window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }
}
