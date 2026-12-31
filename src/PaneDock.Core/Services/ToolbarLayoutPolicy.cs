namespace PaneDock.Core.Services;

/// <summary>
/// Responsive display state for the main window toolbar.
/// </summary>
public readonly record struct MainToolbarLayoutState(bool CompactActionButtons);

/// <summary>
/// Computes responsive toolbar and pane navigation-bar thresholds so controls
/// never clip or overlap when the window or an individual pane is narrow.
/// </summary>
public static class ToolbarLayoutPolicy
{
    public const double CompactActionsThreshold = 880;
    public const double CompactActionsCompareThreshold = 1030;
    public const double PaneCompactShortcutsThreshold = 570;
    public const double Hysteresis = 24;

    /// <summary>
    /// Determines whether main toolbar action buttons should compact to icon-only mode.
    /// </summary>
    public static MainToolbarLayoutState ComputeMainToolbar(double availableWidth, bool compareActive) =>
        ComputeMainToolbar(availableWidth, compareActive, currentState: null);

    /// <summary>
    /// Determines the responsive toolbar state with optional hysteresis relative to
    /// <paramref name="currentState"/> so boundary widths do not oscillate.
    /// </summary>
    public static MainToolbarLayoutState ComputeMainToolbar(
        double availableWidth,
        bool compareActive,
        MainToolbarLayoutState? currentState)
    {
        if (double.IsNaN(availableWidth) || double.IsInfinity(availableWidth) || availableWidth <= 0)
            return currentState ?? new MainToolbarLayoutState(CompactActionButtons: false);

        var compactThreshold = compareActive ? CompactActionsCompareThreshold : CompactActionsThreshold;
        var effectiveCompact = currentState is { CompactActionButtons: true }
            ? compactThreshold + Hysteresis
            : compactThreshold;

        return new MainToolbarLayoutState(CompactActionButtons: availableWidth < effectiveCompact);
    }

    /// <summary>
    /// Returns true when a pane's navigation bar is narrow enough that shortcut
    /// buttons (PC, Desktop, Downloads) should hide text labels and show icons only.
    /// </summary>
    public static bool ShouldCompactPaneShortcuts(double paneNavWidth) =>
        ShouldCompactPaneShortcuts(paneNavWidth, currentlyCompact: null);

    /// <summary>
    /// Returns true when a pane's navigation bar should compact shortcut buttons,
    /// applying hysteresis when expanding from <paramref name="currentlyCompact"/>.
    /// </summary>
    public static bool ShouldCompactPaneShortcuts(double paneNavWidth, bool? currentlyCompact)
    {
        if (double.IsNaN(paneNavWidth) || double.IsInfinity(paneNavWidth) || paneNavWidth <= 0)
            return currentlyCompact ?? false;

        var threshold = currentlyCompact == true
            ? PaneCompactShortcutsThreshold + Hysteresis
            : PaneCompactShortcutsThreshold;

        return paneNavWidth < threshold;
    }
}
