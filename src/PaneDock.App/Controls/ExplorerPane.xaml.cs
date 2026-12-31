using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

public partial class ExplorerPane : UserControl
{
    private readonly DirectoryListingService _listing = new();
    private readonly List<ExplorerTab> _tabs = [];
    private readonly ClosedTabHistory _closedTabs = new();
    private readonly DispatcherTimer _filterTimer;
    private readonly ExplorerNameNavigation _nameNavigation = new();
    private ExplorerTab? _displayedTab;
    private bool _disposed;
    private bool _changingTab;
    private bool _updatingFilterControls;
    private bool _applyingSnapshot;
    private int _tabCounter;
    private IReadOnlyList<string> _pinnedFolders = [];
    // Active OuterBorder (2+2) + NavBarGrid horizontal Margin (5+5) so active/inactive
    // border thickness toggles never shift the measured nav bar width.
    private const double NavBarHorizontalChrome = 14;
    private bool? _isNavBarCompact;

    public event EventHandler? Activated;
    public event EventHandler? GlobalSearchRequested;
    public event EventHandler? ContentSearchRequested;
    public event EventHandler? SessionChanged;
    public event EventHandler? FolderSelectionChanged;
    public event EventHandler? EntriesChanged;
    public event EventHandler? ToggleBookmarkRequested;
    public event Action<string>? ToggleFolderBookmarkRequested;
    public event EventHandler? OpenBookmarksRequested;
    public event Action<int>? OpenBookmarkSlotRequested;
    public event EventHandler? MirrorPathRequested;
    public event EventHandler? ToggleCompareRequested;
    public event EventHandler? TogglePreviewRequested;
    public event Action<ExplorerPane, int>? MoveTabRequested;
    public event EventHandler? ActiveLocationChanged;
    public event Action<string[]>? TreeInvalidationRequested;
    public event EventHandler? FocusNextAreaRequested;
    public string CurrentPath => SelectedTab?.Path ?? ExplorerLocations.ThisPc;
    public bool CurrentShowHidden => SelectedTab?.ShowHidden == true;
    public void FocusFileList() => ActiveFileControl.Focus();
    private void InvalidateTree(string[] paths) => TreeInvalidationRequested?.Invoke(paths);
    public IReadOnlyList<ExplorerEntry> CurrentEntries =>
        SelectedTab is { } tab ? tab.Items : [];

    // Analyze explicitly selected folders only. Scanning an entire drive
    // automatically when no item is selected would be costly and surprising.
    public IReadOnlyList<string> GetFoldersForAnalysis() =>
        ActiveSelectedItems.OfType<ExplorerEntry>()
            .Where(item => item.IsDirectory)
            .Select(item => item.FullPath).ToArray();

    public (int Files, int Folders) GetSelectionCounts()
    {
        var entries = ActiveSelectedItems.OfType<ExplorerEntry>().ToArray();
        return (entries.Count(item => !item.IsDirectory),
            entries.Count(item => item.IsDirectory));
    }

    public IReadOnlyList<string> GetSelectedFilesForBatchRename() =>
        ActiveSelectedItems.OfType<ExplorerEntry>()
            .Where(item => !item.IsDirectory && !item.IsDrive)
            .Select(item => item.FullPath).ToArray();

    public IReadOnlyList<ExplorerEntry> GetSelectedEntries() =>
        ActiveSelectedItems.OfType<ExplorerEntry>()
            .Where(item => !item.IsDrive).ToArray();

    public ExplorerEntry? GetPreviewTargetEntry() =>
        ActiveSelectedItems.Count >= 1 ? ActiveSelectedItem as ExplorerEntry : null;

    private bool IsThumbnailView => SelectedTab?.ThumbnailView == true;
    private ItemsControl ActiveFileControl => IsThumbnailView ? Thumbnails : Files;
    private System.Collections.IList ActiveSelectedItems => IsThumbnailView ? Thumbnails.SelectedItems : Files.SelectedItems;
    private object? ActiveSelectedItem
    {
        get => IsThumbnailView ? Thumbnails.SelectedItem : Files.SelectedItem;
        set { if (IsThumbnailView) Thumbnails.SelectedItem = value; else Files.SelectedItem = value; }
    }
    private ItemCollection ActiveItems => IsThumbnailView ? Thumbnails.Items : Files.Items;
    private bool IsFileListFocused => Files.IsKeyboardFocusWithin || Thumbnails.IsKeyboardFocusWithin;
    private void ClearActiveSelection() { if (IsThumbnailView) Thumbnails.UnselectAll(); else Files.UnselectAll(); }
    private void SelectAllActive() { if (IsThumbnailView) Thumbnails.SelectAll(); else Files.SelectAll(); }

    private static ExplorerEntry? FindEntryContainerItem(DependencyObject? origin) =>
        FindParent<DataGridRow>(origin)?.Item as ExplorerEntry
        ?? FindParent<ListBoxItem>(origin)?.DataContext as ExplorerEntry;

    public void NavigateTo(string path)
    {
        if (SelectedTab is { } tab)
            _ = NavigateOrOpenUnlockedTabAsync(tab, path, addHistory: true);
    }

    public void LoadSession(PaneSession saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        _filterTimer.Stop();
        _changingTab = true;
        try
        {
            _displayedTab = null;
            foreach (var existing in _tabs)
                existing.Dispose();
            _tabs.Clear();
            Tabs.Items.Clear();

            var paths = saved.TabPaths is { Count: > 0 } ? saved.TabPaths : [ExplorerLocations.ThisPc];
            for (var i = 0; i < paths.Count; i++)
                AddTab(paths[i], restoreFallback: true, saved.TabStates?.ElementAtOrDefault(i), activate: false);

            Tabs.SelectedIndex = Math.Clamp(saved.ActiveTabIndex, 0, Math.Max(0, _tabs.Count - 1));
        }
        finally
        {
            _changingTab = false;
        }

        if (SelectedTab is { } selected)
            ShowTab(selected);
        UpdateTabFavoriteIndicators();
    }

    public void OpenInNewTab(string path, bool activate = true) =>
        AddTab(path, activate: activate);

    public void SetPinnedFolders(IReadOnlyList<string> pinnedFolders)
    {
        _pinnedFolders = pinnedFolders;
        UpdateTabFavoriteIndicators();
    }

    public int Number { get; }

