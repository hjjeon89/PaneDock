using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App;

public partial class MainWindow : Window
{
    private readonly ExplorerPane[] _panes;
    private readonly WorkspaceSessionStore _sessionStore = new();
    private readonly DispatcherTimer _sessionSaveTimer;
    private readonly DispatcherTimer _folderAnalysisTimer;
    private readonly DispatcherTimer _driveCheckTimer;
    private readonly DriveChangeDetector _driveChangeDetector = new();
    private bool _driveCheckRunning;
    private readonly FolderAnalysisService _folderAnalysis = new();
    private readonly DuplicateFileService _duplicateService = new();
    private readonly UpdateCheckService _updateCheckService = new();
    private readonly CancellationTokenSource _updateCheckCancellation = new();
    private readonly Dictionary<PaneLayout, PaneSplitRatios> _layoutRatios = [];
    private Grid? _columnSplitGrid;
    private Grid? _rowSplitGrid;
    private PaneLayout _layout = PaneLayout.TwoColumns;
    private bool _lightTheme = true;
    private bool _initializing = true;
    private bool _closing;
    private ExplorerPane? _activePane;
    private IReadOnlyList<string> _folderAnalysisTargets = [];
    private string _folderSelectionKey = "";
    private CancellationTokenSource? _folderAnalysisCancellation;
    private int _folderAnalysisGeneration;
    private FeatureGuideWindow? _featureGuideWindow;
    private UpdateNotesWindow? _updateNotesWindow;
    private UpdatePromptWindow? _updatePromptWindow;
    private UpdateCheckResult? _lastUpdateCheckResult;
    private DateTime? _lastUpdateCheckUtc;
    private string? _latestKnownVersion;
    private string? _skippedUpdateVersion;
    private bool _startupUpdatePromptShown;
    private IReadOnlyList<string> _pinnedFolders = [];
    private IReadOnlyList<WorkspaceProfile> _profiles = [];
    private CancellationTokenSource? _previewCancellation;
    private int _previewGeneration;
    private string? _lastPreviewPath;
    private ExplorerPane? _compareFirstPane;
    private ExplorerPane? _compareSecondPane;
    private bool _compareDifferencesOnly;
    private bool _updatingCompareControls;
    private bool _updatingLayoutControls;
    private MainToolbarLayoutState? _lastToolbarState;
    private bool _zipOperationRunning;
    private string? _previewArchivePath;
    private bool _analyzingCurrentFolder;
    private string? _currentFolderAnalysisTarget;
    private CancellationTokenSource? _duplicateCancellation;
    private int _duplicateScanGeneration;
    private System.Collections.ObjectModel.ObservableCollection<DuplicateFileItem> _duplicateItems = [];
    private string? _previewHashTargetPath;
    private bool _updatingPreviewOptionToggles;
    private bool _previewOperationRunning;
    private double _previewWidth = 360;
    private bool _updatingSettingsControls;
    private readonly Version _appVersion;
    private readonly GitEnvironmentInfo _gitEnvironment =
        GitCommandService.DetectEnvironment(ReadTortoiseGitProcPathFromRegistry);
    private ExplorerPane? _gitMenuTargetPane;

