namespace PaneDock.Core.Models;

/// <summary>Saved panel paths and view arrangement for the next application launch.</summary>
public sealed class WorkspaceSession
{
    public int Version { get; set; } = 1;
    public PaneLayout Layout { get; set; } = PaneLayout.TwoColumns;
    public int ActivePaneNumber { get; set; } = 1;
    // False by default to retain Light on first launch and for old saved sessions.
    public bool IsDarkTheme { get; set; }
    public bool IsFolderTreeVisible { get; set; }
    public double FolderTreeWidth { get; set; } = 230;
    public bool IsPreviewVisible { get; set; }
    public double PreviewWidth { get; set; } = 360;
    // Separate ratios per layout, so switching between layouts does not discard sizing.
    public Dictionary<PaneLayout, PaneSplitRatios> LayoutRatios { get; set; } = [];
    public WindowPlacementSession? WindowPlacement { get; set; }
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string? LatestKnownVersion { get; set; }
    public string? SkippedUpdateVersion { get; set; }
    public List<string> PinnedFolders { get; set; } = [];
    public List<WorkspaceProfile> Profiles { get; set; } = [];
    public List<PaneSession> Panes { get; set; } = [];
}

public sealed class WorkspaceProfile
{
    public string Name { get; set; } = "";
    public PaneLayout Layout { get; set; } = PaneLayout.TwoColumns;
    public int ActivePaneNumber { get; set; } = 1;
    public Dictionary<PaneLayout, PaneSplitRatios> LayoutRatios { get; set; } = [];
    public List<PaneSession> Panes { get; set; } = [];
}

public sealed class WindowPlacementSession
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsMaximized { get; set; }
}

public sealed class PaneSplitRatios
{
    public double FirstColumn { get; set; } = 0.5;
    public double FirstRow { get; set; } = 0.5;
    public List<double>? RowWeights { get; set; }

    public PaneSplitRatios Clone() => new()
    {
        FirstColumn = FirstColumn,
        FirstRow = FirstRow,
        RowWeights = RowWeights?.ToList()
    };
}

public sealed class PaneSession
{
    public List<string> TabPaths { get; set; } = [];
    public int ActiveTabIndex { get; set; }
    public List<TabViewState> TabStates { get; set; } = [];
}

public sealed class TabViewState
{
    public string FilterText { get; set; } = "";
    public bool FilterVisible { get; set; }
    public bool ShowHidden { get; set; }
    public string? SortColumn { get; set; }
    public bool SortDescending { get; set; }
    public bool IsLocked { get; set; }
    public bool GroupByDate { get; set; }
    public bool ThumbnailView { get; set; }
}
