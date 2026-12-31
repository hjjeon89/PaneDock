using System.ComponentModel;
using System.IO;
using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

public partial class ExplorerPane
{
    private const string TabDragFormat = "PaneDock.InternalTabDrag";
    private static (ExplorerPane Source, TabItem Item)? _activeTabDrag;
    private Point? _tabDragStart;
    private TabItem? _tabDragItem;
    private Point? _dragStart;
    private MouseButton? _dragStartButton;
    private ExplorerEntry? _dragStartItem;
    private ExplorerEntry[]? _dragStartSelection;
    private ExplorerEntry? _leftClickTargetEntry;
    private bool _leftClickStartedDrag;
    private bool _suppressNextContextMenu;
    private bool _isRightButtonDrop;

    private void Files_DragSourceMouseDown(object sender, MouseButtonEventArgs e)
        => BeginFileDragTracking(e, MouseButton.Left);

    private void BeginFileDragTracking(MouseButtonEventArgs e, MouseButton button)
    {
        ClearFileDragTracking();
        if (e.ChangedButton != button || e.OriginalSource is not DependencyObject origin)
            return;

        if (FindEntryContainerItem(origin) is { } entry)
        {
            if (button == MouseButton.Left && Keyboard.Modifiers == ModifierKeys.None)
            {
                _leftClickTargetEntry = entry;
                _leftClickStartedDrag = false;
                if (SelectedTab?.GroupByDate == true && !ActiveSelectedItems.Contains(entry))
                {
                    if (!IsThumbnailView)
                        Files.UnselectAllCells();
                    ClearActiveSelection();
                }
            }

            if (!entry.IsDrive && !ExplorerLocations.IsThisPc(entry.FullPath))
            {
                _dragStart = e.GetPosition(ActiveFileControl);
                _dragStartButton = button;
                _dragStartItem = entry;
                // Capture before DataGrid processes MouseDown: clicking one of
                // several selected rows can collapse the selection to that row.
                // Ctrl/Shift clicks should retain their usual selection behavior.
                var captureSelection = button == MouseButton.Right
                    ? ActiveSelectedItems.Contains(entry)
                    : Keyboard.Modifiers == ModifierKeys.None && ActiveSelectedItems.Contains(entry);
                if (captureSelection)
                    _dragStartSelection = ActiveSelectedItems.OfType<ExplorerEntry>().ToArray();
            }
        }
    }

    private void ClearFileDragTracking()
    {
        _dragStart = null;
        _dragStartButton = null;
        _dragStartItem = null;
        _dragStartSelection = null;
        _leftClickTargetEntry = null;
        _leftClickStartedDrag = false;
    }

    private void Files_DragSourceMouseUp(object sender, MouseButtonEventArgs e)
    {
        var clicked = _leftClickTargetEntry;
        var didDrag = _leftClickStartedDrag;
        ClearFileDragTracking();

        if (e.ChangedButton == MouseButton.Left && !didDrag && clicked is not null
            && Keyboard.Modifiers == ModifierKeys.None)
        {
            var target = (e.OriginalSource is DependencyObject upSource
                ? FindEntryContainerItem(upSource) : null) ?? clicked;
            if (ActiveItems.Contains(target)
                && (ActiveSelectedItems.Count != 1 || !Equals(ActiveSelectedItem, target)))
            {
                SelectSingleEntry(target);
            }
        }
    }