    // Dispatch explorer shortcuts at the window level, before focusable
    // controls (DataGrid, TabControl, breadcrumb buttons) can consume them.
    // The actual command still belongs to the focused/active explorer pane.
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            ToggleShortcutHelp();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && ShortcutHelpPopup.IsOpen)
        {
            ShortcutHelpPopup.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && BookmarksPopup.IsOpen)
        {
            BookmarksPopup.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && GitMenuPopup.IsOpen)
        {
            GitMenuPopup.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && ProfilesPopup.IsOpen)
        {
            ProfilesPopup.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && FolderBreakdownPopup.IsOpen)
        {
            FolderBreakdownPopup.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && SettingsPopup.IsOpen)
        {
            SettingsPopup.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (SharedFolderTree.IsKeyboardFocusWithin)
        {
            if (e.Key == Key.F6 && Keyboard.Modifiers == ModifierKeys.None)
            {
                (_activePane ?? _panes[0]).FocusFileList();
                e.Handled = true;
            }
            return;
        }
        if (e.Handled || _panes is not { } panes
            || GlobalSearchBox.IsKeyboardFocusWithin
            || SearchPanel.IsKeyboardFocusWithin)
            return;

        var target = ExplorerKeyboardShortcuts.ResolveTargetPane(
            panes,
            _activePane,
            pane => pane.IsVisible,
            pane => pane.IsKeyboardFocusWithin);
        if (target is null)
            return;
        if (target.TryHandleShortcut(e))
        {
            if (!ReferenceEquals(_activePane, target))
                SetActivePane(target);
            e.Handled = true;
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        _appVersion = UpdateCheckService.TryParseVersion(version, out var parsedVersion)
            ? parsedVersion!
            : new Version(1, 0, 0);
        Title = $"PaneDock V{version}";
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(WindowWorkArea.ConstrainMaximize);
        };
        ShortcutHelpGroupsList.ItemsSource = ShortcutHelpCatalog.Groups;
        SearchPanel.OwnerWindow = this;
        var session = _sessionStore.Load();
        RestoreWindowPlacement(session?.WindowPlacement);
        _lastUpdateCheckUtc = session?.LastUpdateCheckUtc;
        _latestKnownVersion = session?.LatestKnownVersion;
        _skippedUpdateVersion = session?.SkippedUpdateVersion;
        _pinnedFolders = session?.PinnedFolders ?? [];
        _profiles = session?.Profiles ?? [];
        if (UpdateCheckService.TryParseVersion(_latestKnownVersion, out var knownVersion))
            ApplyUpdateIndicator(knownVersion);
        if (session is not null)
        {
            foreach (var (layout, ratio) in session.LayoutRatios)
                _layoutRatios[layout] = ratio.Clone();
        }
        _sessionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _sessionSaveTimer.Tick += (_, _) =>
        {
            _sessionSaveTimer.Stop();
            SaveSession();
        };
        _folderAnalysisTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _folderAnalysisTimer.Tick += async (_, _) =>
        {
            _folderAnalysisTimer.Stop();
            await AnalyzeSelectedFoldersAsync();
        };
        _driveCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _driveCheckTimer.Tick += async (_, _) =>
        {
            if (_closing || _driveCheckRunning) return;
            _driveCheckRunning = true;
            try
            {
                var drives = await Task.Run(() =>
                    DriveInfo.GetDrives().Select(drive => drive.Name).ToArray());
                if (!_closing && _driveChangeDetector.Update(drives))
                {
                    if (_panes is { } panes)
                    {
                        foreach (var pane in panes)
                            pane.RefreshDriveList();
                    }
                    RefreshSharedFolderTreeDrives();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.ComponentModel.Win32Exception)
            {
                Trace.WriteLine("드라이브 목록 갱신 대기: " + ex.Message);
            }
            finally { _driveCheckRunning = false; }
        };

        ApplyTheme(session?.IsDarkTheme == true);
        _panes = Enumerable.Range(1, 4)
            .Select(i => new ExplorerPane(i, session?.Panes.ElementAtOrDefault(i - 1))).ToArray();
        // Clear stale candidates before a new click and on mouse release,
        // including clicks outside the originating pane. Listen at the window
        // so movement that leaves the tab header can still start the drag.
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
                foreach (var pane in _panes) pane.ClearPendingTabDrag();
        };
        PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
                foreach (var pane in _panes) pane.ClearPendingTabDrag();
        };
        PreviewMouseMove += (_, e) =>
        {
            foreach (var pane in _panes)
            {
                pane.TryStartPendingTabDrag(e);
                if (e.Handled) break;
            }
        };
        SearchPanel.NavigateRequested += path =>
        {
            var pane = _activePane ?? _panes[0];
            pane.NavigateTo(path);
            SearchPopup.IsOpen = false;
        };
        SearchPanel.PreviewFileRequested += filePath =>
        {
            var pane = _activePane ?? _panes[0];
            var folder = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(folder))
                pane.NavigateTo(folder);
            SearchPopup.IsOpen = false;
            PreviewToggleButton.IsChecked = true;
            _ = PreviewSpecificFileAsync(filePath);
        };
        SearchPanel.FileLocationsChanged += folders =>
        {
            foreach (var explorerPane in _panes)
                explorerPane.RefreshLocations(folders);
            UpdateFolderSummarySelection(force: true);
        };
        SearchPanel.CloseRequested += () =>
        {
            if (!SearchPanel.IsDeletionRunning)
                SearchPopup.IsOpen = false;
        };
        SearchPanel.DeletionBusyChanged += busy =>
        {
            SearchPopup.StaysOpen = SearchPanel.IsDeletionRunning;
            GlobalSearchBox.IsEnabled = !busy;
            GlobalSearchButton.IsEnabled = !busy;
        };
        SearchPanel.PopupStayOpenChanged += stayOpen => SearchPopup.StaysOpen = stayOpen;
        foreach (var pane in _panes)
        {
            pane.Activated += (_, _) => SetActivePane(pane);
            pane.GlobalSearchRequested += (_, _) =>
            {
                if (GlobalSearchBox.IsEnabled)
                {
                    GlobalSearchBox.Focus();
                    GlobalSearchBox.SelectAll();
                }
            };
            pane.ContentSearchRequested += (_, _) => OpenContentSearch();
            pane.SessionChanged += (_, _) =>
            {
                if (ReferenceEquals(_activePane, pane))
                {
                    UpdatePinButtonState();
                    UpdateGitMenuButtonState();
                }
                ScheduleSessionSave();
            };
            pane.ActiveLocationChanged += (_, _) =>
            {
                if (ReferenceEquals(_activePane, pane))
                {
                    UpdateGitMenuButtonState();
                    UpdateSharedFolderTreeHeader();
                    _ = SyncSharedFolderTreeAsync();
                }
            };
            pane.TreeInvalidationRequested += paths => InvalidateSharedFolderTree(paths);
            pane.FocusNextAreaRequested += (_, _) => ToggleSharedFolderTreeFocus();
            pane.ToggleBookmarkRequested += (_, _) => ToggleCurrentBookmark(pane);
            pane.ToggleFolderBookmarkRequested += path => ToggleBookmarkPath(path);
            pane.OpenBookmarksRequested += (_, _) => ToggleBookmarksPopup(fromClick: false);
            pane.OpenBookmarkSlotRequested += slot => OpenBookmarkSlot(pane, slot);
            pane.MirrorPathRequested += (_, _) => MirrorActivePanePath(pane);
            pane.ToggleCompareRequested += (_, _) => ToggleFolderCompare(pane);
            pane.TogglePreviewRequested += (_, _) => TogglePreviewPane();
            pane.GitStatusChanged += (_, _) =>
            {
                if (ReferenceEquals(_activePane, pane))
                    UpdateGitMenuButtonState();
            };
            pane.GitMenuRequested += (sourcePane, anchor) =>
            {
                SetActivePane(sourcePane);
                OpenGitMenuPopup(sourcePane, anchor);
            };
            pane.EntriesChanged += (_, _) =>
            {
                if (ReferenceEquals(pane, _compareFirstPane) || ReferenceEquals(pane, _compareSecondPane))
                    UpdateFolderComparison();
            };
            pane.FolderSelectionChanged += (_, _) =>
            {
                if (ReferenceEquals(_activePane, pane))
                    UpdateFolderSummarySelection();
            };
            pane.MoveTabRequested += (source, target) =>
            {
                if (target is < 1 or > 4 || source.Number == target)
                    return;
                var transfer = source.GetActiveTabTransfer();
                if (transfer is null) return;
                EnsurePaneVisible(target);
                _panes[target - 1].ReceiveTab(transfer.Value.Path, transfer.Value.State);
                source.FinishTabMove();
                SetActivePane(_panes[target - 1]);
                ScheduleSessionSave();
            };
            pane.FileLocationsChanged += folders =>
            {
                foreach (var other in _panes)
                    other.RefreshLocations(folders);
                UpdateFolderSummarySelection(force: true);
            };
        }

        _sharedFolderTreeWidth = session?.FolderTreeWidth ?? 230;
        _previewWidth = session?.PreviewWidth ?? 360;

        ApplyLayout(session?.Layout ?? _layout);
        var activePaneNumber = session?.ActivePaneNumber ?? 1;
        SetActivePane(_panes[Math.Clamp(activePaneNumber - 1, 0, _panes.Length - 1)]);
        if (session?.IsFolderTreeVisible == true)
            FolderTreeToggleButton.IsChecked = true;
        if (session?.IsPreviewVisible == true)
            PreviewToggleButton.IsChecked = true;
        RefreshBookmarksUi();
        RefreshProfilesUi();
        _initializing = false;
        Application.Current.SessionEnding += Application_SessionEnding;
        LocationChanged += (_, _) => ScheduleSessionSave();
        SizeChanged += (_, _) =>
        {
            ScheduleSessionSave();
            ResizeSearchPopup();
        };
        Loaded += async (_, _) =>
        {
            ResizeSearchPopup();
            UpdateResponsiveToolbar(resetHysteresis: true);
            _driveCheckTimer.Start();
            await CheckAndPromptForUpdateOnStartupAsync();
        };
        StateChanged += (_, _) => ScheduleSessionSave();
        Closing += (_, args) =>
        {
            if (SearchPanel.IsDeletionRunning)
            {
                args.Cancel = true;
                return;
            }
            _closing = true;
            _updateCheckCancellation.Cancel();
            SearchPanel.Shutdown();
            _folderAnalysisTimer.Stop();
            _driveCheckTimer.Stop();
            _folderAnalysisGeneration++;
            _folderAnalysisCancellation?.Cancel();
            _duplicateScanGeneration++;
            _duplicateCancellation?.Cancel();
            _previewGeneration++;
            _previewCancellation?.Cancel();
            _sessionSaveTimer.Stop();
            SaveSession();
        };
        Closed += (_, _) =>
        {
            Application.Current.SessionEnding -= Application_SessionEnding;
            _updateCheckCancellation.Dispose();
            foreach (var pane in _panes)
                pane.Dispose();
        };
    }

    private void Application_SessionEnding(object sender, SessionEndingCancelEventArgs e) =>
        SaveSession();

    private void FeatureGuide_Click(object sender, RoutedEventArgs e)
    {
        FolderBreakdownPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        SettingsPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;

        if (_featureGuideWindow is not null)
        {
            if (_featureGuideWindow.WindowState == WindowState.Minimized)
                _featureGuideWindow.WindowState = WindowState.Normal;
            _featureGuideWindow.Activate();
            return;
        }

        var window = new FeatureGuideWindow
        {
            Owner = this
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_featureGuideWindow, window))
                _featureGuideWindow = null;
        };
        window.ShortcutHelpRequested += () =>
        {
            if (!_closing && !ShortcutHelpPopup.IsOpen)
                ToggleShortcutHelp();
        };
        _featureGuideWindow = window;
        window.Show();
    }

    private void UpdateStatus_Click(object sender, RoutedEventArgs e)
    {
        FolderBreakdownPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        SettingsPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;

        if (_updateNotesWindow is not null)
        {
            if (_updateNotesWindow.WindowState == WindowState.Minimized)
                _updateNotesWindow.WindowState = WindowState.Normal;
            _updateNotesWindow.Activate();
            return;
        }

        var window = new UpdateNotesWindow(
            _appVersion,
            _lastUpdateCheckResult,
            ct => RefreshUpdateStatusAsync(scheduleSave: true, ct),
            release => ShowUpdatePrompt(release, autoStartDownload: true))
        {
            Owner = this
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_updateNotesWindow, window))
                _updateNotesWindow = null;
        };
        _updateNotesWindow = window;
        window.Show();
    }

    private async Task<UpdateCheckResult> RefreshUpdateStatusAsync(
        bool scheduleSave, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            _updateCheckCancellation.Token, cancellationToken);
        var result = await _updateCheckService.CheckForUpdatesAsync(_appVersion, linked.Token);
        if (_closing || linked.IsCancellationRequested)
            return result;

        _lastUpdateCheckResult = result;
        if (result.Succeeded)
        {
            _lastUpdateCheckUtc = DateTime.UtcNow;
            _latestKnownVersion = result.LatestRelease?.Version.ToString();
            ApplyUpdateIndicator(result.IsUpdateAvailable ? result.LatestRelease?.Version : null);
            if (scheduleSave)
                ScheduleSessionSave();
        }
        return result;
    }

    private async Task CheckAndPromptForUpdateOnStartupAsync()
    {
        var result = await RefreshUpdateStatusAsync(scheduleSave: true);
        if (_closing || !IsLoaded || !IsVisible
            || _startupUpdatePromptShown
            || _updateNotesWindow is not null
            || _updatePromptWindow is not null)
        {
            return;
        }

        if (result.Succeeded)
        {
            if (result.IsUpdateAvailable && result.LatestRelease is { } latest
                && UpdateCheckService.ShouldPromptForUpdate(_appVersion, latest.Version, _skippedUpdateVersion))
            {
                _startupUpdatePromptShown = true;
                ShowUpdatePrompt(latest, autoStartDownload: false);
            }
            return;
        }

        if (UpdateCheckService.TryParseVersion(_latestKnownVersion, out var knownVersion)
            && UpdateCheckService.ShouldPromptForUpdate(_appVersion, knownVersion, _skippedUpdateVersion))
        {
            _startupUpdatePromptShown = true;
            var fallback = new ReleaseNoteInfo(
                knownVersion!,
                $"V{knownVersion}",
                $"PaneDock V{knownVersion}",
                "",
                UpdateCheckService.ReleasesPageUrl,
                null,
                null);
            ShowUpdatePrompt(fallback, autoStartDownload: false);
        }
    }

    private void ShowUpdatePrompt(ReleaseNoteInfo release, bool autoStartDownload)
    {
        FolderBreakdownPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        SettingsPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;

        if (_updatePromptWindow is not null)
        {
            if (_updatePromptWindow.WindowState == WindowState.Minimized)
                _updatePromptWindow.WindowState = WindowState.Normal;
            _updatePromptWindow.Activate();
            return;
        }

        var window = new UpdatePromptWindow(
            _appVersion,
            release,
            _updateCheckService.DownloadInstallerAsync,
            beforeLaunchInstaller: SaveSession,
            autoStartDownload: autoStartDownload)
        {
            Owner = this
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_updatePromptWindow, window))
                _updatePromptWindow = null;

            if (window.SkipThisVersion)
            {
                _skippedUpdateVersion = release.Version.ToString();
                ScheduleSessionSave();
                UpdateActivityText($"V{release.Version} 업데이트 알림을 건너뛰었습니다.");
            }
            else if (window.UpdateLaunched)
            {
                UpdateActivityText($"V{release.Version} 설치 프로그램을 실행했습니다.");
            }
        };
        _updatePromptWindow = window;
        window.Show();
        window.Activate();
    }

    private void ApplyUpdateIndicator(Version? availableVersion)
    {
        if (availableVersion is not null && availableVersion > _appVersion)
        {
            UpdateBadgeDot.Visibility = Visibility.Visible;
            UpdateStatusButton.ToolTip =
                $"새 버전 V{availableVersion} 출시 · 클릭하여 변경 내용 및 다운로드 확인";
        }
        else
        {
            UpdateBadgeDot.Visibility = Visibility.Collapsed;
            UpdateStatusButton.ToolTip = "새 버전 확인 · 최신 변경 내용";
        }
    }

    private void ShortcutHelp_Click(object sender, RoutedEventArgs e) =>
        ToggleShortcutHelp();

    private void ShortcutHelpClose_Click(object sender, RoutedEventArgs e) =>
        ShortcutHelpPopup.IsOpen = false;

    private void ShortcutHelp_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F1)
        {
            ShortcutHelpPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void ToggleShortcutHelp()
    {
        if (ShortcutHelpPopup.IsOpen)
        {
            ShortcutHelpPopup.IsOpen = false;
            return;
        }
        FolderBreakdownPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        SettingsPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;
        ShortcutHelpScroll.ScrollToTop();
        ShortcutHelpPopup.IsOpen = true;
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsPopup.IsOpen)
        {
            SettingsPopup.IsOpen = false;
            return;
        }

        FolderBreakdownPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;

        RefreshSettingsUi();
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (!_closing)
                SettingsPopup.IsOpen = true;
        }, DispatcherPriority.Background);
    }

    private void SettingsClose_Click(object sender, RoutedEventArgs e) =>
        SettingsPopup.IsOpen = false;

    private void SettingsPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SettingsPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void RefreshSettingsUi()
    {
        _updatingSettingsControls = true;
        try
        {
            var enabled = WindowsStartupRegistration.IsEnabled();
            var exePath = WindowsStartupRegistration.GetCurrentExecutablePath();
            AutoStartCheckBox.IsChecked = enabled;
            AutoStartCheckBox.IsEnabled = enabled || !string.IsNullOrWhiteSpace(exePath);
            AutoStartStatusText.Text = enabled
                ? "자동 실행 사용 중 (Windows 로그인 시 자동 시작)"
                : !string.IsNullOrWhiteSpace(exePath)
                    ? "자동 실행 꺼짐"
                    : "실행 파일(PaneDock.exe) 경로를 찾을 수 없음";
            AutoStartStatusText.ToolTip = exePath;
        }
        finally
        {
            _updatingSettingsControls = false;
        }
    }

    private void AutoStartCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingSettingsControls || _initializing)
            return;

        var desired = AutoStartCheckBox.IsChecked == true;
        if (!WindowsStartupRegistration.TrySetEnabled(desired, out var error))
        {
            _updatingSettingsControls = true;
            AutoStartCheckBox.IsChecked = !desired;
            _updatingSettingsControls = false;
            MessageBox.Show(this,
                $"Windows 시작 프로그램 설정을 변경하지 못했습니다.\n\n{error}",
                "PaneDock 환경 설정", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSettingsUi();
            return;
        }

        RefreshSettingsUi();
        UpdateActivityText(desired
            ? "Windows 시작 시 자동 실행을 켰습니다."
            : "Windows 시작 시 자동 실행을 껐습니다.");
    }

    private sealed record PinnedFolderViewItem(
        int Index,
        string DisplayName,
        string FullPath,
        string SlotText,
        Visibility SlotVisibility,
        bool CanMoveUp,
        bool CanMoveDown);

    private void PinFolder_Click(object sender, RoutedEventArgs e) =>
        ToggleCurrentBookmark(_activePane ?? _panes[0]);

    private void BookmarkAddCurrent_Click(object sender, RoutedEventArgs e) =>
        ToggleCurrentBookmark(_activePane ?? _panes[0]);

    private void Bookmarks_Click(object sender, RoutedEventArgs e) =>
        ToggleBookmarksPopup(fromClick: true);

    private void BookmarksClose_Click(object sender, RoutedEventArgs e) =>
        BookmarksPopup.IsOpen = false;

    private void BookmarksPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            BookmarksPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void ToggleBookmarksPopup(bool fromClick)
    {
        if (BookmarksPopup.IsOpen)
        {
            BookmarksPopup.IsOpen = false;
            return;
        }

        FolderBreakdownPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;
        RefreshBookmarksUi();

        if (fromClick)
        {
            // A StaysOpen=False popup opened synchronously during Click can close
            // immediately from the same mouse gesture.
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (!_closing)
                    BookmarksPopup.IsOpen = true;
            }, DispatcherPriority.Background);
        }
        else
        {
            BookmarksPopup.IsOpen = true;
        }
    }

    private void ToggleCurrentBookmark(ExplorerPane pane) =>
        ToggleBookmarkPath(pane.CurrentPath);

    private void ToggleBookmarkPath(string? path)
    {
        if (!PinnedFolderService.CanPin(path))
            return;

        _pinnedFolders = PinnedFolderService.Toggle(_pinnedFolders, path, out var added);
        if (!added && !PinnedFolderService.IsPinned(_pinnedFolders, path)
            && _pinnedFolders.Count >= PinnedFolderService.MaxPinnedFolders)
        {
            UpdateActivityText($"즐겨찾기는 최대 {PinnedFolderService.MaxPinnedFolders}개까지 등록할 수 있습니다.");
        }
        RefreshBookmarksUi();
        ScheduleSessionSave();
    }

    private void OpenBookmarkSlot(ExplorerPane pane, int slotNumber)
    {
        var path = PinnedFolderService.TryGetSlotPath(_pinnedFolders, slotNumber);
        if (path is null)
            return;

        BookmarksPopup.IsOpen = false;
        pane.NavigateTo(path);
    }

    private void BookmarkOpen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path })
            return;
        BookmarksPopup.IsOpen = false;
        (_activePane ?? _panes[0]).NavigateTo(path);
    }

    private void BookmarkOpenNewTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path })
            return;
        BookmarksPopup.IsOpen = false;
        (_activePane ?? _panes[0]).OpenInNewTab(path);
    }

    private void BookmarkMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int index })
            return;
        _pinnedFolders = PinnedFolderService.Move(_pinnedFolders, index, index - 1);
        RefreshBookmarksUi();
        ScheduleSessionSave();
    }

    private void BookmarkMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int index })
            return;
        _pinnedFolders = PinnedFolderService.Move(_pinnedFolders, index, index + 1);
        RefreshBookmarksUi();
        ScheduleSessionSave();
    }

    private void BookmarkRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path })
            return;
        _pinnedFolders = PinnedFolderService.Remove(_pinnedFolders, path);
        RefreshBookmarksUi();
        ScheduleSessionSave();
    }

    private void RefreshBookmarksUi()
    {
        BookmarksList.ItemsSource = _pinnedFolders
            .Select((path, index) => new PinnedFolderViewItem(
                Index: index,
                DisplayName: PinnedFolderService.GetDisplayName(path),
                FullPath: path,
                SlotText: index < PinnedFolderService.QuickSlotCount ? (index + 1).ToString() : "",
                SlotVisibility: index < PinnedFolderService.QuickSlotCount
                    ? Visibility.Visible : Visibility.Collapsed,
                CanMoveUp: index > 0,
                CanMoveDown: index < _pinnedFolders.Count - 1))
            .ToArray();
        BookmarksEmptyText.Visibility = _pinnedFolders.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
        BookmarksLabel.Text = _pinnedFolders.Count > 0
            ? $"즐겨찾기 ({_pinnedFolders.Count}/{PinnedFolderService.MaxPinnedFolders}) ▾"
            : "즐겨찾기 ▾";
        if (_panes is not null)
        {
            foreach (var pane in _panes)
                pane.SetPinnedFolders(_pinnedFolders);
        }
        UpdatePinButtonState();
    }

    private void UpdatePinButtonState()
    {
        if (_panes is null || _panes.Length == 0)
            return;

        var currentPath = (_activePane ?? _panes[0]).CurrentPath;
        var canPin = PinnedFolderService.CanPin(currentPath);
        var isPinned = canPin && PinnedFolderService.IsPinned(_pinnedFolders, currentPath);
        var atLimit = canPin && !isPinned && _pinnedFolders.Count >= PinnedFolderService.MaxPinnedFolders;

        PinFolderButton.IsEnabled = canPin && !atLimit;
        PinFolderIcon.Source = AppIcons.Get(isPinned ? "IconStarFilled" : "IconStarOutline");
        PinFolderIcon.Opacity = canPin && !atLimit ? 1.0 : 0.45;
        PinFolderButton.ToolTip = !canPin
            ? "내 PC에서는 즐겨찾기에 고정할 수 없습니다."
            : atLimit
                ? $"즐겨찾기는 최대 {PinnedFolderService.MaxPinnedFolders}개까지 등록할 수 있습니다."
                : isPinned
                    ? "현재 폴더 즐겨찾기 해제 (Ctrl+B)"
                    : "현재 폴더 즐겨찾기 추가 (Ctrl+B)";

        BookmarkAddCurrentButton.IsEnabled = canPin && !atLimit;
        BookmarkAddCurrentIcon.Source = AppIcons.Get(isPinned ? "IconStarFilled" : atLimit ? "IconBlocked" : "IconAdd");
        BookmarkAddCurrentLabel.Text = isPinned
            ? "고정됨 (해제)"
            : atLimit ? $"최대 {PinnedFolderService.MaxPinnedFolders}개" : "현재 폴더";
    }

    private void SetActivePane(ExplorerPane selected)
    {
        _activePane = selected;
        foreach (var pane in _panes)
            pane.SetActive(ReferenceEquals(pane, selected));
        if (!_initializing && selected.IsVisible && !selected.IsKeyboardFocusWithin
            && _panes.Any(pane => !ReferenceEquals(pane, selected) && pane.IsKeyboardFocusWithin))
        {
            selected.Focus();
        }
        UpdateActivityText();
        UpdatePinButtonState();
        UpdateGitMenuButtonState();
        UpdateFolderSummarySelection();
        UpdatePreviewSelection();
        UpdateSharedFolderTreeHeader();
        _ = SyncSharedFolderTreeAsync();
        ScheduleSessionSave();
    }

    private sealed record WorkspaceProfileViewItem(string Name, string Summary);

    private void Profiles_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesPopup.IsOpen)
        {
            ProfilesPopup.IsOpen = false;
            return;
        }

        FolderBreakdownPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;

        RefreshProfilesUi();
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (!_closing)
            {
                ProfilesPopup.IsOpen = true;
                ProfileNameBox.Focus();
            }
        }, DispatcherPriority.Background);
    }

    private void ProfilesClose_Click(object sender, RoutedEventArgs e) =>
        ProfilesPopup.IsOpen = false;

    private void ProfilesPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ProfilesPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void ProfileNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SaveProfileFromInput();
        }
    }

    private void ProfileSave_Click(object sender, RoutedEventArgs e) =>
        SaveProfileFromInput();

    private void SaveProfileFromInput()
    {
        var name = WorkspaceProfileService.NormalizeName(ProfileNameBox.Text);
        if (name is null)
        {
            UpdateActivityText("프리셋 이름을 입력하세요.");
            ProfileNameBox.Focus();
            return;
        }

        var profile = CaptureCurrentProfile(name);
        _profiles = WorkspaceProfileService.SaveOrUpdate(_profiles, profile, out var saved);
        if (!saved)
        {
            UpdateActivityText($"프리셋은 최대 {WorkspaceProfileService.MaxProfiles}개까지 저장할 수 있습니다.");
            return;
        }

        ProfileNameBox.Text = "";
        RefreshProfilesUi();
        ScheduleSessionSave();
        UpdateActivityText($"작업공간 프리셋 저장: {name}");
    }

    private void ProfileApply_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name })
            return;

        var profile = _profiles.FirstOrDefault(p =>
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
            return;

        ProfilesPopup.IsOpen = false;
        ApplyWorkspaceProfile(profile);
    }

    private void ProfileOverwrite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name })
            return;

        var updated = CaptureCurrentProfile(name);
        _profiles = WorkspaceProfileService.SaveOrUpdate(_profiles, updated, out var saved);
        if (saved)
        {
            RefreshProfilesUi();
            ScheduleSessionSave();
            UpdateActivityText($"작업공간 프리셋 갱신: {name}");
        }
    }

    private void ProfileDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name })
            return;

        _profiles = WorkspaceProfileService.Delete(_profiles, name);
        RefreshProfilesUi();
        ScheduleSessionSave();
        UpdateActivityText($"작업공간 프리셋 삭제: {name}");
    }

    private void RefreshProfilesUi()
    {
        ProfilesList.ItemsSource = _profiles
            .Select(profile =>
            {
                var paneCount = PaneLayoutInfo.GetPaneCount(profile.Layout);
                var tabCount = profile.Panes.Take(paneCount).Sum(p => p.TabPaths.Count);
                return new WorkspaceProfileViewItem(
                    profile.Name,
                    $"{paneCount}개 패널 · 총 {tabCount}개 탭");
            })
            .ToArray();
        ProfilesEmptyText.Visibility = _profiles.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
        ProfilesLabel.Text = _profiles.Count > 0
            ? $"프리셋 ({_profiles.Count}) ▾"
            : "프리셋 ▾";
    }

    private WorkspaceProfile CaptureCurrentProfile(string name)
    {
        CaptureCurrentLayoutRatios();
        return new WorkspaceProfile
        {
            Name = name,
            Layout = _layout,
            ActivePaneNumber = _activePane?.Number ?? 1,
            LayoutRatios = _layoutRatios.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Clone()),
            Panes = _panes.Select(pane => pane.CaptureSession()).ToList()
        };
    }

    private void ApplyWorkspaceProfile(WorkspaceProfile profile)
    {
        if (_compareFirstPane is not null)
            StopFolderCompare();

        _layoutRatios.Clear();
        foreach (var (layout, ratio) in profile.LayoutRatios)
        {
            _layoutRatios[layout] = ratio.Clone();
        }

        for (var i = 0; i < _panes.Length; i++)
        {
            var paneSession = profile.Panes.ElementAtOrDefault(i) ?? new PaneSession();
            _panes[i].LoadSession(paneSession);
        }

        ApplyLayout(profile.Layout);
        var visibleCount = PaneLayoutInfo.GetPaneCount(profile.Layout);
        var targetPane = Math.Clamp(profile.ActivePaneNumber, 1, visibleCount);
        SetActivePane(_panes[targetPane - 1]);
        RefreshBookmarksUi();
        UpdateGitMenuButtonState();
        UpdatePreviewSelection(force: true);
        ScheduleSessionSave();
        UpdateActivityText($"작업공간 프리셋 적용: {profile.Name}");
    }

    private static string? ReadTortoiseGitProcPathFromRegistry()
    {
        var views = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default)
        };
        foreach (var (hive, view) in views)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\TortoiseGit");
                if (key?.GetValue("ProcPath") is string path && !string.IsNullOrWhiteSpace(path))
                    return path;
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                // Ignore restricted or missing registry views.
            }
        }
        return null;
    }

    private void UpdateGitMenuButtonState()
    {
        if (_panes is null || _panes.Length == 0)
            return;

        var active = _activePane ?? _panes[0];
        var repoRoot = active.GitSnapshot?.Root ?? active.GitRepositoryRoot;
        var inRepo = repoRoot is not null;
        var canClone = !inRepo && !string.IsNullOrWhiteSpace(active.CurrentPath)
            && !ExplorerLocations.IsThisPc(active.CurrentPath);

        GitMenuButton.IsEnabled = _gitEnvironment.IsAvailable && (inRepo || canClone);
        GitMenuButton.ToolTip = !_gitEnvironment.IsAvailable
            ? "TortoiseGit 또는 Git CLI가 설치되어 있지 않습니다."
            : inRepo
                ? $"Git 메뉴 열기 ({_gitEnvironment.BackendDisplayName})\n저장소: {repoRoot}"
                  + (active.GitSnapshot is { } snap ? $"\n브랜치: {snap.Branch}" : "")
                : canClone
                    ? $"Git Clone ({_gitEnvironment.BackendDisplayName})\n현재 폴더에 원격 저장소 복제: {active.CurrentPath}"
                    : "내 PC에서는 Git 작업을 사용할 수 없습니다.";
    }

    private void GitMenu_Click(object sender, RoutedEventArgs e)
    {
        if (GitMenuPopup.IsOpen)
        {
            GitMenuPopup.IsOpen = false;
            return;
        }
        OpenGitMenuPopup(_activePane ?? _panes[0], GitMenuButton);
    }

    private void GitMenuPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            GitMenuPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void OpenGitMenuPopup(ExplorerPane targetPane, UIElement placementTarget)
    {
        var repoRoot = targetPane.GitSnapshot?.Root
            ?? targetPane.GitRepositoryRoot
            ?? (!ExplorerLocations.IsThisPc(targetPane.CurrentPath)
                ? GitStatusService.FindRepositoryRoot(targetPane.CurrentPath)
                : null);
        var canClone = repoRoot is null && !string.IsNullOrWhiteSpace(targetPane.CurrentPath)
            && !ExplorerLocations.IsThisPc(targetPane.CurrentPath);
        if (repoRoot is null && !canClone)
        {
            UpdateActivityText("내 PC에서는 Git 작업을 사용할 수 없습니다.");
            return;
        }
        if (!_gitEnvironment.IsAvailable)
        {
            MessageBox.Show(this,
                "TortoiseGit 또는 Git CLI를 찾을 수 없습니다.\nTortoiseGit 또는 Git for Windows를 설치한 뒤 다시 시도하세요.",
                "PaneDock Git", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        FolderBreakdownPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        if (!SearchPanel.IsDeletionRunning)
            SearchPopup.IsOpen = false;

        _gitMenuTargetPane = targetPane;
        if (repoRoot is not null)
        {
            var branch = targetPane.GitSnapshot?.Branch ?? "(Git)";
            GitMenuBranchText.Text = branch;
            GitMenuRepoPathText.Text = repoRoot;
            GitMenuRepoPathText.ToolTip = repoRoot;
        }
        else
        {
            GitMenuBranchText.Text = "Git Clone";
            GitMenuRepoPathText.Text = targetPane.CurrentPath;
            GitMenuRepoPathText.ToolTip = targetPane.CurrentPath;
        }
        GitMenuBackendText.Text = _gitEnvironment.BackendDisplayName;

        PopulateGitMenuActions(isGitRepository: repoRoot is not null);
        GitMenuPopup.PlacementTarget = placementTarget;

        _ = Dispatcher.BeginInvoke(() =>
        {
            if (!_closing)
                GitMenuPopup.IsOpen = true;
        }, DispatcherPriority.Background);
    }

    private void PopulateGitMenuActions(bool isGitRepository)
    {
        GitMenuActionsPanel.Children.Clear();
        var itemStyle = new Style(typeof(Button), (Style)FindResource(typeof(Button)));
        itemStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        itemStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 6, 8, 6)));
        itemStyle.Setters.Add(new Setter(MarginProperty, new Thickness(0, 1, 0, 1)));
        itemStyle.Setters.Add(new Setter(MinHeightProperty, 0.0));
        itemStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        var hoverTrigger = new Trigger { Property = IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(BackgroundProperty, FindResource("SelectionBrush")));
        itemStyle.Triggers.Add(hoverTrigger);

        foreach (var item in GitCommandService.GetMenuActions(isGitRepository))
        {
            if (item.StartsGroup && GitMenuActionsPanel.Children.Count > 0)
            {
                var sep = new Border { Height = 1, Margin = new Thickness(4, 4, 4, 4) };
                sep.SetResourceReference(Border.BackgroundProperty, "BorderBrush");
                GitMenuActionsPanel.Children.Add(sep);
            }

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var icon = AppIcons.Create(AppIcons.GetGitActionIconKey(item.Action), 15, new Thickness(0, 0, 8, 0));
            Grid.SetColumn(icon, 0);
            row.Children.Add(icon);

            var content = new StackPanel();
            var title = new TextBlock
            {
                Text = item.Label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            var desc = new TextBlock
            {
                Text = item.Description,
                FontSize = 10,
                Margin = new Thickness(0, 1, 0, 0)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            content.Children.Add(title);
            content.Children.Add(desc);
            Grid.SetColumn(content, 1);
            row.Children.Add(content);

            var button = new Button
            {
                Style = itemStyle,
                Content = row,
                Tag = item.Action,
                ToolTip = item.Description
            };
            button.Click += async (s, _) =>
            {
                GitMenuPopup.IsOpen = false;
                if (s is Button { Tag: GitActionKind action } && _gitMenuTargetPane is { } pane)
                    await ExecuteGitActionAsync(pane, action);
            };
            GitMenuActionsPanel.Children.Add(button);
        }
    }

    private async Task ExecuteGitActionAsync(ExplorerPane pane, GitActionKind action)
    {
        if (action == GitActionKind.Clone)
        {
            await ExecuteGitCloneAsync(pane);
            return;
        }

        var repoRoot = pane.GitSnapshot?.Root
            ?? pane.GitRepositoryRoot
            ?? GitStatusService.FindRepositoryRoot(pane.CurrentPath);
        if (repoRoot is null)
        {
            UpdateActivityText("현재 폴더가 Git 저장소가 아닙니다.");
            return;
        }

        var branch = pane.GitSnapshot?.Branch ?? "Git";
        var targetPath = GitCommandService.ResolveTargetPath(action, pane.CurrentPath, repoRoot);

        if (_gitEnvironment.PreferredBackend == GitToolBackend.TortoiseGit
            && _gitEnvironment.TortoiseGitProcPath is { } tortoisePath)
        {
            if (!GitCommandService.TryStartTortoiseGit(tortoisePath, action, targetPath, out var process, out var error))
            {
                MessageBox.Show(this,
                    $"TortoiseGit을 실행할 수 없습니다.\n\n{error}",
                    "PaneDock Git", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            UpdateActivityText($"TortoiseGit {action} 실행: {targetPath}");
            if (process is not null)
            {
                _ = WaitForTortoiseGitAndRefreshAsync(process, repoRoot);
            }
            return;
        }

        if (_gitEnvironment.PreferredBackend != GitToolBackend.GitCli
            || _gitEnvironment.GitCliPath is not { } gitCliPath)
        {
            MessageBox.Show(this,
                "사용 가능한 Git 도구가 없습니다.",
                "PaneDock Git", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        switch (action)
        {
            case GitActionKind.Commit:
            {
                var commitInput = await GitCliDialogs.ShowCommitDialogAsync(this, gitCliPath, repoRoot, branch);
                if (commitInput is null)
                    return;
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Commit", repoRoot, branch,
                    ct => GitCommandService.CommitAsync(gitCliPath, repoRoot, commitInput.Value.Message, commitInput.Value.StageAll, ct));
                break;
            }
            case GitActionKind.Revert:
            {
                var scope = string.Equals(targetPath, repoRoot, StringComparison.OrdinalIgnoreCase) ? null : targetPath;
                var candidates = await GitCommandService.GetChangedEntriesForRevertAsync(
                    gitCliPath, repoRoot, scope, CancellationToken.None);
                if (candidates.Count == 0)
                {
                    MessageBox.Show(this, "되돌릴 변경 사항이 없습니다.", "Git Revert",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var selected = GitCliDialogs.ShowRevertDialog(this, repoRoot, candidates);
                if (selected is null || selected.Count == 0)
                    return;
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Revert", repoRoot, branch,
                    ct => GitCommandService.RevertPathsAsync(gitCliPath, repoRoot, selected, ct));
                break;
            }
            case GitActionKind.CleanUp:
            {
                var scope = string.Equals(targetPath, repoRoot, StringComparison.OrdinalIgnoreCase) ? null : targetPath;
                var includeIgnored = await GitCliDialogs.ShowCleanUpDialogAsync(this, gitCliPath, repoRoot, scope);
                if (includeIgnored is null)
                    return;
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Clean up", repoRoot, branch,
                    ct => GitCommandService.ExecuteCleanUpAsync(gitCliPath, repoRoot, scope, includeIgnored.Value, ct));
                break;
            }
            case GitActionKind.SwitchBranch:
            {
                var switchInput = await GitCliDialogs.ShowSwitchBranchDialogAsync(this, gitCliPath, repoRoot, branch);
                if (switchInput is null)
                    return;
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Switch / Checkout", repoRoot, branch,
                    ct => GitCommandService.SwitchBranchAsync(gitCliPath, repoRoot, switchInput.Value.BranchName, switchInput.Value.CreateNew, ct));
                break;
            }
            case GitActionKind.StashSave:
            {
                var stashInput = GitCliDialogs.ShowStashSaveDialog(this, repoRoot, branch);
                if (stashInput is null)
                    return;
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Stash Save", repoRoot, branch,
                    ct => GitCommandService.StashSaveAsync(gitCliPath, repoRoot, stashInput.Value.Message, stashInput.Value.IncludeUntracked, ct));
                break;
            }
            case GitActionKind.StashPop:
            {
                var stashes = await GitCommandService.GetStashListAsync(gitCliPath, repoRoot, CancellationToken.None);
                if (stashes.Count == 0)
                {
                    MessageBox.Show(this, "복원할 Stash가 없습니다.", "Git Stash Pop",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var selectedStash = GitCliDialogs.ShowStashPopDialog(this, repoRoot, stashes);
                if (selectedStash is null)
                    return;
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Stash Pop", repoRoot, branch,
                    ct => GitCommandService.StashPopAsync(gitCliPath, repoRoot, selectedStash.Reference, ct));
                break;
            }
            case GitActionKind.StatusDiff:
            {
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Diff / Status", repoRoot, branch,
                    async ct =>
                    {
                        var status = await GitCommandService.RunGitCliAsync(
                            gitCliPath, repoRoot, ["status", "--short", "--branch"], ct);
                        if (!status.Succeeded || status.Canceled || status.TimedOut)
                            return status;
                        var diff = await GitCommandService.RunGitCliAsync(
                            gitCliPath, repoRoot, ["diff", "--stat"], ct);
                        var combinedOut = status.StandardOutput.TrimEnd();
                        if (!string.IsNullOrWhiteSpace(diff.StandardOutput))
                            combinedOut += Environment.NewLine + Environment.NewLine + diff.StandardOutput.TrimEnd();
                        return new GitCliExecutionResult(
                            diff.Succeeded, diff.ExitCode,
                            $"{status.CommandDisplay} && {diff.CommandDisplay}",
                            combinedOut,
                            diff.StandardError);
                    });
                break;
            }
            case GitActionKind.Sync:
            {
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, "Git Sync", repoRoot, branch,
                    async ct =>
                    {
                        var fetch = await GitCommandService.RunGitCliAsync(
                            gitCliPath, repoRoot, ["fetch", "--all", "--prune"], ct);
                        if (!fetch.Succeeded || fetch.Canceled || fetch.TimedOut)
                            return fetch;
                        var status = await GitCommandService.RunGitCliAsync(
                            gitCliPath, repoRoot, ["status", "--short", "--branch"], ct);
                        var combinedOut = fetch.StandardOutput.TrimEnd();
                        if (!string.IsNullOrWhiteSpace(status.StandardOutput))
                            combinedOut = (combinedOut.Length > 0 ? combinedOut + Environment.NewLine + Environment.NewLine : "")
                                + status.StandardOutput.TrimEnd();
                        return new GitCliExecutionResult(
                            status.Succeeded, status.ExitCode,
                            $"{fetch.CommandDisplay} && {status.CommandDisplay}",
                            combinedOut,
                            string.Join(Environment.NewLine, new[] { fetch.StandardError, status.StandardError }
                                .Where(s => !string.IsNullOrWhiteSpace(s))));
                    });
                break;
            }
            default:
            {
                var args = GitCommandService.GetSimpleCliArguments(action);
                var title = $"Git {action}";
                await GitCliDialogs.RunWithOutputWindowAsync(
                    this, title, repoRoot, branch,
                    ct => GitCommandService.RunGitCliAsync(gitCliPath, repoRoot, args, ct));
                break;
            }
        }

        RefreshGitPanesForRepo(repoRoot);
    }

    private async Task ExecuteGitCloneAsync(ExplorerPane pane)
    {
        var destDir = pane.CurrentPath;
        if (string.IsNullOrWhiteSpace(destDir) || ExplorerLocations.IsThisPc(destDir))
        {
            UpdateActivityText("내 PC에서는 저장소를 복제할 수 없습니다.");
            return;
        }

        if (_gitEnvironment.PreferredBackend == GitToolBackend.TortoiseGit
            && _gitEnvironment.TortoiseGitProcPath is { } tortoisePath)
        {
            if (!GitCommandService.TryStartTortoiseGit(tortoisePath, GitActionKind.Clone, destDir, out var process, out var error))
            {
                MessageBox.Show(this,
                    $"TortoiseGit을 실행할 수 없습니다.\n\n{error}",
                    "PaneDock Git Clone", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            UpdateActivityText($"TortoiseGit Clone 실행: {destDir}");
            if (process is not null)
                _ = WaitForTortoiseGitAndRefreshFolderAsync(process, destDir);
            return;
        }

        if (_gitEnvironment.PreferredBackend != GitToolBackend.GitCli
            || _gitEnvironment.GitCliPath is not { } gitCliPath)
        {
            MessageBox.Show(this,
                "사용 가능한 Git 도구가 없습니다.",
                "PaneDock Git Clone", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cloneInput = GitCliDialogs.ShowCloneDialog(this, destDir);
        if (cloneInput is null)
            return;

        await GitCliDialogs.RunWithOutputWindowAsync(
            this, "Git Clone", destDir, "clone",
            ct => GitCommandService.CloneAsync(gitCliPath, destDir, cloneInput.Value.Url, cloneInput.Value.FolderName, ct));

        foreach (var p in _panes)
        {
            p.RefreshLocations([destDir]);
            p.RefreshGitStatusNow();
        }
        InvalidateSharedFolderTree([destDir]);
    }

    private async Task WaitForTortoiseGitAndRefreshFolderAsync(Process process, string folderPath)
    {
        try
        {
            await process.WaitForExitAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Process may already have exited or become inaccessible.
        }
        finally
        {
            process.Dispose();
        }

        if (!_closing)
        {
            foreach (var p in _panes)
            {
                p.RefreshLocations([folderPath]);
                p.RefreshGitStatusNow();
            }
            InvalidateSharedFolderTree([folderPath]);
        }
    }

    private async Task WaitForTortoiseGitAndRefreshAsync(Process process, string repoRoot)
    {
        try
        {
            await process.WaitForExitAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Process may already have exited or become inaccessible.
        }
        finally
        {
            process.Dispose();
        }

        if (!_closing)
            RefreshGitPanesForRepo(repoRoot);
    }

    private void RefreshGitPanesForRepo(string repoRoot)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoRoot));
        var prefix = Path.EndsInDirectorySeparator(normalizedRoot)
            ? normalizedRoot : normalizedRoot + Path.DirectorySeparatorChar;

        foreach (var pane in _panes)
        {
            var paneRoot = pane.GitSnapshot?.Root ?? pane.GitRepositoryRoot;
            var currentPath = pane.CurrentPath;
            var matchesRepo = (paneRoot is not null && string.Equals(paneRoot, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                || (!ExplorerLocations.IsThisPc(currentPath)
                    && (string.Equals(Path.TrimEndingDirectorySeparator(currentPath), normalizedRoot, StringComparison.OrdinalIgnoreCase)
                        || currentPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
            if (matchesRepo)
                pane.RefreshGitStatusNow(refreshFiles: true);
        }
    }

    private void UpdateActivityText(string? notice = null)
    {
        var active = _activePane ?? _panes[0];
        var baseText = $"활성 패널: {active.Number} · {PaneLayoutInfo.GetPaneCount(_layout)}개 패널";
        if (_compareFirstPane is not null && _compareSecondPane is not null)
        {
            var firstDiff = _compareFirstPane.CompareSnapshot?.DifferenceCount ?? 0;
            var secondDiff = _compareSecondPane.CompareSnapshot?.DifferenceCount ?? 0;
            baseText += $" · 비교 중 (패널 {_compareFirstPane.Number}: {firstDiff:N0} ↔ 패널 {_compareSecondPane.Number}: {secondDiff:N0})";
        }
        Activity.Text = string.IsNullOrEmpty(notice) ? baseText : $"{baseText} · {notice}";
    }

    private void SendToOtherPane_Click(object sender, RoutedEventArgs e)
    {
        var source = _activePane ?? _panes[0];
        var visibleCount = PaneLayoutInfo.GetPaneCount(_layout);
        var menu = new ContextMenu
        {
            PlacementTarget = SendToOtherPaneButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        for (var i = 1; i <= _panes.Length; i++)
        {
            var targetNumber = i;
            var targetPane = _panes[targetNumber - 1];
            var folderLabel = ExplorerLocations.IsThisPc(targetPane.CurrentPath)
                ? "내 PC"
                : PinnedFolderService.GetDisplayName(targetPane.CurrentPath);

            string header;
            bool enabled;
            if (targetNumber == source.Number)
            {
                header = $"패널 {targetNumber} (현재 패널)";
                enabled = false;
            }
            else if (targetNumber > visibleCount)
            {
                header = $"패널 {targetNumber} · {folderLabel} ({targetNumber}분할로 확장)";
                enabled = true;
            }
            else
            {
                header = $"패널 {targetNumber} · {folderLabel}";
                enabled = true;
            }

            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => SendPathToPane(source, targetNumber);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void MirrorActivePanePath(ExplorerPane source)
    {
        var targetNumber = FolderComparisonService.GetMirrorTargetPaneNumber(source.Number, _layout);
        SendPathToPane(source, targetNumber);
    }

    private void SendPathToPane(ExplorerPane source, int targetNumber)
    {
        if (targetNumber is < 1 or > 4 || source.Number == targetNumber)
            return;

        EnsurePaneVisible(targetNumber);
        var target = _panes[targetNumber - 1];
        target.OpenInNewTab(source.CurrentPath, activate: false);
        UpdateActivityText($"패널 {source.Number} 경로를 패널 {target.Number}의 새 탭으로 열었습니다.");
    }

    private void EnsurePaneVisible(int targetNumber)
    {
        if (FolderComparisonService.GetExpandedLayoutForPane(targetNumber, _layout) is { } expanded)
            ApplyLayout(expanded);
    }

    private void CompareToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingCompareControls || _panes is null)
            return;

        if (CompareToggleButton.IsChecked == true)
            StartFolderCompare(_activePane ?? _panes[0]);
        else
            StopFolderCompare();
    }

    private void CompareDiffOnly_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingCompareControls || _panes is null)
            return;

        _compareDifferencesOnly = CompareDiffOnlyToggle.IsChecked == true;
        UpdateFolderComparison();
    }

    private void ToggleFolderCompare(ExplorerPane source)
    {
        if (_compareFirstPane is not null)
            StopFolderCompare();
        else
            StartFolderCompare(source);
    }

    private void StartFolderCompare(ExplorerPane source)
    {
        var pair = FolderComparisonService.GetComparePanePair(source.Number, _layout);
        if (pair is null)
        {
            _updatingCompareControls = true;
            CompareToggleButton.IsChecked = false;
            CompareDiffOnlyToggle.IsChecked = false;
            CompareDiffOnlyToggle.Visibility = Visibility.Collapsed;
            _updatingCompareControls = false;
            UpdateActivityText("폴더 비교는 2개 이상의 패널이 표시될 때 사용할 수 있습니다.");
            return;
        }

        _compareFirstPane = _panes[pair.Value.FirstPaneNumber - 1];
        _compareSecondPane = _panes[pair.Value.SecondPaneNumber - 1];
        _updatingCompareControls = true;
        CompareToggleButton.IsChecked = true;
        CompareDiffOnlyToggle.Visibility = Visibility.Visible;
        CompareCopyDiffButton.Visibility = Visibility.Visible;
        _updatingCompareControls = false;
        UpdateResponsiveToolbar();
        UpdateFolderComparison();
    }

    private void StopFolderCompare()
    {
        _compareFirstPane = null;
        _compareSecondPane = null;
        _compareDifferencesOnly = false;
        foreach (var pane in _panes)
            pane.SetCompareSnapshot(null);

        _updatingCompareControls = true;
        CompareToggleButton.IsChecked = false;
        CompareDiffOnlyToggle.IsChecked = false;
        CompareDiffOnlyToggle.Visibility = Visibility.Collapsed;
        CompareCopyDiffButton.Visibility = Visibility.Collapsed;
        _updatingCompareControls = false;
        UpdateResponsiveToolbar();
        UpdateActivityText();
    }

    private void CompareCopyDiff_Click(object sender, RoutedEventArgs e)
    {
        if (_compareFirstPane is null || _compareSecondPane is null)
            return;

        var firstTargets = GetCompareSyncTargets(_compareFirstPane);
        var secondTargets = GetCompareSyncTargets(_compareSecondPane);
        var menu = new ContextMenu
        {
            PlacementTarget = CompareCopyDiffButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        var firstToSecond = new MenuItem
        {
            Header = $"패널 {_compareFirstPane.Number} → 패널 {_compareSecondPane.Number} ({firstTargets.Count:N0}개 유일·최신 복사)",
            IsEnabled = firstTargets.Count > 0 && !ExplorerLocations.IsThisPc(_compareSecondPane.CurrentPath)
        };
        firstToSecond.Click += async (_, _) =>
            await CopyCompareDifferencesAsync(_compareFirstPane, _compareSecondPane, firstTargets);

        var secondToFirst = new MenuItem
        {
            Header = $"패널 {_compareSecondPane.Number} → 패널 {_compareFirstPane.Number} ({secondTargets.Count:N0}개 유일·최신 복사)",
            IsEnabled = secondTargets.Count > 0 && !ExplorerLocations.IsThisPc(_compareFirstPane.CurrentPath)
        };
        secondToFirst.Click += async (_, _) =>
            await CopyCompareDifferencesAsync(_compareSecondPane, _compareFirstPane, secondTargets);

        menu.Items.Add(firstToSecond);
        menu.Items.Add(secondToFirst);
        menu.IsOpen = true;
    }

    private static IReadOnlyList<ExplorerEntry> GetCompareSyncTargets(ExplorerPane sourcePane)
    {
        var snapshot = sourcePane.CompareSnapshot;
        if (snapshot is null)
            return [];
        return FolderComparisonService.GetSyncCopyTargets(sourcePane.CurrentEntries, snapshot.Entries);
    }

    private async Task CopyCompareDifferencesAsync(
        ExplorerPane sourcePane,
        ExplorerPane targetPane,
        IReadOnlyList<ExplorerEntry> targets)
    {
        if (targets.Count == 0)
            return;

        var destination = targetPane.CurrentPath;
        if (ExplorerLocations.IsThisPc(destination))
        {
            MessageBox.Show(this, "내 PC 화면에는 복사할 수 없습니다.", "폴더 비교 복사",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var paths = targets.Select(entry => entry.FullPath).ToArray();
        var preflight = await Task.Run(() => FileTransferPreflight.Check(paths, destination));
        if (!preflight.CanProceed)
        {
            MessageBox.Show(this, preflight.Error!, "폴더 비교 복사",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var diff = sourcePane.CompareSnapshot?.Entries;
        var onlyCount = diff is null ? 0 : targets.Count(t =>
            diff.TryGetValue(t.Name, out var s) && s.Kind == CompareDifferenceKind.OnlyHere);
        var newerCount = targets.Count - onlyCount;
        var prompt = $"패널 {sourcePane.Number}의 차이 항목 {targets.Count:N0}개를 패널 {targetPane.Number} 폴더로 복사하시겠습니까?\n"
            + $"• 유일 항목: {onlyCount:N0}개 · 최신 파일: {newerCount:N0}개\n"
            + $"• 대상 위치: {destination}"
            + (preflight.Collisions.Count > 0
                ? $"\n\n※ 대상 폴더에 같은 이름의 항목이 {preflight.Collisions.Count:N0}개 있어 Windows에서 덮어쓰기 여부를 확인합니다."
                : "");

        if (MessageBox.Show(this, prompt, "비교 차이 항목 복사",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var result = await ShellFileOperation.RunDetailedAsync(
            new WindowInteropHelper(this).Handle, FileCommand.Copy, destination, paths);
        targetPane.RefreshLocations([destination]);
        sourcePane.RefreshLocations([sourcePane.CurrentPath]);
        UpdateFolderComparison();
        UpdateActivityText(result.Describe(FileCommand.Copy));
        if (result.Error is not null)
        {
            MessageBox.Show(this, result.Describe(FileCommand.Copy) + "\n\n" + result.Error,
                "폴더 비교 복사 오류", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void UpdateFolderComparison()
    {
        if (_compareFirstPane is null || _compareSecondPane is null)
            return;

        var visibleCount = PaneLayoutInfo.GetPaneCount(_layout);
        if (_compareFirstPane.Number > visibleCount || _compareSecondPane.Number > visibleCount)
        {
            StopFolderCompare();
            return;
        }

        var firstEntries = _compareFirstPane.CurrentEntries;
        var secondEntries = _compareSecondPane.CurrentEntries;
        var firstDiffs = FolderComparisonService.Compare(firstEntries, secondEntries);
        var secondDiffs = FolderComparisonService.Compare(secondEntries, firstEntries);

        _compareFirstPane.SetCompareSnapshot(
            new FolderCompareSnapshot(firstDiffs, _compareDifferencesOnly, _compareSecondPane.Number));
        _compareSecondPane.SetCompareSnapshot(
            new FolderCompareSnapshot(secondDiffs, _compareDifferencesOnly, _compareFirstPane.Number));
        UpdateActivityText();
    }

    private void UpdateFolderSummarySelection(bool force = false)
    {
        if (_closing || _activePane is null)
            return;

        var (files, folders) = _activePane.GetSelectionCounts();
        SelectedItemsSummary.Text = files + folders == 0
            ? "선택 항목 없음"
            : $"선택: 파일 {files:N0} · 폴더 {folders:N0}";
        UpdatePreviewSelection();

        var selected = _activePane.GetFoldersForAnalysis()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var key = _activePane.Number + "|" + string.Join("|",
            selected.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
        if (!force && string.Equals(key, _folderSelectionKey, StringComparison.Ordinal))
            return;

        _folderSelectionKey = key;
        _folderAnalysisTargets = selected;
        _folderAnalysisTimer.Stop();
        _folderAnalysisGeneration++;
        _folderAnalysisCancellation?.Cancel();
        FolderBreakdownGrid.ItemsSource = null;
        DiskUsageList.ItemsSource = null;
        DiskUsageEmptyText.Visibility = Visibility.Visible;

        if (selected.Length == 0)
        {
            var canAnalyzeCurrent = !ExplorerLocations.IsThisPc(_activePane.CurrentPath);
            FolderSummaryButton.IsEnabled = canAnalyzeCurrent;
            FolderSummaryText.Text = canAnalyzeCurrent
                ? "현재 폴더 용량 분석"
                : "폴더를 선택하면 파일 수·용량 계산";
            FolderBreakdownStatus.Text = canAnalyzeCurrent
                ? "버튼을 클릭하면 현재 폴더의 하위 폴더별 용량 점유율을 분석합니다."
                : "분석할 폴더를 선택하세요.";
            DiskUsageEmptyText.Text = FolderBreakdownStatus.Text;
            if (!force)
            {
                _analyzingCurrentFolder = false;
                _currentFolderAnalysisTarget = null;
                FolderBreakdownPopup.IsOpen = false;
            }
            return;
        }

        _analyzingCurrentFolder = false;
        _currentFolderAnalysisTarget = null;
        FolderSummaryButton.IsEnabled = true;
        FolderSummaryText.Text = $"{selected.Length:N0}개 폴더 · 계산 대기…";
        FolderBreakdownStatus.Text = $"{selected.Length:N0}개 폴더 분석을 준비 중입니다.";
        DiskUsageEmptyText.Text = FolderBreakdownStatus.Text;
        _folderAnalysisTimer.Start();
    }

    private async Task AnalyzeSelectedFoldersAsync()
    {
        if (_closing || _folderAnalysisTargets.Count == 0)
            return;

        var generation = _folderAnalysisGeneration;
        var selected = _folderAnalysisTargets.ToArray();
        var cancellation = new CancellationTokenSource();
        _folderAnalysisCancellation = cancellation;
        var finished = false;
        var progress = new Progress<FolderAnalysisProgress>(update =>
        {
            if (_closing || finished || generation != _folderAnalysisGeneration)
                return;
            FolderSummaryText.Text = $"{selected.Length:N0}개 폴더 · 계산 중…";
            FolderBreakdownStatus.Text = $"분석 중: {update.CurrentFolder} · "
                + $"파일 {update.Files:N0}개 · {FolderAnalysisItem.FormatSize(update.Bytes)}";
        });

        try
        {
            if (selected.Length == 1)
            {
                var usage = await _folderAnalysis.AnalyzeDiskUsageAsync(selected[0], progress, cancellation.Token);
                if (usage is null || _closing || generation != _folderAnalysisGeneration)
                    return;
                finished = true;

                ApplyDiskUsageReport(usage, isCurrentFolder: false);
                return;
            }

            var report = await _folderAnalysis.AnalyzeForUiAsync(selected, progress, cancellation.Token);
            if (report is null || _closing || generation != _folderAnalysisGeneration)
                return;
            finished = true;

            var bars = FolderAnalysisService.BuildUsageBarsFromRoots(report);
            DiskUsageList.ItemsSource = bars;
            DiskUsageEmptyText.Visibility = bars.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            if (bars.Count == 0)
                DiskUsageEmptyText.Text = "표시할 항목이 없습니다.";
            FolderBreakdownTitle.Text = $"선택 폴더 용량 점유율 ({report.Roots.Count:N0}개)";
            FolderBreakdownGrid.ItemsSource = report.Roots;
            FolderSummaryText.Text = $"{report.Roots.Count:N0}개 · "
                + $"파일 {report.TotalFiles:N0} · 하위 폴더 {report.TotalSubfolders:N0} · "
                + FolderAnalysisItem.FormatSize(report.TotalBytes);
            FolderBreakdownStatus.Text = $"합계: 파일 {report.TotalFiles:N0}개, "
                + $"하위 폴더 {report.TotalSubfolders:N0}개, "
                + $"총용량 {FolderAnalysisItem.FormatSize(report.TotalBytes)}"
                + (report.OverlappingRootsSkipped > 0
                    ? $" · 중첩 선택 {report.OverlappingRootsSkipped}개 제외" : "")
                + (report.SkippedFolders > 0
                    ? $" · 접근 불가/링크 {report.SkippedFolders}개 건너뜀" : "");
        }
        catch (OperationCanceledException)
        {
            if (!_closing && generation == _folderAnalysisGeneration)
                FolderBreakdownStatus.Text = "폴더 분석이 취소됐습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            if (!_closing && generation == _folderAnalysisGeneration)
            {
                FolderSummaryText.Text = "폴더 분석 실패 · 클릭해 확인";
                FolderBreakdownStatus.Text = "분석 실패: " + ex.Message;
            }
        }
        finally
        {
            finished = true;
            if (ReferenceEquals(_folderAnalysisCancellation, cancellation))
                _folderAnalysisCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task AnalyzeCurrentFolderDiskUsageAsync(string folderPath)
    {
        if (_closing || ExplorerLocations.IsThisPc(folderPath))
            return;

        _folderAnalysisTimer.Stop();
        var generation = ++_folderAnalysisGeneration;
        _folderAnalysisCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _folderAnalysisCancellation = cancellation;
        _analyzingCurrentFolder = true;
        _currentFolderAnalysisTarget = folderPath;

        DiskUsageList.ItemsSource = null;
        FolderBreakdownGrid.ItemsSource = null;
        DiskUsageEmptyText.Text = "현재 폴더 용량 점유율을 분석하고 있습니다…";
        DiskUsageEmptyText.Visibility = Visibility.Visible;
        FolderBreakdownTitle.Text = $"용량 점유율 · {PinnedFolderService.GetDisplayName(folderPath)}";
        FolderSummaryText.Text = "현재 폴더 · 계산 중…";
        FolderBreakdownStatus.Text = $"분석 중: {folderPath}";

        var finished = false;
        var progress = new Progress<FolderAnalysisProgress>(update =>
        {
            if (_closing || finished || generation != _folderAnalysisGeneration)
                return;
            FolderSummaryText.Text = "현재 폴더 · 계산 중…";
            FolderBreakdownStatus.Text = $"분석 중: {update.CurrentFolder} · "
                + $"파일 {update.Files:N0}개 · {FolderAnalysisItem.FormatSize(update.Bytes)}";
        });

        try
        {
            var usage = await _folderAnalysis.AnalyzeDiskUsageAsync(folderPath, progress, cancellation.Token);
            if (usage is null || _closing || generation != _folderAnalysisGeneration)
                return;
            finished = true;
            ApplyDiskUsageReport(usage, isCurrentFolder: true);
        }
        catch (OperationCanceledException)
        {
            if (!_closing && generation == _folderAnalysisGeneration)
                FolderBreakdownStatus.Text = "폴더 분석이 취소됐습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            if (!_closing && generation == _folderAnalysisGeneration)
            {
                FolderSummaryText.Text = "폴더 분석 실패 · 클릭해 확인";
                FolderBreakdownStatus.Text = "분석 실패: " + ex.Message;
            }
        }
        finally
        {
            finished = true;
            if (ReferenceEquals(_folderAnalysisCancellation, cancellation))
                _folderAnalysisCancellation = null;
            cancellation.Dispose();
        }
    }

    private void ApplyDiskUsageReport(FolderDiskUsageReport usage, bool isCurrentFolder)
    {
        FolderBreakdownTitle.Text = $"용량 점유율 · {PinnedFolderService.GetDisplayName(usage.TargetPath)}";
        DiskUsageList.ItemsSource = usage.Items;
        DiskUsageEmptyText.Visibility = usage.Items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (usage.Items.Count == 0)
            DiskUsageEmptyText.Text = usage.Error ?? "하위 항목이 없는 빈 폴더입니다.";

        FolderBreakdownGrid.ItemsSource = new[]
        {
            new FolderAnalysisItem(
                usage.TargetPath,
                usage.TotalFiles,
                usage.TotalSubfolders,
                usage.TotalBytes,
                usage.SkippedFolders,
                usage.Error)
        };

        var prefix = isCurrentFolder ? "현재 폴더" : "1개";
        FolderSummaryText.Text = $"{prefix} · "
            + $"파일 {usage.TotalFiles:N0} · 하위 폴더 {usage.TotalSubfolders:N0} · "
            + FolderAnalysisItem.FormatSize(usage.TotalBytes);

        FolderBreakdownStatus.Text = usage.Error is not null
            ? $"오류: {usage.Error}"
            : $"합계: 파일 {usage.TotalFiles:N0}개, 하위 폴더 {usage.TotalSubfolders:N0}개, "
              + $"총용량 {FolderAnalysisItem.FormatSize(usage.TotalBytes)}"
              + (usage.SkippedFolders > 0 ? $" · 접근 불가/링크 {usage.SkippedFolders}개 건너뜀" : "")
              + " · 폴더 막대를 클릭하면 해당 폴더로 이동합니다.";
    }

    private void FolderSummary_Click(object sender, RoutedEventArgs e)
    {
        if (SearchPanel.IsDeletionRunning) return;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        SearchPopup.IsOpen = false;
        if (FolderBreakdownPopup.IsOpen)
        {
            FolderBreakdownPopup.IsOpen = false;
            return;
        }
        // A StaysOpen=False popup opened during the button click may interpret
        // that same mouse input as an outside click and close immediately.
        // Open after the routed input has finished (as in the search popup).
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (!_closing && FolderSummaryButton.IsEnabled && !SearchPanel.IsDeletionRunning)
            {
                FolderBreakdownPopup.IsOpen = true;
                if (_folderAnalysisTargets.Count == 0
                    && _activePane is not null
                    && !ExplorerLocations.IsThisPc(_activePane.CurrentPath))
                {
                    _ = AnalyzeCurrentFolderDiskUsageAsync(_activePane.CurrentPath);
                }
            }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void AnalyzeCurrentFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_activePane is not null && !ExplorerLocations.IsThisPc(_activePane.CurrentPath))
            _ = AnalyzeCurrentFolderDiskUsageAsync(_activePane.CurrentPath);
    }

    private void FolderBreakdownClose_Click(object sender, RoutedEventArgs e) =>
        FolderBreakdownPopup.IsOpen = false;

    private void FolderSummaryRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (_analyzingCurrentFolder && !string.IsNullOrWhiteSpace(_currentFolderAnalysisTarget))
            _ = AnalyzeCurrentFolderDiskUsageAsync(_currentFolderAnalysisTarget);
        else
            UpdateFolderSummarySelection(force: true);
    }

    private void DiskUsageItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FolderDiskUsageEntry { CanNavigate: true } entry }
            && _activePane is not null)
        {
            FolderBreakdownPopup.IsOpen = false;
            _activePane.NavigateTo(entry.Path);
        }
    }

    private void FolderBreakdownGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FolderBreakdownGrid.SelectedItem is FolderAnalysisItem { Error: null } item
            && _activePane is not null)
        {
            FolderBreakdownPopup.IsOpen = false;
            _activePane.NavigateTo(item.Path);
        }
    }

    private void LayoutComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLayoutControls || _initializing)
            return;

        if (LayoutComboBox.SelectedItem is ComboBoxItem { Tag: string name }
            && Enum.TryParse(name, out PaneLayout layout)
            && layout != _layout)
            ApplyLayout(layout);
    }

    private void RootLayoutGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged && _lastToolbarState.HasValue)
            return;

        UpdateResponsiveToolbar(e.NewSize.Width);
    }

    private void UpdateResponsiveToolbar(double? availableWidth = null, bool resetHysteresis = false)
    {
        if (RootLayoutGrid is null || LayoutComboBox is null)
            return;

        var width = availableWidth ?? RootLayoutGrid.ActualWidth;
        var state = ToolbarLayoutPolicy.ComputeMainToolbar(
            width,
            _compareFirstPane is not null,
            resetHysteresis ? null : _lastToolbarState);

        if (_lastToolbarState.HasValue && _lastToolbarState.Value == state)
            return;

        _lastToolbarState = state;

        var compact = state.CompactActionButtons;
        var labelVisibility = compact ? Visibility.Collapsed : Visibility.Visible;
        var chevronVisibility = compact ? Visibility.Visible : Visibility.Collapsed;
        var iconMargin = compact ? new Thickness(0) : new Thickness(0, 0, 4, 0);
        var buttonPadding = compact ? new Thickness(6, 4, 6, 4) : new Thickness(8, 4, 8, 4);

        ProfilesLabel.Visibility = labelVisibility;
        ProfilesCompactChevron.Visibility = chevronVisibility;
        ProfilesIcon.Margin = iconMargin;
        ProfilesButton.Padding = buttonPadding;

        BookmarksLabel.Visibility = labelVisibility;
        BookmarksCompactChevron.Visibility = chevronVisibility;
        BookmarksIcon.Margin = iconMargin;
        BookmarksButton.Padding = buttonPadding;

        SendToLabel.Visibility = labelVisibility;
        SendToCompactChevron.Visibility = chevronVisibility;
        SendToIcon.Margin = iconMargin;
        SendToOtherPaneButton.Padding = buttonPadding;

        CompareLabel.Visibility = labelVisibility;
        CompareIcon.Margin = iconMargin;
        CompareToggleButton.Padding = buttonPadding;

        CompareCopyDiffLabel.Visibility = labelVisibility;
        CompareCopyDiffCompactChevron.Visibility = chevronVisibility;
        CompareCopyDiffIcon.Margin = iconMargin;
        CompareCopyDiffButton.Padding = buttonPadding;

        GitMenuLabel.Visibility = labelVisibility;
        GitMenuCompactChevron.Visibility = chevronVisibility;
        GitMenuIcon.Margin = iconMargin;
        GitMenuButton.Padding = buttonPadding;

        PreviewLabel.Visibility = labelVisibility;
        PreviewIcon.Margin = iconMargin;
        PreviewToggleButton.Padding = buttonPadding;

        BatchRenameLabel.Visibility = labelVisibility;
        BatchRenameIcon.Margin = iconMargin;
        BatchRenameButton.Padding = buttonPadding;

        ZipMenuLabel.Visibility = labelVisibility;
        ZipMenuCompactChevron.Visibility = chevronVisibility;
        ZipMenuIcon.Margin = iconMargin;
        ZipMenuButton.Padding = buttonPadding;
    }

    private void UpdateLayoutSelectionVisuals()
    {
        if (LayoutComboBox is null)
            return;

        _updatingLayoutControls = true;
        try
        {
            var layoutName = _layout.ToString();

            foreach (var item in LayoutComboBox.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag as string, layoutName, StringComparison.Ordinal))
                {
                    LayoutComboBox.SelectedItem = item;
                    break;
                }
            }
        }
        finally
        {
            _updatingLayoutControls = false;
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void OpenSearch_Click(object sender, RoutedEventArgs e)
    {
        if (SearchPopup.IsOpen)
            _ = SearchPanel.SearchNowAsync();
        else
            OpenSearch();
    }

    private void BatchRename_Click(object sender, RoutedEventArgs e)
    {
        var pane = _activePane ?? _panes[0];
        var window = new BatchRenameWindow(pane.GetSelectedFilesForBatchRename(), pane.CurrentPath)
        {
            Owner = this
        };
        window.FilesChanged += folders =>
        {
            foreach (var explorerPane in _panes)
                explorerPane.RefreshLocations(folders);
        };
        window.Show();
    }

    private void GlobalSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchPopup.IsOpen && !SearchPanel.IsDeletionRunning)
        {
            e.Handled = true;
            SearchPopup.IsOpen = false;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (SearchPopup.IsOpen)
                _ = SearchPanel.SearchNowAsync();
            else
                OpenSearch();
        }
    }

    private void GlobalSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _closing || SearchPanel.IsDeletionRunning) return;
        if (SearchPopup.IsOpen)
            SearchPanel.SetQuery(GlobalSearchBox.Text);
        else if (!string.IsNullOrWhiteSpace(GlobalSearchBox.Text))
        {
            // Opening a StaysOpen=False popup inside the TextChanged input
            // event can be dismissed by that same routed input. Defer it.
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (!_closing && !SearchPanel.IsDeletionRunning
                    && !SearchPopup.IsOpen
                    && !string.IsNullOrWhiteSpace(GlobalSearchBox.Text))
                    OpenSearch();
            }, DispatcherPriority.Background);
        }
    }

    private void OpenSearch()
    {
        if (SearchPanel.IsDeletionRunning || _closing) return;
        var pane = _activePane ?? _panes[0];
        SearchPanel.PrepareOpen(pane.CurrentPath, GlobalSearchBox.Text);
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        FolderBreakdownPopup.IsOpen = false;
        ResizeSearchPopup();
        SearchPopup.IsOpen = true;
        GlobalSearchBox.Focus();
    }

    private void OpenContentSearch()
    {
        if (SearchPanel.IsDeletionRunning)
            return;
        FolderBreakdownPopup.IsOpen = false;
        BookmarksPopup.IsOpen = false;
        GitMenuPopup.IsOpen = false;
        ProfilesPopup.IsOpen = false;
        ShortcutHelpPopup.IsOpen = false;

        var activeFolder = (_activePane ?? _panes[0]).CurrentPath;
        SearchPanel.PrepareContentSearchOpen(activeFolder);
        ResizeSearchPopup();
        SearchPopup.IsOpen = true;
    }

    private async void SearchPopup_Opened(object sender, EventArgs e) =>
        await SearchPanel.ActivateAsync();

    private void SearchPopup_Closed(object sender, EventArgs e)
    {
        if (SearchPanel.IsDeletionRunning)
        {
            // Keep the deletion result and partial-failure diagnostics visible.
            _ = Dispatcher.BeginInvoke(() => SearchPopup.IsOpen = true);
            return;
        }
        SearchPanel.Deactivate();
    }

    private void ResizeSearchPopup()
    {
        // Anchor below the title-bar search box. For a narrow window, shift
        // the wide results popup left rather than letting it go off-screen.
        var width = Math.Min(960, Math.Max(620, ActualWidth - 44));
        SearchPanel.Width = width;
        SearchPanel.Height = Math.Min(535, Math.Max(300, ActualHeight - 110));
        if (!GlobalSearchBox.IsLoaded) return;
        var inputLeft = GlobalSearchBox.TranslatePoint(new Point(0, 0), this).X;
        var popupLeft = Math.Clamp(inputLeft, 16, Math.Max(16, ActualWidth - width - 16));
        SearchPopup.HorizontalOffset = popupLeft - inputLeft;
    }

    private void ApplyLayout(PaneLayout layout)
    {
        CaptureCurrentLayoutRatios();
        _layout = layout;
        _columnSplitGrid = null;
        _rowSplitGrid = null;
        // WPF 컨트롤의 논리적 부모는 하나만 허용된다.
        // 레이아웃 변경 시 뷰를 보존한 채 부모 컨테이너만 재배치한다.
        RemovePaneParents(PaneHost);
        PaneHost.Children.Clear();
        PaneHost.RowDefinitions.Clear();
        PaneHost.ColumnDefinitions.Clear();

        switch (layout)
        {
            case PaneLayout.Single:
                BuildCells(PaneHost, 1, 1, _panes[0]);
                break;
            case PaneLayout.TwoColumns:
                BuildCells(PaneHost, 1, 2, _panes[0], _panes[1]);
                break;
            case PaneLayout.TwoRows:
                BuildCells(PaneHost, 2, 1, _panes[0], _panes[1]);
                break;
            case PaneLayout.FourGrid:
                BuildCells(PaneHost, 2, 2, _panes);
                break;
            case PaneLayout.ThreeLeft:
                var left = NewGrid(1, 2);
                PaneHost.Children.Add(left);
                Place(left, _panes[0], 0, 0);
                var right = NewGrid(2, 1);
                Place(left, right, 0, 2);
                Place(right, _panes[1], 0, 0);
                Place(right, _panes[2], 2, 0);
                break;
            case PaneLayout.ThreeTop:
                var vertical = NewGrid(2, 1);
                PaneHost.Children.Add(vertical);
                Place(vertical, _panes[0], 0, 0);
                var bottom = NewGrid(1, 2);
                Place(vertical, bottom, 2, 0);
                Place(bottom, _panes[1], 0, 0);
                Place(bottom, _panes[2], 0, 2);
                break;
            case PaneLayout.ThreeRows:
                BuildCells(PaneHost, 3, 1, _panes[0], _panes[1], _panes[2]);
                break;
            case PaneLayout.FourRows:
                BuildCells(PaneHost, 4, 1, _panes);
                break;
        }

        if (_activePane is not null)
        {
            var visibleCount = PaneLayoutInfo.GetPaneCount(layout);
            SetActivePane(_activePane.Number <= visibleCount ? _activePane : _panes[0]);
        }
        UpdateLayoutSelectionVisuals();
        UpdateFolderComparison();
        ScheduleSessionSave();
    }

    private void ScheduleSessionSave()
    {
        if (_initializing)
            return;
        _sessionSaveTimer.Stop();
        _sessionSaveTimer.Start();
    }

    private void SaveSession()
    {
        if (_initializing)
            return;
        try
        {
            CaptureCurrentLayoutRatios();
            _sessionStore.Save(new WorkspaceSession
            {
                Layout = _layout,
                ActivePaneNumber = _activePane?.Number ?? 1,
                IsDarkTheme = !_lightTheme,
                IsFolderTreeVisible = FolderTreeToggleButton.IsChecked == true,
                FolderTreeWidth = CaptureFolderTreeWidth(),
                IsPreviewVisible = PreviewToggleButton.IsChecked == true,
                PreviewWidth = CapturePreviewWidth(),
                LayoutRatios = _layoutRatios.ToDictionary(
                    pair => pair.Key, pair => pair.Value.Clone()),
                WindowPlacement = CaptureWindowPlacement(),
                LastUpdateCheckUtc = _lastUpdateCheckUtc,
                LatestKnownVersion = _latestKnownVersion,
                SkippedUpdateVersion = _skippedUpdateVersion,
                PinnedFolders = _pinnedFolders.ToList(),
                Profiles = _profiles.ToList(),
                Panes = _panes.Select(pane => pane.CaptureSession()).ToList()
            });
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            Trace.WriteLine($"PaneDock 작업공간 저장 실패: {ex}");
        }
    }

    private void RestoreWindowPlacement(WindowPlacementSession? placement)
    {
        if (placement is null) return;

        var visible = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var requested = new Rect(placement.Left, placement.Top, placement.Width, placement.Height);
        var intersection = Rect.Intersect(visible, requested);
        // A disconnected monitor can leave windows entirely outside the desktop.
        // Falling back to the centered default is safer than a hidden window.
        if (intersection.IsEmpty || intersection.Width < 180 || intersection.Height < 100)
            return;

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = placement.Left;
        Top = placement.Top;
        Width = placement.Width;
        Height = placement.Height;
        if (placement.IsMaximized)
            Loaded += (_, _) => WindowState = WindowState.Maximized;
    }

    private WindowPlacementSession CaptureWindowPlacement()
    {
        var bounds = WindowState != WindowState.Normal ? RestoreBounds
            : new Rect(Left, Top, ActualWidth, ActualHeight);
        if (bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top)
            || bounds.Width < MinWidth || bounds.Height < MinHeight)
            bounds = new Rect(100, 100, Math.Max(MinWidth, Width), Math.Max(MinHeight, Height));

        return new WindowPlacementSession
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            IsMaximized = WindowState == WindowState.Maximized
        };
    }

    private void CaptureCurrentLayoutRatios()
    {
        if (_columnSplitGrid is null && _rowSplitGrid is null)
            return;

        if (!_layoutRatios.TryGetValue(_layout, out var ratios))
        {
            ratios = new PaneSplitRatios();
            _layoutRatios[_layout] = ratios;
        }

        if (_columnSplitGrid is { ColumnDefinitions.Count: >= 3 } columns)
        {
            var first = columns.ColumnDefinitions[0].ActualWidth;
            var second = columns.ColumnDefinitions[2].ActualWidth;
            if (first + second > 1)
                ratios.FirstColumn = Math.Clamp(first / (first + second), 0.1, 0.9);
        }

        if (_rowSplitGrid is { RowDefinitions.Count: 3 } rows)
        {
            var first = rows.RowDefinitions[0].ActualHeight;
            var second = rows.RowDefinitions[2].ActualHeight;
            if (first + second > 1)
                ratios.FirstRow = Math.Clamp(first / (first + second), 0.1, 0.9);
        }
        else if (_rowSplitGrid is { RowDefinitions.Count: >= 5 } multiRows)
        {
            var heights = new List<double>();
            for (var r = 0; r < multiRows.RowDefinitions.Count; r += 2)
                heights.Add(multiRows.RowDefinitions[r].ActualHeight);
            var total = heights.Sum();
            if (total > 1)
            {
                var clamped = heights.Select(h => Math.Clamp(h / total, 0.05, 0.95)).ToArray();
                var clampedTotal = clamped.Sum();
                ratios.RowWeights = clamped.Select(w => w / clampedTotal).ToList();
            }
        }
    }

    private Grid NewGrid(int rows, int columns)
    {
        _layoutRatios.TryGetValue(_layout, out var saved);
        var columnRatio = saved?.FirstColumn ?? 0.5;
        var rowRatio = saved?.FirstRow ?? 0.5;
        var rowWeights = rows switch
        {
            1 => [1.0],
            2 => [rowRatio, 1 - rowRatio],
            _ => saved?.RowWeights is { Count: var count } savedWeights
                 && count == rows
                 && savedWeights.All(w => double.IsFinite(w) && w > 0)
                ? savedWeights.ToArray()
                : Enumerable.Repeat(1.0 / rows, rows).ToArray()
        };
        var grid = new Grid();
        for (var r = 0; r < rows * 2 - 1; r++)
            grid.RowDefinitions.Add(new RowDefinition
            {
                Height = r % 2 == 1 ? new GridLength(6)
                    : new GridLength(rowWeights[r / 2], GridUnitType.Star)
            });
        for (var c = 0; c < columns * 2 - 1; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = c % 2 == 1 ? new GridLength(6)
                    : new GridLength(c == 0 ? columnRatio : 1 - columnRatio, GridUnitType.Star)
            });
        if (rows >= 2)
        {
            _rowSplitGrid = grid;
            for (var r = 1; r < rows * 2 - 1; r += 2)
            {
                var splitter = new GridSplitter
                {
                    Height = 6,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = Brushes.Transparent,
                    ResizeDirection = GridResizeDirection.Rows,
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext
                };
                splitter.DragCompleted += (_, _) => SplitterDragCompleted();
                splitter.KeyUp += SplitterKeyUp;
                grid.Children.Add(splitter);
                Grid.SetRow(splitter, r);
                Grid.SetColumnSpan(splitter, columns * 2 - 1);
            }
        }
        if (columns == 2)
        {
            _columnSplitGrid = grid;
            var splitter = new GridSplitter
            {
                Width = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeDirection = GridResizeDirection.Columns
            };
            splitter.DragCompleted += (_, _) => SplitterDragCompleted();
            splitter.KeyUp += SplitterKeyUp;
            grid.Children.Add(splitter);
            Grid.SetColumn(grid.Children[^1], 1);
            Grid.SetRowSpan(grid.Children[^1], rows * 2 - 1);
        }
        return grid;
    }

    private void SplitterDragCompleted()
    {
        CaptureCurrentLayoutRatios();
        ScheduleSessionSave();
    }

    private void SplitterKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            SplitterDragCompleted();
    }

    private static void Place(Grid grid, UIElement child, int row, int column)
    {
        grid.Children.Add(child);
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
    }

    private void BuildCells(Grid host, int rows, int columns, params ExplorerPane[] panes)
    {
        var layout = NewGrid(rows, columns);
        host.Children.Add(layout);
        for (var i = 0; i < panes.Length; i++)
            Place(layout, panes[i], i / columns * 2, i % columns * 2);
    }

    private static void RemovePaneParents(DependencyObject node)
    {
        if (node is Panel panel)
        {
            foreach (var child in panel.Children.OfType<DependencyObject>().ToArray())
            {
                if (child is ExplorerPane)
                    panel.Children.Remove((UIElement)child);
                else
                    RemovePaneParents(child);
            }
        }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
        => ApplyTheme(_lightTheme);

    private void ApplyTheme(bool isDark)
    {
        _lightTheme = !isDark;
        ThemeIcon.Source = AppIcons.Get(_lightTheme ? "IconSun" : "IconMoon");
        ThemeLabel.Text = _lightTheme ? "Light" : "Dark";
        ThemeButton.ToolTip = _lightTheme
            ? "현재 Light · 클릭하면 Dark로 변경"
            : "현재 Dark · 클릭하면 Light로 변경";
        var resources = Application.Current.Resources;
        void Set(string key, string hex) =>
            resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

        if (_lightTheme)
        {
            Set("WindowBackground", "#F2F5FA");
            Set("CardBackground", "#FFFFFF");
            Set("PanelBackground", "#F8FAFD");
            Set("BorderBrush", "#CAD5E3");
            Set("TextPrimary", "#172338");
            Set("TextSecondary", "#52667E");
            Set("AccentBrush", "#1973C8");
            Set("SelectionBrush", "#C7E3FF");
            Set("InactiveSelectionBrush", "#E5EDF6");
        }
        else
        {
            Set("WindowBackground", "#111827");
            Set("CardBackground", "#1E293B");
            Set("PanelBackground", "#172234");
            Set("BorderBrush", "#344357");
            Set("TextPrimary", "#F2F6FB");
            Set("TextSecondary", "#9DB0C8");
            Set("AccentBrush", "#4DADFF");
            Set("SelectionBrush", "#254E74");
            Set("InactiveSelectionBrush", "#2B3A4E");
        }

        if (_activePane is not null)
            SetActivePane(_activePane);
        UpdateLayoutSelectionVisuals();
        UpdatePinButtonState();
        // Popups have separate focus scopes; WPF's default inactive-selection
        // colors can make selected rows unreadable in Dark mode. Keep both
        // search results and folder analysis in sync with the active theme.
        foreach (var control in new Control[] { FolderBreakdownGrid, DuplicateFilesGrid, SearchPanel.ResultGrid, SearchPanel.ContentResultGrid, PreviewArchiveGrid, SharedFolderTree })
        {
            control.Resources[SystemColors.HighlightBrushKey] =
                (Brush)FindResource("SelectionBrush");
            control.Resources[SystemColors.InactiveSelectionHighlightBrushKey] =
                (Brush)FindResource("InactiveSelectionBrush");
            control.Resources[SystemColors.HighlightTextBrushKey] =
                (Brush)FindResource("TextPrimary");
            control.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] =
                (Brush)FindResource("TextPrimary");
        }
        ScheduleSessionSave();
    }

    private void TogglePreviewPane() =>
        PreviewToggleButton.IsChecked = PreviewToggleButton.IsChecked != true;

    private void PreviewClose_Click(object sender, RoutedEventArgs e) =>
        PreviewToggleButton.IsChecked = false;

    private void PreviewToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_panes is null)
            return;

        var open = PreviewToggleButton.IsChecked == true;
        if (!open && PreviewColumn.ActualWidth >= 180)
            _previewWidth = Math.Clamp(PreviewColumn.ActualWidth, 240, 680);

        PreviewSplitterColumn.Width = open ? new GridLength(6) : new GridLength(0);
        PreviewColumn.Width = open ? new GridLength(_previewWidth) : new GridLength(0);
        PreviewSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PreviewSurface.Visibility = open ? Visibility.Visible : Visibility.Collapsed;

        if (open)
            UpdatePreviewSelection(force: true);
        else
        {
            _previewGeneration++;
            _previewCancellation?.Cancel();
            _lastPreviewPath = null;
            _previewArchivePath = null;
            _previewHashTargetPath = null;
            PreviewHashButton.IsEnabled = false;
            PreviewJsonFormatToggle.Visibility = Visibility.Collapsed;
            PreviewTailToggle.Visibility = Visibility.Collapsed;
            PreviewImage.Source = null;
            PreviewTextBox.Text = "";
            PreviewArchiveGrid.ItemsSource = null;
            PreviewArchiveHost.Visibility = Visibility.Collapsed;
        }

        ScheduleSessionSave();
    }

    private void PreviewSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (PreviewToggleButton.IsChecked == true && PreviewColumn.ActualWidth >= 180)
            _previewWidth = Math.Clamp(PreviewColumn.ActualWidth, 240, 680);
        ScheduleSessionSave();
    }

    private double CapturePreviewWidth() =>
        PreviewToggleButton.IsChecked == true && PreviewColumn.ActualWidth >= 180
            ? Math.Clamp(PreviewColumn.ActualWidth, 240, 680)
            : Math.Clamp(_previewWidth, 240, 680);

    private void PreviewOptionToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingPreviewOptionToggles || PreviewToggleButton.IsChecked != true)
            return;

        if (!string.IsNullOrWhiteSpace(_previewHashTargetPath))
            _ = PreviewSpecificFileAsync(_previewHashTargetPath, resetOptions: false);
        else
            UpdatePreviewSelection(force: true);
    }

    private async void PreviewHash_Click(object sender, RoutedEventArgs e)
    {
        if (_previewOperationRunning || string.IsNullOrWhiteSpace(_previewHashTargetPath)
            || !File.Exists(_previewHashTargetPath))
            return;

        var target = _previewHashTargetPath;
        _previewOperationRunning = true;
        PreviewHashButton.IsEnabled = false;
        PreviewFooter.Text = "SHA-256 해시를 계산하는 중…";
        PreviewFooter.Visibility = Visibility.Visible;
        try
        {
            var hash = await FilePreviewService.ComputeSha256Async(target, CancellationToken.None);
            if (_closing || !string.Equals(_previewHashTargetPath, target, StringComparison.OrdinalIgnoreCase))
                return;

            Clipboard.SetText(hash);
            PreviewFooter.Text = $"SHA-256 (복사됨): {hash}";
            PreviewFooter.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            if (!_closing)
            {
                PreviewFooter.Text = "SHA-256 계산 실패: " + ex.Message;
                PreviewFooter.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            _previewOperationRunning = false;
            if (!_closing)
                PreviewHashButton.IsEnabled = !string.IsNullOrWhiteSpace(_previewHashTargetPath);
        }
    }

    private async Task PreviewSpecificFileAsync(string filePath, bool resetOptions = true)
    {
        if (_closing || PreviewToggleButton.IsChecked != true || !File.Exists(filePath))
            return;

        var info = new FileInfo(filePath);
        var entry = new ExplorerEntry(
            info.FullName, info.Name, info.Extension, info.Length, info.LastWriteTime, false);
        await LoadPreviewForEntryAsync(entry, force: true, resetOptions: resetOptions);
    }

    private async void UpdatePreviewSelection(bool force = false)
    {
        if (_closing || PreviewToggleButton.IsChecked != true || _activePane is null)
            return;

        var entry = _activePane.GetPreviewTargetEntry();
        if (entry is null)
        {
            _lastPreviewPath = null;
            _previewGeneration++;
            _previewCancellation?.Cancel();
            ShowPreviewMessage("파일 미리보기", "선택 항목 없음", "파일을 선택하면 내용을 미리 볼 수 있습니다.");
            return;
        }

        if (entry.IsDirectory || entry.IsDrive)
        {
            _lastPreviewPath = null;
            _previewGeneration++;
            _previewCancellation?.Cancel();
            ShowPreviewMessage(entry.Name, entry.Kind, "폴더와 드라이브는 빠른 미리보기를 지원하지 않습니다.");
            return;
        }

        await LoadPreviewForEntryAsync(entry, force: force, resetOptions: !force || !string.Equals(_lastPreviewPath, entry.FullPath, StringComparison.OrdinalIgnoreCase));
    }

    private async Task LoadPreviewForEntryAsync(ExplorerEntry entry, bool force, bool resetOptions)
    {
        if (!force && string.Equals(_lastPreviewPath, entry.FullPath, StringComparison.OrdinalIgnoreCase))
            return;

        if (resetOptions)
        {
            _updatingPreviewOptionToggles = true;
            PreviewJsonFormatToggle.IsChecked = false;
            PreviewTailToggle.IsChecked = false;
            _updatingPreviewOptionToggles = false;
        }

        _lastPreviewPath = entry.FullPath;
        _previewHashTargetPath = entry.FullPath;
        PreviewHashButton.IsEnabled = !_previewOperationRunning;
        var tailMode = PreviewTailToggle.IsChecked == true;
        var prettyJson = PreviewJsonFormatToggle.IsChecked == true;
        var generation = ++_previewGeneration;
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCancellation = cts;

        ShowPreviewMessage(entry.Name, $"{entry.DisplaySize} · 불러오는 중…", "미리보기를 읽고 있습니다…", preserveHashTarget: true);

        try
        {
            var preview = await FilePreviewService.LoadPreviewAsync(
                entry.FullPath, cts.Token, tailMode: tailMode, prettyPrintJson: prettyJson);
            if (_closing || generation != _previewGeneration || cts.Token.IsCancellationRequested)
                return;

            var meta = preview.FileSize > 0
                ? $"{entry.DisplaySize} · {preview.ModifiedAt:yyyy-MM-dd HH:mm}"
                : entry.Kind;
            PreviewTitle.Text = preview.FileName;
            PreviewMeta.Text = meta;
            PreviewTitle.ToolTip = preview.FilePath;
            _previewHashTargetPath = preview.FilePath;
            PreviewHashButton.IsEnabled = !_previewOperationRunning;

            if (preview.Kind == FilePreviewKind.Text)
            {
                _previewArchivePath = null;
                PreviewArchiveGrid.ItemsSource = null;
                PreviewArchiveHost.Visibility = Visibility.Collapsed;
                PreviewImage.Source = null;
                PreviewImageHost.Visibility = Visibility.Collapsed;
                PreviewMessage.Visibility = Visibility.Collapsed;
                PreviewJsonFormatToggle.Visibility = preview.CanPrettyPrintJson ? Visibility.Visible : Visibility.Collapsed;
                PreviewTailToggle.Visibility = preview.IsTruncated ? Visibility.Visible : Visibility.Collapsed;
                PreviewTextBox.Text = preview.TextContent ?? "";
                PreviewTextBox.Visibility = Visibility.Visible;
                PreviewFooter.Text = preview.IsTruncated
                    ? (preview.IsTailMode
                        ? $"※ 대용량 파일의 마지막 {FilePreviewService.MaxTextPreviewBytes / 1024:N0} KB를 표시합니다."
                        : $"※ 대용량 파일이므로 앞 {FilePreviewService.MaxTextPreviewBytes / 1024:N0} KB만 표시합니다.")
                    : "";
                PreviewFooter.Visibility = preview.IsTruncated ? Visibility.Visible : Visibility.Collapsed;
                return;
            }

            PreviewJsonFormatToggle.Visibility = Visibility.Collapsed;
            PreviewTailToggle.Visibility = Visibility.Collapsed;

            if (preview.Kind == FilePreviewKind.Archive && preview.ArchiveSummary is { } archive)
            {
                _previewArchivePath = preview.FilePath;
                PreviewTextBox.Visibility = Visibility.Collapsed;
                PreviewTextBox.Text = "";
                PreviewImage.Source = null;
                PreviewImageHost.Visibility = Visibility.Collapsed;
                PreviewMessage.Visibility = Visibility.Collapsed;
                PreviewArchiveSummary.Text =
                    $"파일 {archive.FileCount:N0}개 · 폴더 {archive.DirectoryCount:N0}개 · " +
                    $"{FolderAnalysisItem.FormatSize(archive.TotalUncompressedBytes)} → " +
                    $"{FolderAnalysisItem.FormatSize(archive.TotalCompressedBytes)} ({archive.CompressionPercent}% 절감)";
                PreviewArchiveGrid.ItemsSource = archive.Entries;
                PreviewArchiveHost.Visibility = Visibility.Visible;
                PreviewFooter.Text = archive.IsTruncated
                    ? "※ 항목이 많아 처음 500개만 표시합니다."
                    : "";
                PreviewFooter.Visibility = archive.IsTruncated ? Visibility.Visible : Visibility.Collapsed;
                return;
            }

            if (preview.Kind == FilePreviewKind.Image)
            {
                _previewArchivePath = null;
                PreviewArchiveGrid.ItemsSource = null;
                PreviewArchiveHost.Visibility = Visibility.Collapsed;
                var bitmap = await Task.Run(() =>
                {
                    cts.Token.ThrowIfCancellationRequested();
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.DecodePixelWidth = 1200;
                    img.UriSource = new Uri(preview.FilePath);
                    img.EndInit();
                    img.Freeze();
                    return img;
                }, cts.Token);

                if (_closing || generation != _previewGeneration || cts.Token.IsCancellationRequested)
                    return;

                PreviewTextBox.Visibility = Visibility.Collapsed;
                PreviewTextBox.Text = "";
                PreviewMessage.Visibility = Visibility.Collapsed;
                PreviewFooter.Visibility = Visibility.Collapsed;
                PreviewImage.Source = bitmap;
                PreviewImageHost.Visibility = Visibility.Visible;
                return;
            }

            ShowPreviewMessage(preview.FileName, meta, preview.Message ?? "미리보기를 표시할 수 없습니다.", preserveHashTarget: true);
        }
        catch (OperationCanceledException)
        {
            // Selection changed before load completed.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or NotSupportedException or ArgumentException)
        {
            if (!_closing && generation == _previewGeneration)
                ShowPreviewMessage(entry.Name, entry.Kind, $"미리보기 실패: {ex.Message}");
        }
    }

    private void ShowPreviewMessage(string title, string meta, string message, bool preserveHashTarget = false)
    {
        _previewArchivePath = null;
        if (!preserveHashTarget)
        {
            _previewHashTargetPath = null;
            PreviewHashButton.IsEnabled = false;
            PreviewJsonFormatToggle.Visibility = Visibility.Collapsed;
            PreviewTailToggle.Visibility = Visibility.Collapsed;
        }
        PreviewArchiveGrid.ItemsSource = null;
        PreviewArchiveHost.Visibility = Visibility.Collapsed;
        PreviewTitle.Text = title;
        PreviewMeta.Text = meta;
        PreviewTextBox.Visibility = Visibility.Collapsed;
        PreviewTextBox.Text = "";
        PreviewImage.Source = null;
        PreviewImageHost.Visibility = Visibility.Collapsed;
        PreviewFooter.Visibility = Visibility.Collapsed;
        PreviewMessage.Text = message;
        PreviewMessage.Visibility = Visibility.Visible;
    }

    private async void DuplicateScan_Click(object sender, RoutedEventArgs e)
    {
        var pane = _activePane ?? _panes[0];
        var target = pane.CurrentPath;
        if (ExplorerLocations.IsThisPc(target) || !Directory.Exists(target))
        {
            DuplicateSummaryText.Text = "실제 폴더를 연 상태에서 중복 파일 스캔을 실행하세요.";
            return;
        }

        _duplicateCancellation?.Cancel();
        _duplicateCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _duplicateCancellation = cts;
        var generation = ++_duplicateScanGeneration;

        _duplicateItems = [];
        DuplicateFilesGrid.ItemsSource = _duplicateItems;
        DuplicateScanButton.IsEnabled = false;
        DuplicateCancelButton.IsEnabled = true;
        DuplicateDeleteButton.IsEnabled = false;
        DuplicateSummaryText.Text = $"중복 파일 스캔 시작: {target}";

        var progress = new Progress<DuplicateScanProgress>(update =>
        {
            if (_closing || generation != _duplicateScanGeneration)
                return;
            DuplicateSummaryText.Text =
                $"{update.Stage} · 파일 {update.FilesScanned:N0}개 확인"
                + (update.CandidatesChecked > 0 ? $" · 해시 {update.CandidatesChecked:N0}건" : "");
        });

        try
        {
            var report = await _duplicateService.ScanAsync(target, includeSubdirectories: true, progress, cts.Token);
            if (_closing || generation != _duplicateScanGeneration)
                return;

            if (report.Error is not null)
            {
                DuplicateSummaryText.Text = report.Error;
                return;
            }

            foreach (var group in report.Groups)
            {
                foreach (var item in group.Files)
                {
                    item.PropertyChanged += (_, _) => UpdateDuplicateDeleteButtonState();
                    _duplicateItems.Add(item);
                }
            }

            UpdateDuplicateDeleteButtonState();
            DuplicateSummaryText.Text = report.Groups.Count == 0
                ? $"스캔 완료: {report.FilesScanned:N0}개 파일 중 중복 없음"
                : $"중복 {report.Groups.Count:N0}개 그룹 ({_duplicateItems.Count:N0}개 파일) · 절약 가능 {FolderAnalysisItem.FormatSize(report.TotalWastedBytes)}";
        }
        catch (OperationCanceledException)
        {
            if (!_closing && generation == _duplicateScanGeneration)
                DuplicateSummaryText.Text = "중복 파일 스캔이 중지되었습니다.";
        }
        finally
        {
            if (ReferenceEquals(_duplicateCancellation, cts))
            {
                _duplicateCancellation = null;
                DuplicateScanButton.IsEnabled = true;
                DuplicateCancelButton.IsEnabled = false;
            }
            cts.Dispose();
        }
    }

    private void DuplicateCancel_Click(object sender, RoutedEventArgs e)
    {
        _duplicateScanGeneration++;
        _duplicateCancellation?.Cancel();
    }

    private void DuplicateFilesGrid_CurrentCellChanged(object? sender, EventArgs e)
    {
        DuplicateFilesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        UpdateDuplicateDeleteButtonState();
    }

    private void UpdateDuplicateDeleteButtonState()
    {
        var checkedItems = _duplicateItems.Where(item => item.IsChecked).ToArray();
        DuplicateDeleteButton.IsEnabled = checkedItems.Length > 0;
        if (checkedItems.Length > 0)
        {
            var totalBytes = checkedItems.Sum(item => item.Size);
            DuplicateDeleteButton.Content =
                $"선택 {checkedItems.Length:N0}개 휴지통 삭제 ({FolderAnalysisItem.FormatSize(totalBytes)})";
        }
        else
        {
            DuplicateDeleteButton.Content = "선택 항목 휴지통 삭제";
        }
    }

    private async void DuplicateDelete_Click(object sender, RoutedEventArgs e)
    {
        DuplicateFilesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var targets = _duplicateItems.Where(item => item.IsChecked && File.Exists(item.FullPath)).ToArray();
        if (targets.Length == 0)
            return;

        var totalBytes = targets.Sum(item => item.Size);
        var confirm = MessageBox.Show(this,
            $"선택한 중복 파일 {targets.Length:N0}개 ({FolderAnalysisItem.FormatSize(totalBytes)})를 휴지통으로 이동하시겠습니까?",
            "중복 파일 삭제 확인", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
            return;

        DuplicateDeleteButton.IsEnabled = false;
        DuplicateScanButton.IsEnabled = false;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var deletedCount = 0;
            var affectedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var folderGroup in targets.GroupBy(item => item.FolderPath, StringComparer.OrdinalIgnoreCase))
            {
                var paths = folderGroup.Select(item => item.FullPath).ToArray();
                var ok = await ShellFileOperation.RunAsync(hwnd, FileCommand.Delete, folderGroup.Key, paths);
                if (ok)
                {
                    affectedFolders.Add(folderGroup.Key);
                    foreach (var item in folderGroup)
                    {
                        if (!File.Exists(item.FullPath))
                        {
                            _duplicateItems.Remove(item);
                            deletedCount++;
                        }
                    }
                }
            }

            if (affectedFolders.Count > 0)
            {
                var folderArray = affectedFolders.ToArray();
                foreach (var pane in _panes)
                    pane.RefreshLocations(folderArray);
                UpdateFolderSummarySelection(force: true);
            }

            UpdateDuplicateDeleteButtonState();
            DuplicateSummaryText.Text = $"{deletedCount:N0}개 중복 파일을 휴지통으로 이동했습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(this,
                $"중복 파일 삭제 중 오류가 발생했습니다.\n\n{ex.Message}",
                "중복 파일 삭제", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (!_closing)
            {
                DuplicateScanButton.IsEnabled = true;
                UpdateDuplicateDeleteButtonState();
            }
        }
    }

    private void DuplicateFilesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DuplicateFilesGrid.SelectedItem is DuplicateFileItem item && _activePane is not null)
        {
            FolderBreakdownPopup.IsOpen = false;
            _activePane.NavigateTo(item.FolderPath);
        }
    }

    private ExplorerPane? GetZipCounterpartPane(ExplorerPane source)
    {
        var visibleCount = PaneLayoutInfo.GetPaneCount(_layout);
        for (var i = 0; i < visibleCount; i++)
        {
            var candidate = _panes[i];
            if (!ReferenceEquals(candidate, source)
                && !ExplorerLocations.IsThisPc(candidate.CurrentPath))
                return candidate;
        }
        return null;
    }

    private void ZipMenu_Click(object sender, RoutedEventArgs e)
    {
        var pane = _activePane ?? _panes[0];
        var currentPath = pane.CurrentPath;
        var isRealFolder = !ExplorerLocations.IsThisPc(currentPath);
        var selectedEntries = pane.GetSelectedEntries();
        var selectedZips = selectedEntries
            .Where(entry => !entry.IsDirectory && ZipArchiveService.IsZipFile(entry.FullPath))
            .Select(entry => entry.FullPath)
            .ToArray();
        var counterpart = GetZipCounterpartPane(pane);

        var menu = new ContextMenu
        {
            PlacementTarget = ZipMenuButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        var compressItem = new MenuItem
        {
            Header = selectedEntries.Count > 0
                ? $"선택 항목 ZIP으로 압축 ({selectedEntries.Count:N0}개)"
                : "선택 항목 ZIP으로 압축",
            Icon = AppIcons.Create("IconZip", 14),
            IsEnabled = !_zipOperationRunning && isRealFolder && selectedEntries.Count > 0
        };
        compressItem.Click += async (_, _) =>
            await RunZipCompressAsync(currentPath, selectedEntries.Select(entry => entry.FullPath).ToArray());
        menu.Items.Add(compressItem);

        menu.Items.Add(new Separator());

        var extractSubfolderItem = new MenuItem
        {
            Header = selectedZips.Length > 1
                ? $"폴더에 각각 압축 풀기 ({selectedZips.Length:N0}개)"
                : "폴더에 압축 풀기",
            Icon = AppIcons.Create("IconFolderOpen", 14),
            IsEnabled = !_zipOperationRunning && isRealFolder && selectedZips.Length > 0
        };
        extractSubfolderItem.Click += async (_, _) =>
            await RunZipExtractAsync(selectedZips, currentPath, createSubfolder: true);
        menu.Items.Add(extractSubfolderItem);

        var extractHereItem = new MenuItem
        {
            Header = "여기에 압축 풀기 (기존 파일 보존)",
            Icon = AppIcons.Create("IconFolder", 14),
            IsEnabled = !_zipOperationRunning && isRealFolder && selectedZips.Length > 0
        };
        extractHereItem.Click += async (_, _) =>
            await RunZipExtractAsync(selectedZips, currentPath, createSubfolder: false);
        menu.Items.Add(extractHereItem);

        if (counterpart is not null)
        {
            var extractOtherItem = new MenuItem
            {
                Header = $"반대쪽 패널(PANE {counterpart.Number})로 압축 풀기",
                Icon = AppIcons.Create("IconSendTo", 14),
                IsEnabled = !_zipOperationRunning && selectedZips.Length > 0
            };
            extractOtherItem.Click += async (_, _) =>
                await RunZipExtractAsync(selectedZips, counterpart.CurrentPath, createSubfolder: true);
            menu.Items.Add(extractOtherItem);
        }

        menu.IsOpen = true;
    }

    private async void PreviewExtractSubfolder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_previewArchivePath))
            return;
        var destDir = Path.GetDirectoryName(_previewArchivePath);
        if (!string.IsNullOrWhiteSpace(destDir))
            await RunZipExtractAsync([_previewArchivePath], destDir, createSubfolder: true);
    }

    private async void PreviewExtractHere_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_previewArchivePath))
            return;
        var destDir = Path.GetDirectoryName(_previewArchivePath);
        if (!string.IsNullOrWhiteSpace(destDir))
            await RunZipExtractAsync([_previewArchivePath], destDir, createSubfolder: false);
    }

    private async Task RunZipCompressAsync(string destinationDirectory, IReadOnlyList<string> sourcePaths)
    {
        if (_zipOperationRunning || sourcePaths.Count == 0)
            return;

        _zipOperationRunning = true;
        ZipMenuButton.IsEnabled = false;
        UpdateActivityText("ZIP 압축 중…");
        try
        {
            var destZip = ZipArchiveService.SuggestArchivePath(sourcePaths, destinationDirectory);
            var result = await ZipArchiveService.CompressAsync(sourcePaths, destZip);
            if (_closing)
                return;

            foreach (var pane in _panes)
                pane.RefreshLocations([destinationDirectory]);

            if (result.Succeeded)
            {
                var skippedSuffix = result.SkippedCount > 0 ? $" · 건너뜀 {result.SkippedCount:N0}개" : "";
                UpdateActivityText($"ZIP 압축 완료: {Path.GetFileName(result.OutputPath)} ({result.ProcessedCount:N0}개 파일{skippedSuffix})");
            }
            else
            {
                UpdateActivityText("ZIP 압축 실패");
                MessageBox.Show(this,
                    $"ZIP 압축 중 오류가 발생했습니다.\n\n{result.Error}",
                    "PaneDock ZIP 압축", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            _zipOperationRunning = false;
            if (!_closing)
                ZipMenuButton.IsEnabled = true;
        }
    }

    private async Task RunZipExtractAsync(
        IReadOnlyList<string> archivePaths, string destinationDirectory, bool createSubfolder)
    {
        if (_zipOperationRunning || archivePaths.Count == 0)
            return;

        _zipOperationRunning = true;
        ZipMenuButton.IsEnabled = false;
        UpdateActivityText("ZIP 압축 푸는 중…");
        try
        {
            var totalProcessed = 0;
            string? lastOutput = null;
            string? error = null;

            foreach (var archivePath in archivePaths)
            {
                var result = await ZipArchiveService.ExtractAsync(archivePath, destinationDirectory, createSubfolder);
                if (!result.Succeeded)
                {
                    error = result.Error;
                    break;
                }
                totalProcessed += result.ProcessedCount;
                lastOutput = result.OutputPath;
            }

            if (_closing)
                return;

            foreach (var pane in _panes)
                pane.RefreshLocations([destinationDirectory]);

            if (error is null)
            {
                var targetLabel = archivePaths.Count == 1 && lastOutput is not null
                    ? Path.GetFileName(Path.TrimEndingDirectorySeparator(lastOutput))
                    : $"{archivePaths.Count:N0}개 압축 파일";
                UpdateActivityText($"압축 풀기 완료: {targetLabel} ({totalProcessed:N0}개 항목)");
            }
            else
            {
                UpdateActivityText("압축 풀기 실패");
                MessageBox.Show(this,
                    $"ZIP 압축을 푸는 중 오류가 발생했습니다.\n\n{error}",
                    "PaneDock ZIP 압축 풀기", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            _zipOperationRunning = false;
            if (!_closing)
                ZipMenuButton.IsEnabled = true;
        }
    }
}