    public ExplorerPane(int number, PaneSession? saved = null)
    {
        InitializeComponent();
        Files.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!Files.IsKeyboardFocusWithin)
                _nameNavigation.Reset();
        };
        Files.PreviewMouseDown += (_, _) => _nameNavigation.Reset();
        Thumbnails.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!Thumbnails.IsKeyboardFocusWithin)
                _nameNavigation.Reset();
        };
        Thumbnails.PreviewMouseDown += (_, _) => _nameNavigation.Reset();
        Number = number;
        PaneTitle.Text = $"PANE {number}";
        _filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer.Stop();
            if (SelectedTab is { } selected)
            {
                selected.View.Refresh();
                UpdateStatus();
            }
        };
        _fileFeedbackTimer.Tick += (_, _) =>
        {
            _fileFeedbackTimer.Stop();
            _fileFeedback = null;
            if (!_disposed)
                UpdateStatus();
        };
        _gitStatusTimer.Tick += (_, _) =>
        {
            if (IsVisible && !_disposed)
                _ = RefreshGitStatusAsync();
        };
        _gitStatusTimer.Start();
        if (saved?.TabPaths is { Count: > 0 } paths)
        {
            for (var i = 0; i < paths.Count; i++)
                AddTab(paths[i], restoreFallback: true, saved?.TabStates?.ElementAtOrDefault(i));

            _changingTab = true;
            Tabs.SelectedIndex = Math.Clamp(saved?.ActiveTabIndex ?? 0, 0, _tabs.Count - 1);
            _changingTab = false;
            if (SelectedTab is { } selected)
                ShowTab(selected);
        }
        else
        {
            AddTab(ExplorerLocations.ThisPc);
        }
    }

    public PaneSession CaptureSession() => new()
    {
        TabPaths = _tabs.Select(tab => string.IsNullOrWhiteSpace(tab.Path)
            ? tab.RequestedPath : tab.Path).ToList(),
        ActiveTabIndex = Math.Max(0, Tabs.SelectedIndex),
        TabStates = _tabs.Select(CaptureTabState).ToList()
    };

    public void ReceiveTab(string path, TabViewState state) =>
        AddTab(path, restoreFallback: true, state);

    public (string Path, TabViewState State)? GetActiveTabTransfer()
    {
        if (SelectedTab is not { } tab)
            return null;
        return (string.IsNullOrEmpty(tab.Path) ? tab.RequestedPath : tab.Path, CaptureTabState(tab));
    }

    public void FinishTabMove()
    {
        if (SelectedTab is not { } tab)
            return;
        if (_tabs.Count > 1)
            CloseTab(tab, recordHistory: false);
        else
            _ = NavigateAsync(tab, ExplorerLocations.ThisPc, addHistory: true);
    }

    private static TabViewState CaptureTabState(ExplorerTab tab) => new()
    {
        FilterText = tab.FilterText,
        FilterVisible = tab.FilterVisible,
        ShowHidden = tab.ShowHidden,
        SortColumn = tab.SortColumn,
        SortDescending = tab.SortDescending,
        IsLocked = tab.IsLocked,
        GroupByDate = tab.GroupByDate,
        ThumbnailView = tab.ThumbnailView
    };

    public void SetActive(bool active)
    {
        IsActivePane = active;
        OuterBorder.BorderBrush = active
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("BorderBrush");
        OuterBorder.BorderThickness = active ? new Thickness(2) : new Thickness(1);

        // The built-in WPF selection colors are light even in our Dark theme.
        // Supply theme-aware colors to both the file grid and folder tree,
        // including the no-keyboard-focus selection visual states.
        var selectedBrush = (Brush)FindResource(active ? "SelectionBrush" : "InactiveSelectionBrush");
        var inactiveBrush = (Brush)FindResource("InactiveSelectionBrush");
        var foreground = (Brush)FindResource("TextPrimary");
        foreach (var control in new Control[] { Files, Thumbnails })
        {
            control.Resources[SystemColors.HighlightBrushKey] = selectedBrush;
            control.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = inactiveBrush;
            control.Resources[SystemColors.HighlightTextBrushKey] = foreground;
            control.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = foreground;
        }
    }

    public static readonly DependencyProperty IsActivePaneProperty =
        DependencyProperty.Register(nameof(IsActivePane), typeof(bool), typeof(ExplorerPane));

    public bool IsActivePane
    {
        get => (bool)GetValue(IsActivePaneProperty);
        private set => SetValue(IsActivePaneProperty, value);
    }

    public static readonly DependencyProperty CompareSnapshotProperty =
        DependencyProperty.Register(nameof(CompareSnapshot), typeof(FolderCompareSnapshot), typeof(ExplorerPane));

    public FolderCompareSnapshot? CompareSnapshot
    {
        get => (FolderCompareSnapshot?)GetValue(CompareSnapshotProperty);
        private set => SetValue(CompareSnapshotProperty, value);
    }

    public void SetCompareSnapshot(FolderCompareSnapshot? snapshot)
    {
        CompareSnapshot = snapshot;
        if (SelectedTab is { } tab)
        {
            tab.View.Refresh();
            UpdateStatus();
        }
    }

    private ExplorerTab? SelectedTab => (Tabs.SelectedItem as TabItem)?.Tag as ExplorerTab;

    private void AddTab(string path, bool restoreFallback = false,
        TabViewState? state = null, bool activate = true, int? insertIndex = null)
    {
        var tab = new ExplorerTab { RequestedPath = path };
        tab.View.Filter = value => value is ExplorerEntry entry
            && ExplorerItemFilter.IsVisible(entry, tab.FilterText, tab.ShowHidden)
            && IsCompareEntryVisible(entry);
        if (state is not null)
        {
            tab.FilterText = state.FilterText;
            tab.FilterVisible = state.FilterVisible;
            tab.ShowHidden = state.ShowHidden;
            tab.SortColumn = state.SortColumn ?? nameof(ExplorerEntry.Name);
            tab.SortDescending = state.SortDescending;
            tab.IsLocked = state.IsLocked;
            tab.GroupByDate = state.GroupByDate;
            tab.ThumbnailView = state.ThumbnailView;
        }
        ApplyTabSort(tab);
        var targetIndex = insertIndex.HasValue
            ? Math.Clamp(insertIndex.Value, 0, _tabs.Count)
            : _tabs.Count;
        _tabs.Insert(targetIndex, tab);
        var lockIcon = AppIcons.Create("IconLock", 12, new Thickness(0, 0, 3, 0));
        lockIcon.Visibility = Visibility.Collapsed;
        var star = AppIcons.Create("IconStarFilled", 12, new Thickness(0, 0, 4, 0));
        star.Visibility = Visibility.Collapsed;
        var label = new TextBlock { Text = $"탭 {++_tabCounter}", VerticalAlignment = VerticalAlignment.Center };
        var close = new Button
        {
            Content = "×",
            ToolTip = "탭 닫기 (Ctrl+W)",
            Tag = tab,
            Width = 18,
            Height = 18,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(7, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        };
        close.Click += CloseTab_Click;
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(lockIcon);
        header.Children.Add(star);
        header.Children.Add(label);
        header.Children.Add(close);
        tab.HeaderLock = lockIcon;
        tab.HeaderStar = star;
        tab.HeaderLabel = label;
        tab.HeaderCloseButton = close;
        _changingTab = true;
        var tabItem = new TabItem { Header = header, Tag = tab, AllowDrop = true };
        tab.TabItem = tabItem;
        tabItem.PreviewDragEnter += Tab_DragOver;
        tabItem.PreviewDragOver += Tab_DragOver;
        tabItem.PreviewDrop += Tab_Drop;
        tabItem.PreviewMouseLeftButtonDown += Tab_DragStartMouseDown;
        var context = new ContextMenu();
        var duplicate = new MenuItem { Header = "탭 복제", Icon = AppIcons.Create("IconDuplicate", 14) };
        duplicate.Click += (_, _) =>
            AddTab(string.IsNullOrEmpty(tab.Path) ? tab.RequestedPath : tab.Path,
                restoreFallback: true, CaptureTabState(tab));
        context.Items.Add(duplicate);
        var toggleLock = new MenuItem { Header = "탭 잠금", Icon = AppIcons.Create("IconLock", 14) };
        toggleLock.Click += (_, _) => ToggleTabLock(tab);
        context.Items.Add(toggleLock);
        var reopenClosed = new MenuItem
        {
            Header = "닫은 탭 다시 열기",
            Icon = AppIcons.Create("IconUndo", 14),
            InputGestureText = "Ctrl+Shift+T"
        };
        reopenClosed.Click += (_, _) => ReopenClosedTab();
        context.Items.Add(reopenClosed);
        var sendTo = new MenuItem { Header = "다른 패널로 이동", Icon = AppIcons.Create("IconSendTo", 14) };
        for (var i = 1; i <= 4; i++)
        {
            if (i == Number) continue;
            var target = i;
            var to = new MenuItem { Header = $"PANE {target}" };
            to.Click += (_, _) =>
            {
                Tabs.SelectedItem = tabItem;
                MoveTabRequested?.Invoke(this, target);
            };
            sendTo.Items.Add(to);
        }
        context.Items.Add(sendTo);
        context.Items.Add(new Separator());
        var toggleFavorite = new MenuItem { Header = "즐겨찾기에 추가", Icon = AppIcons.Create("IconStarOutline", 14) };
        toggleFavorite.Click += (_, _) =>
        {
            var effectivePath = string.IsNullOrEmpty(tab.Path) ? tab.RequestedPath : tab.Path;
            if (PinnedFolderService.CanPin(effectivePath))
                ToggleFolderBookmarkRequested?.Invoke(effectivePath);
        };
        context.Items.Add(toggleFavorite);
        var toggleDateGroup = new MenuItem
        {
            Header = "날짜별 그룹 보기 (폴더·파일 통합)",
            Icon = AppIcons.Create("IconCalendar", 14),
            IsCheckable = true
        };
        toggleDateGroup.Click += (_, _) => SetTabDateGrouping(tab, !tab.GroupByDate);
        context.Items.Add(toggleDateGroup);
        var toggleThumbnails = new MenuItem
        {
            Header = "썸네일(격자) 보기",
            Icon = AppIcons.Create("IconThumbnails", 14),
            IsCheckable = true
        };
        toggleThumbnails.Click += (_, _) => SetTabThumbnailView(tab, !tab.ThumbnailView);
        context.Items.Add(toggleThumbnails);
        var toggleHidden = new MenuItem
        {
            Header = "숨김 파일 표시 (Ctrl+H)",
            Icon = AppIcons.Create("IconHiddenFiles", 14),
            IsCheckable = true
        };
        toggleHidden.Click += (_, _) => SetTabShowHidden(tab, !tab.ShowHidden);
        context.Items.Add(toggleHidden);
        tabItem.ContextMenuOpening += (_, _) =>
        {
            toggleLock.Header = tab.IsLocked ? "탭 잠금 해제" : "탭 잠금";
            toggleLock.Icon = AppIcons.Create(tab.IsLocked ? "IconUnlock" : "IconLock", 14);
            reopenClosed.IsEnabled = _closedTabs.Count > 0;
            var effectivePath = string.IsNullOrEmpty(tab.Path) ? tab.RequestedPath : tab.Path;
            var canPin = PinnedFolderService.CanPin(effectivePath);
            var isPinned = canPin && PinnedFolderService.IsPinned(_pinnedFolders, effectivePath);
            toggleFavorite.IsEnabled = canPin;
            toggleFavorite.Header = isPinned ? "즐겨찾기에서 해제" : "즐겨찾기에 추가";
            toggleFavorite.Icon = AppIcons.Create(isPinned ? "IconStarFilled" : "IconStarOutline", 14);
            var isThisPc = ExplorerLocations.IsThisPc(effectivePath);
            toggleDateGroup.IsEnabled = !isThisPc;
            toggleDateGroup.IsChecked = !isThisPc && tab.GroupByDate;
            toggleThumbnails.IsChecked = tab.ThumbnailView;
            toggleHidden.IsChecked = tab.ShowHidden;
        };
        tabItem.ContextMenu = context;
        UpdateTabFavoriteIndicator(tab);
        Tabs.Items.Insert(targetIndex, tabItem);
        Tabs.SelectedIndex = targetIndex;
        _changingTab = false;
        ShowTab(tab);
        _ = NavigateAsync(tab, path, addHistory: true, restoreFallback: restoreFallback);
        if (activate)
            Activated?.Invoke(this, EventArgs.Empty);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: ExplorerTab tab })
            CloseTab(tab);
    }

    private void CloseTab(ExplorerTab tab, bool recordHistory = true)
    {
        if (tab.IsLocked && recordHistory)
        {
            ShowFileFeedback("잠긴 탭은 닫을 수 없습니다. 탭 우클릭에서 잠금을 해제하세요.");
            return;
        }
        if (_tabs.Count <= 1)
            return;
        var index = _tabs.IndexOf(tab);
        if (index < 0)
            return;

        if (recordHistory)
        {
            var effectivePath = string.IsNullOrWhiteSpace(tab.Path) ? tab.RequestedPath : tab.Path;
            _closedTabs.Push(effectivePath, CaptureTabState(tab), index);
        }

        _filterTimer.Stop();
        _changingTab = true;
        if (ReferenceEquals(_displayedTab, tab))
            _displayedTab = null;
        _tabs.RemoveAt(index);
        Tabs.Items.RemoveAt(index);
        Tabs.SelectedIndex = Math.Min(index, _tabs.Count - 1);
        _changingTab = false;
        tab.Dispose();
        if (SelectedTab is { } next)
            ShowTab(next);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ReopenClosedTab()
    {
        if (!_closedTabs.TryPop(out var closed) || closed is null)
        {
            ShowFileFeedback("복원할 닫힌 탭이 없습니다.");
            return;
        }

        AddTab(
            closed.Path,
            restoreFallback: true,
            closed.State,
            activate: true,
            insertIndex: closed.OriginalIndex);
    }

    private async Task NavigateAsync(
        ExplorerTab tab, string path, bool addHistory,
        int? historyIndex = null, bool restoreFallback = false)
    {
        if (_disposed || tab.IsDisposed)
            return;
        if (ReferenceEquals(SelectedTab, tab))
            _nameNavigation.Reset();
        tab.CancelCurrentLoad();
        var request = tab.Generation;
        var token = tab.Cancellation.Token;
        tab.IsLoading = true;
        tab.IsCheckingPath = true;
        tab.Error = null;
        if (ReferenceEquals(SelectedTab, tab))
            UpdateStatus();

        string fullPath;
        var available = true;
        try
        {
            fullPath = ExplorerLocations.IsThisPc(path) || string.Equals(path.Trim(), "내 PC", StringComparison.Ordinal)
                ? ExplorerLocations.ThisPc : Path.GetFullPath(path);
            if (!ExplorerLocations.IsThisPc(fullPath))
                available = await Task.Run(() => Directory.Exists(fullPath), token);
            if (!available && !NetworkPathService.ShouldWaitForReconnect(fullPath, available))
                throw new DirectoryNotFoundException($"폴더를 찾을 수 없습니다: {fullPath}");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            if (restoreFallback && tab.Generation == request)
            {
                await NavigateAsync(tab, ExplorerLocations.ThisPc, addHistory: true);
                return;
            }
            if (tab.Generation == request)
            {
                tab.Error = ex.Message;
                tab.IsLoading = false;
                tab.IsCheckingPath = false;
                if (ReferenceEquals(SelectedTab, tab))
                    UpdateStatus();
            }
            return;
        }

        if (tab.Generation != request)
            return;

        ConfigureWatcher(tab, fullPath);
        tab.IsCheckingPath = false;
        if (!string.IsNullOrEmpty(tab.Path) && !SamePath(tab.Path, fullPath))
        {
            // The filename filter applies to the folder in which it was typed;
            // navigating to Desktop/another folder should show its contents.
            tab.FilterText = "";
            tab.View.Refresh();
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
        // When a share becomes temporarily unavailable, keep the last
        // snapshot and selection. Never turn a disconnected tab into an
        // apparently empty folder (or replace its saved path with "내 PC").
        if (available || !SamePath(tab.Path, fullPath))
        {
            tab.Items.Clear();
            tab.SelectedEntries.Clear();
        }
        tab.Path = fullPath;
        tab.RequestedPath = fullPath;
        tab.HeaderLabel.Text = ExplorerLocations.IsThisPc(fullPath)
            ? "내 PC"
            : Path.GetFileName(Path.TrimEndingDirectorySeparator(fullPath)) is { Length: > 0 } name
                ? name : fullPath;
        UpdateTabFavoriteIndicator(tab);
        if (addHistory)
        {
            tab.History.RemoveRange(tab.HistoryIndex + 1, tab.History.Count - tab.HistoryIndex - 1);
            tab.History.Add(fullPath);
            tab.HistoryIndex = tab.History.Count - 1;
        }
        else if (historyIndex is not null)
        {
            tab.HistoryIndex = historyIndex.Value;
        }

        if (ReferenceEquals(SelectedTab, tab))
            ShowTab(tab);
        SessionChanged?.Invoke(this, EventArgs.Empty);

        if (!available)
        {
            tab.Error = "네트워크 폴더 연결 대기 중 · 연결이 복구되면 자동으로 다시 읽습니다 (F5: 즉시 재시도)";
            tab.IsLoading = false;
            if (ReferenceEquals(SelectedTab, tab))
                UpdateStatus();
            return;
        }

        var progress = new Progress<IReadOnlyList<ExplorerEntry>>(batch =>
        {
            if (tab.Generation != request)
                return;
            tab.Items.AddRange(batch);
            if (ReferenceEquals(SelectedTab, tab))
                UpdateStatus();
        });

        try
        {
            await _listing.EnumerateAsync(fullPath, progress, token);
        }
        catch (OperationCanceledException)
        {
            // 새 위치 탐색이 시작되면 이전 작업은 무시한다.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (tab.Generation == request)
                tab.Error = $"읽기 실패: {ex.Message}";
        }
        finally
        {
            if (tab.Generation == request)
            {
                tab.IsLoading = false;
                if (ReferenceEquals(SelectedTab, tab))
                {
                    UpdateStatus();
                    EntriesChanged?.Invoke(this, EventArgs.Empty);
                }
                if (tab.RefreshQueued)
                    RequestSnapshotRefresh(tab);
            }
        }
    }

    private void ShowTab(ExplorerTab tab)
    {
        if (!ReferenceEquals(tab, _displayedTab))
        {
            _nameNavigation.Reset();
            if (_displayedTab is not null)
            {
                var previousSelected = _displayedTab.ThumbnailView
                    ? Thumbnails.SelectedItems.OfType<ExplorerEntry>()
                    : Files.SelectedItems.OfType<ExplorerEntry>();
                _displayedTab.SelectedEntries.Clear();
                _displayedTab.SelectedEntries.AddRange(previousSelected);
            }
            _filterTimer.Stop();
            _displayedTab = tab;
            ApplyTabViewMode(tab, preserveSelection: false);
            foreach (var item in tab.SelectedEntries)
            {
                if (tab.View.Contains(item))
                    ActiveSelectedItems.Add(item);
            }
        }
        else if ((tab.ThumbnailView && Thumbnails.Visibility != Visibility.Visible)
                 || (!tab.ThumbnailView && Files.Visibility != Visibility.Visible))
        {
            ApplyTabViewMode(tab, preserveSelection: true);
        }
        // DataGrid can clear SortDescriptions when its ItemsSource is exchanged,
        // and navigating to/from This PC on the same tab changes grouping eligibility.
        ApplyTabSort(tab);

        _updatingFilterControls = true;
        Address.Text = ExplorerLocations.IsThisPc(tab.Path) ? "내 PC" : tab.Path;
        EndAddressEdit();
        RefreshBreadcrumb(tab.Path);
        FilterBox.Text = tab.FilterText;
        ShowHidden.IsChecked = tab.ShowHidden;
        ShowHiddenToggle.IsChecked = tab.ShowHidden;
        SetFilterVisible(tab.FilterVisible);
        var isThisPc = ExplorerLocations.IsThisPc(tab.Path);
        DateGroupToggle.IsEnabled = !isThisPc;
        DateGroupToggle.IsChecked = !isThisPc && tab.GroupByDate;
        DateGroupToggle.ToolTip = isThisPc
            ? "내 PC에서는 날짜별 그룹 보기를 사용할 수 없습니다."
            : "날짜별 그룹 보기 (폴더·파일 통합)";
        ThumbnailViewToggle.IsChecked = tab.ThumbnailView;
        _updatingFilterControls = false;
        UpdateColumnSortIndicators(tab);
        UpdateStatus();
        ActiveLocationChanged?.Invoke(this, EventArgs.Empty);
        _ = RefreshGitStatusAsync();
        EntriesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyTabViewMode(ExplorerTab tab, bool preserveSelection)
    {
        var preserved = preserveSelection
            ? (Files.Visibility == Visibility.Visible
                ? Files.SelectedItems.OfType<ExplorerEntry>().ToArray()
                : Thumbnails.SelectedItems.OfType<ExplorerEntry>().ToArray())
            : [];

        if (tab.ThumbnailView)
        {
            Files.Visibility = Visibility.Collapsed;
            Files.ItemsSource = null;
            Thumbnails.ItemsSource = tab.View;
            Thumbnails.Visibility = Visibility.Visible;
        }
        else
        {
            Thumbnails.Visibility = Visibility.Collapsed;
            Thumbnails.ItemsSource = null;
            Files.ItemsSource = tab.View;
            Files.Visibility = Visibility.Visible;
        }

        if (preserveSelection && preserved.Length > 0)
        {
            foreach (var item in preserved)
            {
                if (tab.View.Contains(item) && !ActiveSelectedItems.Contains(item))
                    ActiveSelectedItems.Add(item);
            }
        }
    }

    private void UpdateStatus()
    {
        if (SelectedTab is not { } tab)
            return;
        if (!string.IsNullOrWhiteSpace(tab.Error))
        {
            Status.Text = tab.Error;
            return;
        }
        if (_fileFeedback is not null)
        {
            Status.Text = _fileFeedback;
            return;
        }
        var count = ActiveItems.Count;
        var selected = ActiveSelectedItems.Count;
        var compareSuffix = CompareSnapshot is { } compare
            ? $" · 패널 {compare.CounterpartPaneNumber} 비교(차이 {compare.DifferenceCount:N0}개)"
            : "";
        Status.Text = $"{count:N0}개 표시 / 전체 {tab.Items.Count:N0}개"
            + (selected > 0 ? $" · {selected:N0}개 선택" : "")
            + (tab.GroupByDate && !ExplorerLocations.IsThisPc(tab.Path) ? " · 날짜별 보기" : "")
            + (tab.ThumbnailView ? " · 썸네일 보기" : "")
            + (tab.ShowHidden && !ExplorerLocations.IsThisPc(tab.Path) ? " · 숨김 표시" : "")
            + (tab.IsLoading ? " · 읽는 중…" : "")
            + compareSuffix
            + (tab.WatchError is not null ? " · 자동 감시 연결 대기 중 (F5로 갱신 가능)" : "");
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingTab || !ReferenceEquals(e.Source, Tabs) || SelectedTab is not { } tab)
            return;
        ShowTab(tab);
        Activated?.Invoke(this, EventArgs.Empty);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) =>
        AddTab(SelectedTab?.Path ?? ExplorerLocations.ThisPc);

    private void SetFilterVisible(bool visible)
    {
        FilterRow.Height = new GridLength(visible ? 30 : 0);
        FilterPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleFilter_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { } tab)
            return;
        tab.FilterVisible = !tab.FilterVisible;
        SetFilterVisible(tab.FilterVisible);
        if (tab.FilterVisible)
        {
            FilterBox.Focus();
            FilterBox.SelectAll();
        }
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingFilterControls || SelectedTab is not { } tab)
            return;
        tab.FilterText = FilterBox.Text;
        _filterTimer.Stop();
        _filterTimer.Start();
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowHidden_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingFilterControls || SelectedTab is not { } tab)
            return;
        SetTabShowHidden(tab, ShowHidden.IsChecked == true);
    }

    private void ShowHiddenToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingFilterControls || SelectedTab is not { } tab)
            return;
        SetTabShowHidden(tab, ShowHiddenToggle.IsChecked == true);
    }

    private void SetTabShowHidden(ExplorerTab tab, bool showHidden)
    {
        if (tab.ShowHidden == showHidden)
            return;

        tab.ShowHidden = showHidden;
        if (ReferenceEquals(SelectedTab, tab))
        {
            _updatingFilterControls = true;
            ShowHidden.IsChecked = showHidden;
            ShowHiddenToggle.IsChecked = showHidden;
            _updatingFilterControls = false;
            tab.View.Refresh();
            UpdateStatus();
            ActiveLocationChanged?.Invoke(this, EventArgs.Empty);
        }
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyGroupedVirtualizationMode(bool grouped) =>
        VirtualizingPanel.SetVirtualizationMode(
            Files,
            grouped ? VirtualizationMode.Standard : VirtualizationMode.Recycling);

    private void ApplyTabSort(ExplorerTab tab)
    {
        var effectiveGroupByDate = tab.GroupByDate && !ExplorerLocations.IsThisPc(tab.Path);
        if (ReferenceEquals(SelectedTab, tab))
            ApplyGroupedVirtualizationMode(effectiveGroupByDate);
        ExplorerItemSort.Apply(tab.View, tab.SortColumn, tab.SortDescending, effectiveGroupByDate);
    }

    private void UpdateColumnSortIndicators(ExplorerTab tab)
    {
        foreach (var column in Files.Columns)
            column.SortDirection = column.SortMemberPath == tab.SortColumn
                ? tab.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending
                : null;
    }

    private void DateGroupToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingFilterControls || SelectedTab is not { } tab)
            return;

        SetTabDateGrouping(tab, DateGroupToggle.IsChecked == true);
    }

    private void ThumbnailViewToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingFilterControls || SelectedTab is not { } tab)
            return;

        SetTabThumbnailView(tab, ThumbnailViewToggle.IsChecked == true);
    }

    private void SetTabThumbnailView(ExplorerTab tab, bool enabled)
    {
        if (tab.ThumbnailView == enabled)
            return;

        tab.ThumbnailView = enabled;
        if (ReferenceEquals(SelectedTab, tab))
        {
            _updatingFilterControls = true;
            ThumbnailViewToggle.IsChecked = enabled;
            _updatingFilterControls = false;
            ApplyTabViewMode(tab, preserveSelection: true);
            UpdateStatus();
            ActiveFileControl.Focus();
        }
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetTabDateGrouping(ExplorerTab tab, bool enabled)
    {
        if (ExplorerLocations.IsThisPc(tab.Path))
            enabled = false;

        if (tab.GroupByDate == enabled)
            return;

        tab.GroupByDate = enabled;
        if (enabled)
        {
            tab.PreviousSortColumn = tab.SortColumn;
            tab.PreviousSortDescending = tab.SortDescending;
            if (!string.Equals(tab.SortColumn, nameof(ExplorerEntry.ModifiedAt), StringComparison.Ordinal)
                && !string.Equals(tab.SortColumn, nameof(ExplorerEntry.CreatedAt), StringComparison.Ordinal))
            {
                tab.SortColumn = nameof(ExplorerEntry.ModifiedAt);
                tab.SortDescending = true;
            }
        }
        else if (tab.PreviousSortColumn is not null)
        {
            tab.SortColumn = tab.PreviousSortColumn;
            tab.SortDescending = tab.PreviousSortDescending;
            tab.PreviousSortColumn = null;
        }

        if (ReferenceEquals(SelectedTab, tab))
        {
            _updatingFilterControls = true;
            DateGroupToggle.IsChecked = enabled;
            _updatingFilterControls = false;
            ApplyTabSort(tab);
            UpdateColumnSortIndicators(tab);
            UpdateStatus();
        }
        else
        {
            ApplyTabSort(tab);
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Files_Sorting(object sender, DataGridSortingEventArgs e)
    {
        if (SelectedTab is not { } tab || string.IsNullOrWhiteSpace(e.Column.SortMemberPath))
            return;
        e.Handled = true;
        var property = e.Column.SortMemberPath;
        tab.SortDescending = tab.SortColumn == property && !tab.SortDescending;
        tab.SortColumn = property;
        ApplyTabSort(tab);
        UpdateColumnSortIndicators(tab);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleTabLock(ExplorerTab tab)
    {
        tab.IsLocked = !tab.IsLocked;
        UpdateTabFavoriteIndicator(tab);
        ShowFileFeedback(tab.IsLocked ? "탭이 잠겼습니다." : "탭 잠금이 해제되었습니다.");
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    private Task NavigateOrOpenUnlockedTabAsync(
        ExplorerTab tab, string path, bool addHistory, int? historyIndex = null)
    {
        if (tab.IsLocked && !string.IsNullOrEmpty(tab.Path) && !SamePath(tab.Path, path))
        {
            AddTab(path, activate: true);
            return Task.CompletedTask;
        }
        return NavigateAsync(tab, path, addHistory, historyIndex);
    }

    private void Drives_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is { } tab && !ExplorerLocations.IsThisPc(tab.Path))
            _ = NavigateOrOpenUnlockedTabAsync(tab, ExplorerLocations.ThisPc, addHistory: true);
    }

    private void Desktop_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is { } tab)
            _ = NavigateOrOpenUnlockedTabAsync(tab,
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                addHistory: true);
    }

    private void Downloads_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { } tab)
            return;

        var downloadsPath = KnownFolderResolver.GetDownloadsPath();
        if (!string.IsNullOrWhiteSpace(downloadsPath))
            _ = NavigateOrOpenUnlockedTabAsync(tab, downloadsPath, addHistory: true);
    }

    private void ExplorerPane_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged && _isNavBarCompact.HasValue)
            return;

        UpdateNavBarCompactState(e.NewSize.Width - NavBarHorizontalChrome);
    }

    private void UpdateNavBarCompactState(double availableWidth)
    {
        if (DrivesButtonLabel is null || DesktopButtonLabel is null || DownloadsButtonLabel is null)
            return;

        var compact = ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(availableWidth, _isNavBarCompact);
        if (_isNavBarCompact == compact)
            return;

        _isNavBarCompact = compact;
        var labelVisibility = compact ? Visibility.Collapsed : Visibility.Visible;
        var iconMargin = compact ? new Thickness(0) : new Thickness(0, 0, 4, 0);
        var buttonPadding = compact ? new Thickness(6, 0, 6, 0) : new Thickness(7, 0, 7, 0);

        DrivesButtonLabel.Visibility = labelVisibility;
        DrivesButtonIcon.Margin = iconMargin;
        DrivesButton.Padding = buttonPadding;

        DesktopButtonLabel.Visibility = labelVisibility;
        DesktopButtonIcon.Margin = iconMargin;
        DesktopButton.Padding = buttonPadding;

        DownloadsButtonLabel.Visibility = labelVisibility;
        DownloadsButtonIcon.Margin = iconMargin;
        DownloadsButton.Padding = buttonPadding;
    }

    private void Address_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EndAddressEdit();
            return;
        }
        if (e.Key != Key.Enter || SelectedTab is not { } tab)
            return;
        e.Handled = true;
        if (ExplorerAddressCommand.ParseShellCommand(Address.Text) != AddressShellCommand.None)
        {
            OpenAddressShell(tab, Address.Text);
            return;
        }
        _ = NavigateOrOpenUnlockedTabAsync(tab, Address.Text, addHistory: true);
    }

    private void OpenAddressShell(ExplorerTab tab, string commandText)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var workingDirectory = ExplorerAddressCommand.GetWorkingDirectory(tab.Path, profile);
        try
        {
            if (!Directory.Exists(workingDirectory))
                workingDirectory = profile;
            if (!ExplorerAddressCommand.TryBuildShellLaunch(commandText, workingDirectory, out var launch)
                || launch is null)
                return;

            var startInfo = new ProcessStartInfo
            {
                FileName = launch.FileName,
                WorkingDirectory = workingDirectory,
                UseShellExecute = true
            };
            if (launch.Arguments.Count > 0)
            {
                startInfo.Arguments = string.Join(' ',
                    launch.Arguments.Select(arg => arg.Contains(' ') ? $"\"{arg}\"" : arg));
            }

            Process.Start(startInfo);
            EndAddressEdit();
            Status.Text = $"{launch.DisplayName} 열기: {workingDirectory}";
        }
        catch (Exception ex) when (ex is Win32Exception or IOException
                                   or UnauthorizedAccessException or InvalidOperationException)
        {
            Status.Text = "터미널을 시작할 수 없습니다: " + ex.Message;
            MessageBox.Show(Window.GetWindow(this),
                "터미널을 시작할 수 없습니다.\n\n" + ex.Message,
                "PaneDock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BeginAddressEdit()
    {
        if (SelectedTab is not { } tab)
            return;
        Address.Text = ExplorerLocations.IsThisPc(tab.Path) ? "내 PC" : tab.Path;
        BreadcrumbSurface.Visibility = Visibility.Collapsed;
        Address.Visibility = Visibility.Visible;
        Address.Focus();
        Address.SelectAll();
    }

    private void EndAddressEdit()
    {
        Address.Visibility = Visibility.Collapsed;
        BreadcrumbSurface.Visibility = Visibility.Visible;
    }

    private void EditAddress_Click(object sender, RoutedEventArgs e) => BeginAddressEdit();

    private void Address_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Address.IsVisible)
            EndAddressEdit();
    }

    private void BreadcrumbSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 1
            && (e.OriginalSource is not DependencyObject origin || FindParent<Button>(origin) is null))
        {
            e.Handled = true;
            BeginAddressEdit();
        }
    }

    private void RefreshBreadcrumb(string path)
    {
        BreadcrumbItems.Children.Clear();
        if (string.IsNullOrWhiteSpace(path))
            return;

        var segments = ExplorerLocations.IsThisPc(path)
            ? [new BreadcrumbSegment("내 PC", ExplorerLocations.ThisPc)]
            : PathBreadcrumb.Build(path).ToArray();

        foreach (var segment in segments)
        {
            if (BreadcrumbItems.Children.Count > 0)
            {
                BreadcrumbItems.Children.Add(new TextBlock
                {
                    Text = "›", FontSize = 14, Margin = new Thickness(1, 0, 1, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextSecondary")
                });
            }

            var location = segment.FullPath;
            var button = new Button
            {
                // A TextBlock preserves literal underscores (Button.Content otherwise
                // interprets them as keyboard access-key markers).
                Content = new TextBlock
                {
                    Text = segment.Label, TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 160
                },
                Tag = location,
                ToolTip = location,
                MinHeight = 25, Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(button, segment.Label);
            button.Click += (_, _) =>
            {
                if (SelectedTab is { } selected && !SamePath(selected.Path, location))
                    _ = NavigateOrOpenUnlockedTabAsync(selected, location, addHistory: true);
                else
                    BeginAddressEdit();
            };
            BreadcrumbItems.Children.Add(button);
        }

        // Four-pane layouts are narrow: keep the last segments visible while
        // preserving access to ancestors by horizontal scroll.
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (SamePath(SelectedTab?.Path ?? "", path))
                BreadcrumbScroll.ScrollToRightEnd();
        }, DispatcherPriority.Loaded);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is { Path.Length: > 0 } tab)
        {
            if (ExplorerLocations.IsThisPc(tab.Path))
                _ = NavigateAsync(tab, tab.Path, addHistory: false);
            else
            {
                // Refresh atomically via a snapshot; do not clear the visible
                // list first if an SMB share disappears during enumeration.
                tab.RefreshTreeAfterSnapshot = true;
                RequestSnapshotRefresh(tab);
            }
            _ = RefreshGitStatusAsync(force: true);
        }
    }

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { } tab || ExplorerLocations.IsThisPc(tab.Path))
            return;
        var parent = Directory.GetParent(tab.Path);
        if (parent is not null)
            _ = NavigateOrOpenUnlockedTabAsync(tab, parent.FullName, addHistory: true);
        else
            _ = NavigateOrOpenUnlockedTabAsync(tab, ExplorerLocations.ThisPc, addHistory: true);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { HistoryIndex: > 0 } tab)
            return;
        var index = tab.HistoryIndex - 1;
        _ = NavigateOrOpenUnlockedTabAsync(tab, tab.History[index], addHistory: false, historyIndex: index);
    }

    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTab is not { } tab || tab.HistoryIndex >= tab.History.Count - 1)
            return;
        var index = tab.HistoryIndex + 1;
        _ = NavigateOrOpenUnlockedTabAsync(tab, tab.History[index], addHistory: false, historyIndex: index);
    }

    private void SelectSingleEntry(ExplorerEntry entry)
    {
        if (IsThumbnailView)
        {
            Thumbnails.UnselectAll();
            Thumbnails.SelectedItem = entry;
            return;
        }

        Files.UnselectAllCells();
        Files.UnselectAll();
        Files.SelectedItem = entry;
        Files.CurrentItem = entry;
        if (Files.Columns.Count > 0)
            Files.CurrentCell = new DataGridCellInfo(entry, Files.Columns[0]);
    }

    private void Files_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;
        if (e.OriginalSource is not DependencyObject source
            || FindEntryContainerItem(source) is not { } clickedEntry)
            return;

        if (ActiveSelectedItems.Count != 1 || !Equals(ActiveSelectedItem, clickedEntry))
            SelectSingleEntry(clickedEntry);

        OpenEntry(clickedEntry);
        e.Handled = true;
    }

    private void OpenSelectedEntry()
    {
        var entry = ActiveSelectedItem as ExplorerEntry
            ?? ActiveSelectedItems.OfType<ExplorerEntry>().FirstOrDefault();
        if (entry is null)
            return;
        OpenEntry(entry);
    }

    private void OpenEntry(ExplorerEntry entry)
    {
        if (SelectedTab is not { } tab)
            return;

        if (entry.IsDirectory)
        {
            _ = NavigateOrOpenUnlockedTabAsync(tab, entry.FullPath, addHistory: true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(entry.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show($"파일을 열 수 없습니다.\n\n{ex.Message}", "PaneDock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Files_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_changingTab && !_applyingSnapshot)
        {
            UpdateStatus();
            FolderSelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // Called from the containing Window's PreviewKeyDown, not from the
    // UserControl tunnel. A pane may be active even when the keyboard focus is
    // on a breadcrumb, toolbar button, or tab header.
    public bool TryHandleShortcut(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        // Let the address bar and filter keep the native text-editing
        // shortcuts (Backspace, Delete, Ctrl+A/C/X/V, cursor navigation).
        // Escape is the one exception: it returns to the file list.
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            _nameNavigation.Reset();
            if (Address.IsVisible)
            {
                EndAddressEdit();
                ActiveFileControl.Focus();
                return true;
            }
            else if (SelectedTab is { FilterVisible: true } active)
            {
                active.FilterVisible = false;
                SetFilterVisible(false);
                ActiveFileControl.Focus();
                SessionChanged?.Invoke(this, EventArgs.Empty);
                return true;
            }
            return false;
        }

        var source = e.OriginalSource as DependencyObject;
        var editingText = Address.IsKeyboardFocusWithin || FilterBox.IsKeyboardFocusWithin
            || (source is not null && FindParent<TextBoxBase>(source) is not null);
        var action = ExplorerKeyboardShortcuts.Resolve(key, modifiers,
            IsFileListFocused, editingText);
        var nameKey = key == Key.ImeProcessed ? e.ImeProcessedKey : key;
        if (action == ExplorerShortcutAction.None &&
            ExplorerNameNavigation.TryGetLetter(nameKey, modifiers,
                IsFileListFocused, editingText, out var letter))
        {
            if (IsThumbnailView)
                _nameNavigation.SelectNext(Thumbnails, letter, Environment.TickCount64);
            else
                _nameNavigation.SelectNext(Files, letter, Environment.TickCount64);
            return true;
        }
        // Pressing Shift itself between characters must not break the prefix.
        if (key is not (Key.LeftShift or Key.RightShift))
            _nameNavigation.Reset();
        if (action == ExplorerShortcutAction.None)
            return false;

        switch (action)
        {
            case ExplorerShortcutAction.Back:
                Back_Click(this, new RoutedEventArgs());
                break;
            case ExplorerShortcutAction.Forward:
                Forward_Click(this, new RoutedEventArgs());
                break;
            case ExplorerShortcutAction.Up:
                Up_Click(this, new RoutedEventArgs());
                break;
            case ExplorerShortcutAction.Refresh:
                Refresh_Click(this, new RoutedEventArgs());
                break;
            case ExplorerShortcutAction.EditAddress:
                BeginAddressEdit();
                break;
            case ExplorerShortcutAction.Filter:
                if (SelectedTab is { } tab)
                {
                    tab.FilterVisible = true;
                    SetFilterVisible(true);
                    FilterBox.Focus();
                    FilterBox.SelectAll();
                    SessionChanged?.Invoke(this, EventArgs.Empty);
                }
                break;
            case ExplorerShortcutAction.GlobalSearch:
                GlobalSearchRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ExplorerShortcutAction.ContentSearch:
                ContentSearchRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ExplorerShortcutAction.ToggleHiddenFiles:
                if (SelectedTab is { } hiddenTab)
                    SetTabShowHidden(hiddenTab, !hiddenTab.ShowHidden);
                break;
            case ExplorerShortcutAction.NewTab:
                AddTab(SelectedTab?.Path ?? ExplorerLocations.ThisPc);
                break;
            case ExplorerShortcutAction.CloseTab:
                if (SelectedTab is { } current)
                    CloseTab(current);
                break;
            case ExplorerShortcutAction.ReopenClosedTab:
                ReopenClosedTab();
                break;
            case ExplorerShortcutAction.NextTab:
                SelectAdjacentTab(1);
                break;
            case ExplorerShortcutAction.PreviousTab:
                SelectAdjacentTab(-1);
                break;
            case ExplorerShortcutAction.FocusNextArea:
                FocusNextAreaRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ExplorerShortcutAction.NewFolder:
                _ = RunFileCommandAsync(FileCommand.NewFolder);
                break;
            case ExplorerShortcutAction.NewFile:
                _ = RunFileCommandAsync(FileCommand.NewFile);
                break;
            case ExplorerShortcutAction.Paste:
                _ = RunFileCommandAsync(FileCommand.Paste);
                break;
            case ExplorerShortcutAction.SelectAll:
                SelectAllActive();
                break;
            case ExplorerShortcutAction.Open:
                OpenSelectedEntry();
                break;
            case ExplorerShortcutAction.Rename:
                _ = RunFileCommandAsync(FileCommand.Rename);
                break;
            case ExplorerShortcutAction.Cut:
                _ = RunFileCommandAsync(FileCommand.Cut);
                break;
            case ExplorerShortcutAction.Copy:
                _ = RunFileCommandAsync(FileCommand.Copy);
                break;
            case ExplorerShortcutAction.CopyPath:
                CopySelectedPathsToClipboard();
                break;
            case ExplorerShortcutAction.Delete:
                _ = RunFileCommandAsync(FileCommand.Delete);
                break;
            case ExplorerShortcutAction.DeletePermanently:
                _ = RunFileCommandAsync(FileCommand.DeletePermanently);
                break;
            case ExplorerShortcutAction.Properties:
                ShowSelectedProperties();
                break;
            case ExplorerShortcutAction.ContextMenu:
                ShowFileContextMenu();
                break;
            case ExplorerShortcutAction.ToggleBookmark:
                ToggleBookmarkRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ExplorerShortcutAction.OpenBookmarks:
                OpenBookmarksRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ExplorerShortcutAction.OpenBookmarkSlot:
                var slot = key is >= Key.NumPad1 and <= Key.NumPad9
                    ? key - Key.NumPad1 + 1
                    : key - Key.D1 + 1;
                OpenBookmarkSlotRequested?.Invoke(slot);
                break;
            case ExplorerShortcutAction.MirrorPathToOtherPane:
                MirrorPathRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ExplorerShortcutAction.ToggleFolderCompare:
                ToggleCompareRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ExplorerShortcutAction.TogglePreview:
                TogglePreviewRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
        return true;
    }

    private void SelectAdjacentTab(int direction)
    {
        if (Tabs.Items.Count < 2)
            return;
        Tabs.SelectedIndex = (Tabs.SelectedIndex + direction + Tabs.Items.Count) % Tabs.Items.Count;
        ActiveFileControl.Focus();
    }

    private void ShowSelectedProperties()
    {
        if (ActiveSelectedItems.Count != 1 || ActiveSelectedItem is not ExplorerEntry selected)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(selected.FullPath)
            {
                UseShellExecute = true,
                Verb = "properties"
            });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException
                                   or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this), "속성을 열 수 없습니다.\n\n" + ex.Message,
                "PaneDock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T found)
                return found;
            child = child is Visual ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);
        }
        return null;
    }

    private void Activate_OnFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!IsActivePane)
            Activated?.Invoke(this, EventArgs.Empty);
    }

    private bool IsCompareEntryVisible(ExplorerEntry entry)
    {
        if (CompareSnapshot is not { DifferencesOnly: true } compare || entry.IsDrive)
            return true;
        return compare.Entries.ContainsKey(entry.Name);
    }

    private void Activate_OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsActivePane)
            Activated?.Invoke(this, EventArgs.Empty);
        if (!IsKeyboardFocusWithin)
            Focus();
    }

    private void UpdateTabFavoriteIndicators()
    {
        foreach (var tab in _tabs)
            UpdateTabFavoriteIndicator(tab);
    }

    private void UpdateTabFavoriteIndicator(ExplorerTab tab)
    {
        var effectivePath = string.IsNullOrEmpty(tab.Path) ? tab.RequestedPath : tab.Path;
        var isPinned = PinnedFolderService.IsPinned(_pinnedFolders, effectivePath);
        tab.HeaderLock.Visibility = tab.IsLocked ? Visibility.Visible : Visibility.Collapsed;
        tab.HeaderCloseButton.Visibility = tab.IsLocked ? Visibility.Collapsed : Visibility.Visible;
        tab.HeaderStar.Visibility = isPinned ? Visibility.Visible : Visibility.Collapsed;

        var baseTip = ExplorerLocations.IsThisPc(effectivePath)
            ? "내 PC"
            : isPinned
                ? $"{effectivePath}\n★ 즐겨찾기 폴더"
                : effectivePath;
        tab.TabItem.ToolTip = tab.IsLocked
            ? baseTip + "\n🔒 잠긴 탭 (닫기 방지 · 이동 시 새 탭으로 열림)"
            : baseTip;
    }

    private sealed class ExplorerTab
    {
        public string Path { get; set; } = "";
        public string RequestedPath { get; set; } = ExplorerLocations.ThisPc;
        public BatchObservableCollection<ExplorerEntry> Items { get; } = [];
        public ICollectionView View { get; }
        public List<ExplorerEntry> SelectedEntries { get; } = [];
        public Image HeaderLock { get; set; } = null!;
        public Image HeaderStar { get; set; } = null!;
        public TextBlock HeaderLabel { get; set; } = null!;
        public Button HeaderCloseButton { get; set; } = null!;
        public TabItem TabItem { get; set; } = null!;
        public string FilterText { get; set; } = "";
        public bool FilterVisible { get; set; }
        public bool ShowHidden { get; set; }
        public string SortColumn { get; set; } = nameof(ExplorerEntry.Name);
        public bool SortDescending { get; set; }
        public bool IsLocked { get; set; }
        public bool GroupByDate { get; set; }
        public bool ThumbnailView { get; set; }
        public string? PreviousSortColumn { get; set; }
        public bool PreviousSortDescending { get; set; }
        public bool IsLoading { get; set; }
        public bool IsCheckingPath { get; set; }
        public string? Error { get; set; }
        public List<string> History { get; } = [];
        public int HistoryIndex { get; set; } = -1;
        public int Generation { get; private set; }
        public CancellationTokenSource Cancellation { get; private set; } = new();
        public DirectoryChangeMonitor? Watcher { get; set; }
        public string? WatchError { get; set; }
        public bool RefreshRunning { get; set; }
        public bool RefreshQueued { get; set; }
        public bool RefreshTreeAfterSnapshot { get; set; }
        public bool IsDisposed { get; private set; }

        public ExplorerTab()
        {
            View = CollectionViewSource.GetDefaultView(Items);
            View.Filter = value => value is ExplorerEntry entry &&
                ExplorerItemFilter.IsVisible(entry, FilterText, ShowHidden);
        }

        public void CancelCurrentLoad()
        {
            Cancellation.Cancel();
            Cancellation.Dispose();
            Cancellation = new CancellationTokenSource();
            Generation++;
        }

        public void Dispose()
        {
            if (IsDisposed)
                return;
            IsDisposed = true;
            Watcher?.Dispose();
            Watcher = null;
            Cancellation.Cancel();
            Cancellation.Dispose();
            Generation++;
        }
    }
}
