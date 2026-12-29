using System.Windows.Input;

namespace PaneDock.App.Controls;

internal enum ExplorerShortcutAction
{
    None,
    Back,
    Forward,
    Up,
    Refresh,
    EditAddress,
    Filter,
    GlobalSearch,
    ContentSearch,
    ToggleHiddenFiles,
    NewTab,
    CloseTab,
    ReopenClosedTab,
    NextTab,
    PreviousTab,
    FocusNextArea,
    NewFolder,
    NewFile,
    Paste,
    SelectAll,
    Open,
    Rename,
    Cut,
    Copy,
    CopyPath,
    Delete,
    DeletePermanently,
    Properties,
    ContextMenu,
    ToggleBookmark,
    OpenBookmarks,
    OpenBookmarkSlot,
    MirrorPathToOtherPane,
    ToggleFolderCompare,
    TogglePreview
}

/// <summary>
/// Centralizes Windows Explorer-style keyboard gestures. Text editing
/// shortcuts remain native inside address/filter boxes, but tab gestures
/// do not conflict with editing and should work anywhere in a pane.
/// </summary>
internal static class ExplorerKeyboardShortcuts
{
    internal static TPane? ResolveTargetPane<TPane>(
        IReadOnlyList<TPane> panes,
        TPane? activePane,
        Func<TPane, bool> isVisible,
        Func<TPane, bool> hasKeyboardFocus)
        where TPane : class
    {
        if (activePane is not null && isVisible(activePane))
            return activePane;

        for (var i = 0; i < panes.Count; i++)
        {
            var pane = panes[i];
            if (isVisible(pane) && hasKeyboardFocus(pane))
                return pane;
        }

        return null;
    }

    internal static ExplorerShortcutAction Resolve(
        Key key, ModifierKeys modifiers, bool fileListFocused, bool textEditing)
    {
        if (textEditing)
        {
            return (modifiers, key) switch
            {
                (ModifierKeys.Control, Key.T) => ExplorerShortcutAction.NewTab,
                (ModifierKeys.Control | ModifierKeys.Shift, Key.T) =>
                    ExplorerShortcutAction.ReopenClosedTab,
                (ModifierKeys.Control, Key.W) => ExplorerShortcutAction.CloseTab,
                (ModifierKeys.Control, Key.Tab) or (ModifierKeys.Control, Key.Next) =>
                    ExplorerShortcutAction.NextTab,
                (ModifierKeys.Control | ModifierKeys.Shift, Key.Tab) or
                    (ModifierKeys.Control, Key.Prior) =>
                    ExplorerShortcutAction.PreviousTab,
                _ => ExplorerShortcutAction.None
            };
        }

        var action = (modifiers, key) switch
        {
            (ModifierKeys.None, Key.Back) or (ModifierKeys.Alt, Key.Left) =>
                ExplorerShortcutAction.Back,
            (ModifierKeys.Alt, Key.Right) => ExplorerShortcutAction.Forward,
            (ModifierKeys.Alt, Key.Up) => ExplorerShortcutAction.Up,
            (ModifierKeys.None, Key.F5) or (ModifierKeys.Control, Key.R) =>
                ExplorerShortcutAction.Refresh,
            (ModifierKeys.Control, Key.L) or (ModifierKeys.Alt, Key.D) or
                (ModifierKeys.None, Key.F4) => ExplorerShortcutAction.EditAddress,
            (ModifierKeys.Control, Key.F) => ExplorerShortcutAction.Filter,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.F) =>
                ExplorerShortcutAction.ContentSearch,
            (ModifierKeys.Control, Key.H) => ExplorerShortcutAction.ToggleHiddenFiles,
            (ModifierKeys.Control, Key.E) or (ModifierKeys.None, Key.F3) =>
                ExplorerShortcutAction.GlobalSearch,
            (ModifierKeys.Control, Key.T) => ExplorerShortcutAction.NewTab,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.T) =>
                ExplorerShortcutAction.ReopenClosedTab,
            (ModifierKeys.Control, Key.W) => ExplorerShortcutAction.CloseTab,
            (ModifierKeys.Control, Key.Tab) or (ModifierKeys.Control, Key.Next) =>
                ExplorerShortcutAction.NextTab,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Tab) or
                (ModifierKeys.Control, Key.Prior) =>
                ExplorerShortcutAction.PreviousTab,
            (ModifierKeys.None, Key.F6) => ExplorerShortcutAction.FocusNextArea,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.N) =>
                ExplorerShortcutAction.NewFolder,
            (ModifierKeys.Control | ModifierKeys.Alt, Key.N) =>
                ExplorerShortcutAction.NewFile,
            (ModifierKeys.Control, Key.V) => ExplorerShortcutAction.Paste,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.C) =>
                ExplorerShortcutAction.CopyPath,
            (ModifierKeys.Control, Key.B) => ExplorerShortcutAction.ToggleBookmark,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.B) =>
                ExplorerShortcutAction.OpenBookmarks,
            (ModifierKeys.Control, >= Key.D1 and <= Key.D9) or
                (ModifierKeys.Control, >= Key.NumPad1 and <= Key.NumPad9) =>
                ExplorerShortcutAction.OpenBookmarkSlot,
            (ModifierKeys.Control, Key.M) => ExplorerShortcutAction.MirrorPathToOtherPane,
            (ModifierKeys.None, Key.F8) => ExplorerShortcutAction.ToggleFolderCompare,
            (ModifierKeys.Alt, Key.P) => ExplorerShortcutAction.TogglePreview,
            _ => ExplorerShortcutAction.None
        };
        if (action != ExplorerShortcutAction.None || !fileListFocused)
            return action;

        return (modifiers, key) switch
        {
            (ModifierKeys.Control, Key.A) => ExplorerShortcutAction.SelectAll,
            (ModifierKeys.None, Key.Return) => ExplorerShortcutAction.Open,
            (ModifierKeys.None, Key.F2) => ExplorerShortcutAction.Rename,
            (ModifierKeys.Control, Key.X) => ExplorerShortcutAction.Cut,
            (ModifierKeys.Control, Key.C) => ExplorerShortcutAction.Copy,
            (ModifierKeys.None, Key.Delete) or (ModifierKeys.Control, Key.D) =>
                ExplorerShortcutAction.Delete,
            (ModifierKeys.Shift, Key.Delete) => ExplorerShortcutAction.DeletePermanently,
            (ModifierKeys.Alt, Key.Return) => ExplorerShortcutAction.Properties,
            (ModifierKeys.Shift, Key.F10) => ExplorerShortcutAction.ContextMenu,
            _ => ExplorerShortcutAction.None
        };
    }
}
