using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App;

public partial class MainWindow
{
    private readonly DirectoryListingService _sharedTreeListing = new();
    private Task<string[]>? _sharedTreeDrives;
    private int _sharedTreeGeneration;
    private bool _sharedTreeShowsHidden;
    private bool _selectingSharedTreeNode;
    private double _sharedFolderTreeWidth = 230;

    private void FolderTreeClose_Click(object sender, RoutedEventArgs e) =>
        FolderTreeToggleButton.IsChecked = false;

    private void FolderTreeRefresh_Click(object sender, RoutedEventArgs e) =>
        RefreshSharedFolderTreeDrives();

    private void FolderTreeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_panes is null || FolderTreeColumn is null || FolderTreeSplitterColumn is null)
            return;

        var open = FolderTreeToggleButton.IsChecked == true;
        if (!open && FolderTreeColumn.ActualWidth >= 120)
            _sharedFolderTreeWidth = Math.Clamp(FolderTreeColumn.ActualWidth, 180, 460);

        FolderTreeColumn.Width = open ? new GridLength(_sharedFolderTreeWidth) : new GridLength(0);
        FolderTreeSplitterColumn.Width = open ? new GridLength(6) : new GridLength(0);
        FolderTreeSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SharedFolderTreeSurface.Visibility = open ? Visibility.Visible : Visibility.Collapsed;

        if (open)
        {
            _sharedTreeDrives = null;
            UpdateSharedFolderTreeHeader();
            _ = SyncSharedFolderTreeAsync();
        }
        ScheduleSessionSave();
    }

    private void FolderTreeSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (FolderTreeToggleButton.IsChecked == true && FolderTreeColumn.ActualWidth >= 120)
            _sharedFolderTreeWidth = Math.Clamp(FolderTreeColumn.ActualWidth, 180, 460);
        ScheduleSessionSave();
    }

    private double CaptureFolderTreeWidth() =>
        FolderTreeToggleButton.IsChecked == true && FolderTreeColumn.ActualWidth >= 120
            ? Math.Clamp(FolderTreeColumn.ActualWidth, 180, 460)
            : Math.Clamp(_sharedFolderTreeWidth, 180, 460);

    private void ToggleSharedFolderTreeFocus()
    {
        if (SharedFolderTreeSurface.Visibility == Visibility.Visible && !SharedFolderTree.IsKeyboardFocusWithin)
            SharedFolderTree.Focus();
        else
            (_activePane ?? _panes[0]).FocusFileList();
    }

    private void UpdateSharedFolderTreeHeader()
    {
        if (_panes is null || FolderTreePaneBadgeText is null || FolderTreePathText is null)
            return;

        var active = _activePane ?? _panes[0];
        FolderTreePaneBadgeText.Text = $"PANE {active.Number}";
        var pathDisplay = ExplorerLocations.IsThisPc(active.CurrentPath) ? "내 PC" : active.CurrentPath;
        FolderTreePathText.Text = pathDisplay;
        FolderTreePathText.ToolTip = pathDisplay;
    }

    private void RefreshSharedFolderTreeDrives()
    {
        _sharedTreeDrives = null;
        if (FolderTreeToggleButton.IsChecked == true)
        {
            SharedFolderTree.Items.Clear();
            _ = SyncSharedFolderTreeAsync();
        }
    }

    private async Task SyncSharedFolderTreeAsync()
    {
        var request = ++_sharedTreeGeneration;
        if (_panes is null || FolderTreeToggleButton.IsChecked != true)
            return;

        var active = _activePane ?? _panes[0];
        var currentPath = active.CurrentPath;
        if (string.IsNullOrWhiteSpace(currentPath))
            return;

        var thisPc = ExplorerLocations.IsThisPc(currentPath);
        var root = thisPc ? null : Path.GetPathRoot(currentPath);
        if (!thisPc && string.IsNullOrEmpty(root))
            return;

        var showHidden = active.CurrentShowHidden;
        if (_sharedTreeShowsHidden != showHidden)
        {
            _sharedTreeShowsHidden = showHidden;
            SharedFolderTree.Items.Clear();
        }

        if (SharedFolderTree.Items.Count == 0)
        {
            string[] drives;
            try
            {
                _sharedTreeDrives ??= Task.Run(() => DriveInfo.GetDrives().Select(drive => drive.Name).ToArray());
                drives = await _sharedTreeDrives;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                drives = [];
            }

            if (request != _sharedTreeGeneration || FolderTreeToggleButton.IsChecked != true)
                return;
            foreach (var drive in drives)
                SharedFolderTree.Items.Add(new SharedFolderNode(drive, drive, isDrive: true));
        }

        if (thisPc)
        {
            _selectingSharedTreeNode = true;
            try
            {
                if (SharedFolderTree.SelectedItem is SharedFolderNode selected)
                    selected.IsSelected = false;
            }
            finally
            {
                _selectingSharedTreeNode = false;
            }
            return;
        }

        var node = FindSharedFolder(SharedFolderTree.Items, root!);
        if (node is null)
        {
            node = new SharedFolderNode(root!, root!, isDrive: true);
            SharedFolderTree.Items.Add(node);
        }

        foreach (var part in currentPath[root!.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            node.IsExpanded = true;
            await LoadSharedTreeChildrenAsync(node);
            if (request != _sharedTreeGeneration || FolderTreeToggleButton.IsChecked != true)
                return;
            var child = FindSharedFolder(node.Items, Path.Combine(node.FolderPath, part));
            if (child is null)
                break;
            node = child;
        }

        _selectingSharedTreeNode = true;
        try
        {
            node.IsSelected = true;
        }
        finally
        {
            _selectingSharedTreeNode = false;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            if (request == _sharedTreeGeneration && FolderTreeToggleButton.IsChecked == true)
                node.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private static SharedFolderNode? FindSharedFolder(ItemCollection items, string path) =>
        items.OfType<SharedFolderNode>().FirstOrDefault(item => SameTreePath(item.FolderPath, path));

    private static bool SameTreePath(string left, string right)
    {
        if (ExplorerLocations.IsThisPc(left) || ExplorerLocations.IsThisPc(right))
            return ExplorerLocations.IsThisPc(left) && ExplorerLocations.IsThisPc(right);

        try
        {
            var leftRoot = Path.GetPathRoot(left);
            var rightRoot = Path.GetPathRoot(right);
            var leftNorm = string.Equals(left, leftRoot, StringComparison.OrdinalIgnoreCase)
                ? left : Path.TrimEndingDirectorySeparator(left);
            var rightNorm = string.Equals(right, rightRoot, StringComparison.OrdinalIgnoreCase)
                ? right : Path.TrimEndingDirectorySeparator(right);
            return string.Equals(leftNorm, rightNorm, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    private async void SharedFolderTree_Expanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is SharedFolderNode node)
            await LoadSharedTreeChildrenAsync(node);
    }

    private Task LoadSharedTreeChildrenAsync(SharedFolderNode node) =>
        node.LoadTask ??= PopulateSharedTreeChildrenAsync(node, node.Version, _sharedTreeShowsHidden);

    private async Task PopulateSharedTreeChildrenAsync(SharedFolderNode node, int version, bool showHidden)
    {
        DirectoryInfo[] folders;
        try
        {
            folders = await _sharedTreeListing.GetFoldersAsync(node.FolderPath, showHidden);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (version == node.Version)
            {
                node.Items.Clear();
                node.Items.Add(SharedTreeMessage("폴더를 읽을 수 없음", ex.Message));
                node.LoadTask = null;
            }
            return;
        }

        if (version != node.Version)
            return;

        var isNetwork = NetworkPathService.IsNetworkPath(node.FolderPath);
        var entries = await Task.Run(() =>
            folders.Select(folder => (
                Folder: folder,
                IsGitRepo: !isNetwork && GitStatusService.IsLocalRepositoryRoot(folder.FullName)
            )).ToArray());

        if (version != node.Version)
            return;

        node.Items.Clear();
        foreach (var entry in entries)
            node.Items.Add(new SharedFolderNode(
                entry.Folder.FullName,
                entry.Folder.Name,
                isDrive: false,
                isGitRepository: entry.IsGitRepo));
    }

    private void SharedFolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_selectingSharedTreeNode || e.NewValue is not SharedFolderNode node)
            return;

        var active = _activePane ?? _panes[0];
        if (!SameTreePath(node.FolderPath, active.CurrentPath))
            active.NavigateTo(node.FolderPath);
    }

    private void InvalidateSharedFolderTree(string[] paths)
    {
        if (SharedFolderTree is null)
            return;

        void Invalidate(ItemCollection items)
        {
            foreach (var node in items.OfType<SharedFolderNode>().ToArray())
            {
                if (!paths.Any(path => SameTreePath(path, node.FolderPath)))
                {
                    Invalidate(node.Items);
                    continue;
                }

                node.Version++;
                node.LoadTask = null;
                node.Items.Clear();
                node.Items.Add(SharedTreeMessage("불러오는 중…"));
                if (node.IsExpanded && FolderTreeToggleButton.IsChecked == true)
                    _ = LoadSharedTreeChildrenAsync(node);
            }
        }

        Invalidate(SharedFolderTree.Items);
        if (FolderTreeToggleButton.IsChecked == true)
            _ = SyncSharedFolderTreeAsync();
    }

    private void SharedFolderTree_DragOver(object sender, DragEventArgs e)
    {
        var active = _activePane ?? _panes[0];
        active.HandleExternalFolderDragOver(e, GetSharedTreeDropFolder(e));
    }

    private async void SharedFolderTree_Drop(object sender, DragEventArgs e)
    {
        var active = _activePane ?? _panes[0];
        await active.HandleExternalFolderDropAsync(e, GetSharedTreeDropFolder(e), SharedFolderTree);
    }

    private string? GetSharedTreeDropFolder(DragEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin)
        {
            for (var current = origin; current is not null; current = VisualTreeHelper.GetParent(current))
            {
                if (current is SharedFolderNode node)
                    return node.FolderPath;
            }
        }
        return (_activePane ?? _panes[0]).CurrentPath;
    }

    private static TreeViewItem SharedTreeMessage(string message, string? detail = null)
    {
        var item = new TreeViewItem
        {
            Header = message,
            IsEnabled = false,
            ToolTip = detail,
            FontSize = 11,
            Padding = new Thickness(2, 2, 2, 2)
        };
        item.SetResourceReference(ForegroundProperty, "TextSecondary");
        return item;
    }

    private sealed class SharedFolderNode : TreeViewItem
    {
        private static readonly Brush GitBadgeBackground = CreateFrozenBrush(0x1F, 0xF9, 0x73, 0x16);
        private static readonly Brush GitBadgeBorder = CreateFrozenBrush(0x66, 0xF9, 0x73, 0x16);

        private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        private readonly Image _icon;
        public string FolderPath { get; }
        public bool IsGitRepository { get; }
        public Task? LoadTask { get; set; }
        public int Version { get; set; }

        public SharedFolderNode(string path, string name, bool isDrive = false, bool isGitRepository = false)
        {
            FolderPath = path;
            IsGitRepository = isGitRepository;
            ToolTip = isGitRepository ? $"{path}\nGit 저장소" : path;

            _icon = AppIcons.Create(isDrive ? "IconPc" : "IconFolder", 14, new Thickness(0, 0, 6, 0));
            var label = new TextBlock
            {
                Text = name,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(_icon, 0);
            header.Children.Add(_icon);

            Grid.SetColumn(label, 1);
            header.Children.Add(label);

            if (isGitRepository)
            {
                var badge = new Border
                {
                    Background = GitBadgeBackground,
                    BorderBrush = GitBadgeBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(3, 1, 3, 1),
                    Margin = new Thickness(6, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Git 저장소",
                    Child = AppIcons.Create("IconGitBranch", 11)
                };
                Grid.SetColumn(badge, 2);
                header.Children.Add(badge);
            }

            Header = header;

            if (!isDrive)
            {
                Expanded += (_, e) =>
                {
                    if (ReferenceEquals(e.OriginalSource, this))
                        _icon.Source = AppIcons.Get("IconFolderOpen");
                };
                Collapsed += (_, e) =>
                {
                    if (ReferenceEquals(e.OriginalSource, this))
                        _icon.Source = AppIcons.Get("IconFolder");
                };
            }

            SetResourceReference(ForegroundProperty, "TextPrimary");
            Items.Add(SharedTreeMessage("불러오는 중…"));
        }
    }
}