    private void Files_DragSourceMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || _dragStartItem is not { } entry || _dragStartButton is not { } button)
            return;
        var isPressed = button == MouseButton.Left
            ? e.LeftButton == MouseButtonState.Pressed
            : e.RightButton == MouseButtonState.Pressed;
        if (!isPressed)
        {
            ClearFileDragTracking();
            return;
        }

        var position = e.GetPosition(ActiveFileControl);
        if (Math.Abs(position.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var selected = _dragStartSelection is { Length: > 1 } snapshot
            ? snapshot : ActiveSelectedItems.OfType<ExplorerEntry>().ToArray();
        var paths = FileDropCopyPolicy.GetDraggedPaths(selected, entry);
        ClearFileDragTracking();
        if (paths.Length == 0)
            return;

        // Restore multi-selection visually if DataGrid collapsed it between
        // preview MouseDown and the drag threshold.
        if (selected.Length > 1)
        {
            foreach (var item in selected)
            {
                if (ActiveItems.Contains(item) && !ActiveSelectedItems.Contains(item))
                    ActiveSelectedItems.Add(item);
            }
        }
        var sourceControl = ActiveFileControl;
        var sourceFolder = SelectedTab?.Path;

        if (button == MouseButton.Left)
        {
            _leftClickStartedDrag = true;
            if (sourceControl.IsMouseCaptured)
                sourceControl.ReleaseMouseCapture();

            var files = new StringCollection();
            files.AddRange(paths);
            var data = new DataObject();
            data.SetFileDropList(files);
            // Always advertise Copy, never Move. Shift-key dragging must not delete sources.
            using var preferredEffect = new MemoryStream(BitConverter.GetBytes(ShellFileOperation.DropEffectCopy));
            data.SetData(ShellFileOperation.PreferredDropEffectFormat, preferredEffect, autoConvert: false);
            try
            {
                e.Handled = true;
                DragDrop.DoDragDrop(sourceControl, data, DragDropEffects.Copy);
            }
            catch (Exception ex) when (ShellFileOperation.IsUserCancellation(ex))
            {
                // Esc or cancellation of a Windows drag is not an error.
            }
            catch (Exception ex) when (ex is ExternalException or IOException
                                        or ArgumentException or InvalidOperationException)
            {
                Status.Text = "드래그 시작 실패: " + ex.Message;
            }
            return;
        }

        _suppressNextContextMenu = true;
        var ownerHwnd = Window.GetWindow(this) is { } owner
            ? new WindowInteropHelper(owner).Handle : 0;
        QueryContinueDragEventHandler? queryContinue = null;
        try
        {
            e.Handled = true;
            var shellResult = ShellDragDropService.RunRightClickDrag(ownerHwnd, sourceFolder, paths);
            if (shellResult.Supported)
            {
                if (shellResult.Moved
                    && !string.IsNullOrWhiteSpace(sourceFolder)
                    && !ExplorerLocations.IsThisPc(sourceFolder))
                {
                    FileLocationsChanged?.Invoke([sourceFolder]);
                }
            }
            else
            {
                if (sourceControl.IsMouseCaptured)
                    sourceControl.ReleaseMouseCapture();

                // Fallback when items span multiple Shell parent folders (e.g. search/virtual).
                var files = new StringCollection();
                files.AddRange(paths);
                var data = new DataObject();
                data.SetFileDropList(files);
                queryContinue = (_, args) =>
                {
                    if (args.EscapePressed || (args.KeyStates & DragDropKeyStates.LeftMouseButton) != 0)
                        args.Action = DragAction.Cancel;
                    else if ((args.KeyStates & DragDropKeyStates.RightMouseButton) == 0)
                        args.Action = DragAction.Drop;
                    else
                        args.Action = DragAction.Continue;
                    args.Handled = true;
                };
                sourceControl.QueryContinueDrag += queryContinue;
                var resultEffect = DragDrop.DoDragDrop(
                    sourceControl, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
                if ((resultEffect.HasFlag(DragDropEffects.Move) || ShellFileOperation.DidPerformedDropEffectMove(data))
                    && !string.IsNullOrWhiteSpace(sourceFolder)
                    && !ExplorerLocations.IsThisPc(sourceFolder))
                {
                    FileLocationsChanged?.Invoke([sourceFolder]);
                }
            }
        }
        catch (Exception ex) when (ShellFileOperation.IsUserCancellation(ex))
        {
            // Esc or cancellation of a Windows drag is not an error.
        }
        catch (Exception ex) when (ex is ExternalException or IOException
                                    or ArgumentException or InvalidOperationException)
        {
            Status.Text = "드래그 시작 실패: " + ex.Message;
        }
        finally
        {
            if (queryContinue is not null)
                sourceControl.QueryContinueDrag -= queryContinue;
            Dispatcher.BeginInvoke(() => _suppressNextContextMenu = false, DispatcherPriority.Background);
        }
    }

    private void Tab_DragStartMouseDown(object sender, MouseButtonEventArgs e)
    {
        ClearPendingTabDrag();
        if (sender is not TabItem tabItem || e.ChangedButton != MouseButton.Left)
            return;
        // Clicking the tab's X button must close it, never start dragging.
        if (e.OriginalSource is DependencyObject origin
            && FindParent<Button>(origin) is not null)
            return;
        _tabDragStart = e.GetPosition(Tabs);
        _tabDragItem = tabItem;
    }

    internal void ClearPendingTabDrag()
    {
        _tabDragStart = null;
        _tabDragItem = null;
    }

    // MainWindow monitors preview movement across all panes. A fast vertical
    // movement can leave the small tab header before the first MouseMove.
    internal void TryStartPendingTabDrag(MouseEventArgs e)
    {
        if (_tabDragStart is not { } start || _tabDragItem is not { } item)
            return;
        if (_disposed || !IsVisible || !Tabs.Items.Contains(item)
            || e.LeftButton != MouseButtonState.Pressed)
        {
            ClearPendingTabDrag();
            return;
        }
        var point = e.GetPosition(Tabs);
        if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        ClearPendingTabDrag();
        var data = new DataObject();
        data.SetData(TabDragFormat, "PaneDockTab");
        _activeTabDrag = (this, item);
        try
        {
            e.Handled = true;
            DragDrop.DoDragDrop(item, data, DragDropEffects.Move);
        }
        catch (Exception ex) when (ShellFileOperation.IsUserCancellation(ex))
        {
            // Dropping a dragged tab nowhere, or canceling it, is harmless.
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            Status.Text = "탭 이동을 시작할 수 없습니다: " + ex.Message;
        }
        finally { _activeTabDrag = null; }
    }

    private static bool IsInternalTabDrag(DragEventArgs e) =>
        _activeTabDrag is not null && e.Data.GetDataPresent(TabDragFormat);

    private void ShowTabTransferEffect(DragEventArgs e, TabItem? target)
    {
        e.Handled = true;
        var valid = _activeTabDrag is { } source
            && (e.AllowedEffects & DragDropEffects.Move) != 0
            // Moving within the same pane requires another tab header.
            // Dropping on the source tab or blank pane area does nothing.
            && (!ReferenceEquals(source.Source, this)
                || target is not null && !ReferenceEquals(source.Item, target));
        e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;
    }

    private void DropInternalTab(DragEventArgs e, TabItem? target)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (_activeTabDrag is not { } drag || !IsInternalTabDrag(e))
            return;
        if (ReferenceEquals(drag.Source, this))
        {
            if (target is null || ReferenceEquals(target, drag.Item))
                return;
            var from = Tabs.Items.IndexOf(drag.Item);
            var to = Tabs.Items.IndexOf(target);
            if (from < 0 || to < 0) return;
            _changingTab = true;
            try
            {
                var moving = Tabs.Items[from];
                Tabs.Items.RemoveAt(from);
                Tabs.Items.Insert(to, moving);
                TabReorderService.Move(_tabs, from, to);
                Tabs.SelectedItem = moving;
            }
            finally { _changingTab = false; }
            if (SelectedTab is { } selected)
                ShowTab(selected);
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            // Reuse the existing source->destination transfer protocol. It
            // preserves the active tab's path, filter and sort state.
            drag.Source.Tabs.SelectedItem = drag.Item;
            drag.Source.MoveTabRequested?.Invoke(drag.Source, Number);
        }
        e.Effects = DragDropEffects.Move;
    }

    private static string[]? GetDropPaths(DragEventArgs e)
    {
        try
        {
            return e.Data.GetDataPresent(DataFormats.FileDrop)
                ? e.Data.GetData(DataFormats.FileDrop) as string[]
                : null;
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException)
        {
            return null;
        }
    }

    private string? GetDataGridDropFolder(DragEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin
            && FindEntryContainerItem(origin) is { IsDirectory: true } directory)
            return directory.FullPath;
        return SelectedTab?.Path;
    }

    private static string? GetTabDropFolder(TabItem tabItem) =>
        tabItem.Tag is ExplorerTab tab
            ? string.IsNullOrEmpty(tab.Path) ? tab.RequestedPath : tab.Path
            : null;

    private void Files_DragOver(object sender, DragEventArgs e)
    {
        if (IsInternalTabDrag(e))
            ShowTabTransferEffect(e, null);
        else
            ShowFileDropEffect(e, GetDataGridDropFolder(e));
    }

    private void Pane_DragOver(object sender, DragEventArgs e)
    {
        if (IsInternalTabDrag(e))
            ShowTabTransferEffect(e, null);
        else
            ShowFileDropEffect(e, SelectedTab?.Path);
    }

    internal void HandleExternalFolderDragOver(DragEventArgs e, string? targetFolder)
    {
        if (IsInternalTabDrag(e))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        ShowFileDropEffect(e, targetFolder);
    }

    internal Task HandleExternalFolderDropAsync(DragEventArgs e, string? targetFolder, UIElement placementTarget)
    {
        if (IsInternalTabDrag(e))
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            return Task.CompletedTask;
        }
        return HandleFileDropAsync(e, targetFolder, placementTarget);
    }

    private void Tab_DragOver(object sender, DragEventArgs e)
    {
        if (IsInternalTabDrag(e))
            ShowTabTransferEffect(e, sender as TabItem);
        else
            ShowFileDropEffect(e, sender is TabItem tab ? GetTabDropFolder(tab) : null);
    }

    private void ShowFileDropEffect(DragEventArgs e, string? folder)
    {
        e.Handled = true;
        var isRightDrag = (e.KeyStates & DragDropKeyStates.RightMouseButton) != 0;
        _isRightButtonDrop = isRightDrag;
        if (_fileOperationRunning)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        var paths = GetDropPaths(e);
        if (!isRightDrag)
        {
            var canCopyOnly = (e.AllowedEffects & DragDropEffects.Copy) == DragDropEffects.Copy
                && FileDropCopyPolicy.GetRejectionReason(paths, folder, verifyExists: false) is null;
            e.Effects = canCopyOnly ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }

        var canCopy = (e.AllowedEffects & DragDropEffects.Copy) != 0
            && FileDropCopyPolicy.GetRejectionReason(paths, folder, verifyExists: false) is null;
        var canMove = (e.AllowedEffects & DragDropEffects.Move) != 0
            && FileDropCopyPolicy.GetMoveRejectionReason(paths, folder, verifyExists: false) is null;
        var canLink = (e.AllowedEffects & DragDropEffects.Link) != 0
            && FileDropCopyPolicy.GetShortcutRejectionReason(paths, folder, verifyExists: false) is null;
        e.Effects = canCopy ? DragDropEffects.Copy
            : canLink ? DragDropEffects.Link
            : canMove ? DragDropEffects.Move
            : DragDropEffects.None;
    }

    private async void Files_Drop(object sender, DragEventArgs e)
    {
        if (IsInternalTabDrag(e))
            DropInternalTab(e, null);
        else
            await HandleFileDropAsync(e, GetDataGridDropFolder(e));
    }

    private async void Pane_Drop(object sender, DragEventArgs e)
    {
        if (IsInternalTabDrag(e))
            DropInternalTab(e, null);
        else
            await HandleFileDropAsync(e, SelectedTab?.Path);
    }

    private async void Tab_Drop(object sender, DragEventArgs e)
    {
        if (IsInternalTabDrag(e))
            DropInternalTab(e, sender as TabItem);
        else
            await HandleFileDropAsync(e, sender is TabItem tab ? GetTabDropFolder(tab) : null);
    }

    private async Task HandleFileDropAsync(DragEventArgs e, string? target, UIElement? placementTarget = null)
    {
        var isRightDrag = _isRightButtonDrop || (e.KeyStates & DragDropKeyStates.RightMouseButton) != 0;
        _isRightButtonDrop = false;
        if (!isRightDrag)
        {
            await CopyDroppedItemsAsync(e, target);
            return;
        }

        // Extract drop payload and cursor position synchronously before returning
        // from Drop, because the COM IDataObject becomes invalid afterwards.
        var sources = GetDropPaths(e);
        var allowed = e.AllowedEffects;
        var anchor = placementTarget ?? this;
        var dropPos = e.GetPosition(anchor);
        e.Handled = true;
        e.Effects = DragDropEffects.None;

        if (_fileOperationRunning || sources is null || sources.Length == 0
            || string.IsNullOrWhiteSpace(target) || ExplorerLocations.IsThisPc(target))
            return;

        var canCopy = (allowed & DragDropEffects.Copy) != 0
            && FileDropCopyPolicy.GetRejectionReason(sources, target, verifyExists: false) is null;
        var canMove = (allowed & DragDropEffects.Move) != 0
            && FileDropCopyPolicy.GetMoveRejectionReason(sources, target, verifyExists: false) is null;
        var canLink = (allowed & DragDropEffects.Link) != 0
            && FileDropCopyPolicy.GetShortcutRejectionReason(sources, target, verifyExists: false) is null;

        if (!canCopy && !canMove && !canLink)
        {
            Status.Text = FileDropCopyPolicy.GetRejectionReason(sources, target, verifyExists: false)
                ?? "이 위치에 드롭할 수 없습니다.";
            return;
        }

        _ = Dispatcher.BeginInvoke(
            () => ShowRightDropContextMenu(sources, target, canCopy, canMove, canLink, dropPos, anchor),
            DispatcherPriority.Input);
    }

    private void ShowRightDropContextMenu(
        string[] sources, string target, bool canCopy, bool canMove, bool canLink, Point dropPos, UIElement placementTarget)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = placementTarget,
            Placement = PlacementMode.RelativePoint,
            HorizontalOffset = dropPos.X,
            VerticalOffset = dropPos.Y
        };

        var copyItem = new MenuItem
        {
            Header = "여기에 복사",
            IsEnabled = canCopy,
            FontWeight = canCopy ? FontWeights.SemiBold : FontWeights.Normal
        };
        copyItem.Click += async (_, _) => await TransferDroppedItemsAsync(sources, target, FileCommand.Copy);

        var moveItem = new MenuItem
        {
            Header = "여기에 이동",
            IsEnabled = canMove
        };
        moveItem.Click += async (_, _) => await TransferDroppedItemsAsync(sources, target, FileCommand.Cut);

        var shortcutItem = new MenuItem
        {
            Header = "여기에 바로 가기 만들기",
            IsEnabled = canLink
        };
        shortcutItem.Click += async (_, _) => await CreateDroppedShortcutsAsync(sources, target);

        var cancelItem = new MenuItem { Header = "취소" };
        cancelItem.Click += (_, _) => menu.IsOpen = false;

        menu.Items.Add(copyItem);
        menu.Items.Add(moveItem);
        menu.Items.Add(shortcutItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(cancelItem);
        menu.IsOpen = true;
    }

    private async Task CopyDroppedItemsAsync(DragEventArgs e, string? target)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        var sources = GetDropPaths(e);
        if (_fileOperationRunning || (e.AllowedEffects & DragDropEffects.Copy) == 0)
            return;

        // During Drop, avoid synchronous Directory.Exists/File.Exists against
        // a possibly disconnected SMB share. The complete preflight below
        // runs on a worker thread before any Shell operation is queued.
        var failure = FileDropCopyPolicy.GetRejectionReason(sources, target,
            verifyExists: false);
        if (failure is not null)
        {
            Status.Text = failure;
            return;
        }
        if (target is null || sources is null)
            return;

        // A successful drag is only a copy; no move, cut, or clipboard state is changed.
        e.Effects = DragDropEffects.Copy;
        await TransferDroppedItemsAsync(sources, target, FileCommand.Copy);
    }

    private async Task TransferDroppedItemsAsync(string[] sources, string target, FileCommand command)
    {
        if (_fileOperationRunning || Window.GetWindow(this) is not { } owner)
            return;

        var isMove = command == FileCommand.Cut;
        var changed = new List<string> { target };
        if (isMove)
        {
            foreach (var source in sources)
            {
                if (Path.IsPathFullyQualified(source) && Path.GetDirectoryName(source) is { } parent)
                    changed.Add(parent);
            }
        }

        _fileOperationRunning = true;
        try
        {
            var check = await Task.Run(() => FileTransferPreflight.Check(sources, target, moving: isMove));
            if (!check.CanProceed)
            {
                Status.Text = check.Error!;
                return;
            }
            if (!ConfirmFileConflicts(owner, check.Collisions))
            {
                Status.Text = isMove
                    ? "이름 충돌이 있는 이동을 취소했습니다."
                    : "이름 충돌이 있는 복사를 취소했습니다.";
                return;
            }

            var result = await ShellFileOperation.RunDetailedAsync(
                new WindowInteropHelper(owner).Handle, command, target, sources);
            ShowFileFeedback(result.Describe(command));
            if (result.Error is not null)
                MessageBox.Show(owner, result.Describe(command)
                    + "\n\n" + result.Error, isMove ? "파일 이동 오류" : "파일 복사 오류",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is ExternalException or IOException or ArgumentException
                                   or UnauthorizedAccessException or NotSupportedException)
        {
            Status.Text = (isMove ? "이동 실패: " : "복사 실패: ") + ex.Message;
            MessageBox.Show(owner, (isMove ? "항목을 이동할 수 없습니다.\n\n" : "항목을 복사할 수 없습니다.\n\n") + ex.Message,
                "PaneDock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _fileOperationRunning = false;
            FileLocationsChanged?.Invoke(changed.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }
    }

    private async Task CreateDroppedShortcutsAsync(string[] sources, string target)
    {
        if (_fileOperationRunning || Window.GetWindow(this) is not { } owner)
            return;

        _fileOperationRunning = true;
        try
        {
            var error = await Task.Run(() =>
                FileDropCopyPolicy.GetShortcutRejectionReason(sources, target, verifyExists: true));
            if (error is not null)
            {
                Status.Text = error;
                return;
            }

            var result = await ShellShortcutService.CreateShortcutsAsync(target, sources);
            ShowFileFeedback(result.Describe());
            if (result.Error is not null)
                MessageBox.Show(owner, result.Describe() + "\n\n" + result.Error,
                    "바로 가기 만들기 오류", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is ExternalException or IOException or ArgumentException
                                   or UnauthorizedAccessException or NotSupportedException)
        {
            Status.Text = "바로 가기 만들기 실패: " + ex.Message;
            MessageBox.Show(owner, "바로 가기를 만들 수 없습니다.\n\n" + ex.Message,
                "PaneDock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _fileOperationRunning = false;
            FileLocationsChanged?.Invoke([target]);
        }
    }
}
