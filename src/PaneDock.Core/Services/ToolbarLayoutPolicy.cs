namespace PaneDock.Core.Services;

/// <summary>
/// Responsive display state for the main window toolbar.
/// </summary>
public readonly record struct MainToolbarLayoutState(
    bool UseLayoutComboBox,
    bool ShowLayoutCaption,
    bool CompactActionButtons);

/// <summary>
/// Computes responsive toolbar and pane navigation-bar thresholds so controls
/// never clip or overlap when the window or an individual pane is narrow.
/// </summary>
public static class ToolbarLayoutPolicy
{
    public const double FullLayoutThreshold = 1150;
    public const double FullLayoutCompareThreshold = 1300;
    public const double CompactActionsThreshold = 880;
    public const double CompactActionsCompareThreshold = 1030;
    public const double PaneCompactShortcutsThreshold = 570;

    /// <summary>
    /// Determines whether the main toolbar should show the 6 layout buttons or
    /// collapse them into a ComboBox, and whether action buttons should compact
    /// to icon-only mode.
    /// </summary>
    public static MainToolbarLayoutState ComputeMainToolbar(double availableWidth, bool compareActive)
    {
        if (double.IsNaN(availableWidth) || double.IsInfinity(availableWidth) || availableWidth <= 0)
            return new MainToolbarLayoutState(UseLayoutComboBox: false, ShowLayoutCaption: true, CompactActionButtons: false);

        var fullThreshold = compareActive ? FullLayoutCompareThreshold : FullLayoutThreshold;
        var compactThreshold = compareActive ? CompactActionsCompareThreshold : CompactActionsThreshold;

        if (availableWidth >= fullThreshold)
            return new MainToolbarLayoutState(UseLayoutComboBox: false, ShowLayoutCaption: true, CompactActionButtons: false);

        if (availableWidth >= compactThreshold)
            return new MainToolbarLayoutState(UseLayoutComboBox: true, ShowLayoutCaption: false, CompactActionButtons: false);

        return new MainToolbarLayoutState(UseLayoutComboBox: true, ShowLayoutCaption: false, CompactActionButtons: true);
    }

    /// <summary>
    /// Returns true when a pane's navigation bar is narrow enough that shortcut
    /// buttons (PC, Desktop, Downloads) should hide text labels and show icons only.
    /// </summary>
    public static bool ShouldCompactPaneShortcuts(double paneNavWidth) =>
        !double.IsNaN(paneNavWidth) && !double.IsInfinity(paneNavWidth)
        && paneNavWidth > 0 && paneNavWidth < PaneCompactShortcutsThreshold;
}
