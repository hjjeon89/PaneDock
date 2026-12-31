using System.Text.Json;
using System.Text.Json.Serialization;
using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

/// <summary>
/// Stores one user's last workspace without touching the application's build folder.
/// A missing or damaged file is treated as a first launch.
/// </summary>
public sealed class WorkspaceSessionStore
{
    private const int CurrentVersion = 1;
    private const int MaxTabsPerPane = 50;
    private const long MaxFileBytes = 1024 * 1024;
    private static readonly HashSet<string> SortColumns =
        ["Name", "Extension", "Size", "Kind", "ModifiedAt", "CreatedAt"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string FilePath { get; }

    public WorkspaceSessionStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PaneDock", "workspace.json");
    }

    public WorkspaceSession? Load()
    {
        try
        {
            if (!File.Exists(FilePath) || new FileInfo(FilePath).Length > MaxFileBytes)
                return null;

            var saved = JsonSerializer.Deserialize<WorkspaceSession>(
                File.ReadAllText(FilePath), JsonOptions);
            return saved is { Version: CurrentVersion } ? Normalize(saved) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException
                                   or UnauthorizedAccessException or ArgumentException
                                   or NotSupportedException)
        {
            return null;
        }
    }

    public void Save(WorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var safe = Normalize(session);
        var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
        Directory.CreateDirectory(directory);

        // The temporary file is on the same volume as the destination:
        // replacing it does not leave a half-written JSON after a crash.
        var tempPath = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(safe, JsonOptions));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    public static WorkspaceSession Normalize(WorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var layout = Enum.IsDefined(session.Layout) ? session.Layout : PaneLayout.TwoColumns;
        var activePaneNumber = session.ActivePaneNumber is >= 1 and <= 4
            ? session.ActivePaneNumber : 1;
        if (activePaneNumber > PaneLayoutInfo.GetPaneCount(layout))
            activePaneNumber = 1;

        var result = new WorkspaceSession
        {
            Layout = layout,
            ActivePaneNumber = activePaneNumber,
            IsDarkTheme = session.IsDarkTheme,
            IsFolderTreeVisible = session.IsFolderTreeVisible,
            FolderTreeWidth = SafeSidebarWidth(session.FolderTreeWidth, 180, 460, 230),
            IsPreviewVisible = session.IsPreviewVisible,
            PreviewWidth = SafeSidebarWidth(session.PreviewWidth, 240, 680, 360),
            WindowPlacement = SafeWindowPlacement(session.WindowPlacement),
            LastUpdateCheckUtc = SafeUtcTimestamp(session.LastUpdateCheckUtc),
            LatestKnownVersion = SafeVersionString(session.LatestKnownVersion),
            SkippedUpdateVersion = SafeVersionString(session.SkippedUpdateVersion),
            PinnedFolders = PinnedFolderService.NormalizeList(session.PinnedFolders).ToList(),
            LayoutRatios = NormalizeLayoutRatios(session.LayoutRatios),
            Panes = NormalizePanes(session.Panes),
            Profiles = WorkspaceProfileService.NormalizeList(session.Profiles, NormalizeProfile).ToList()
        };

        return result;
    }

    public static WorkspaceProfile NormalizeProfile(WorkspaceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var layout = Enum.IsDefined(profile.Layout) ? profile.Layout : PaneLayout.TwoColumns;
        var activePaneNumber = profile.ActivePaneNumber is >= 1 and <= 4
            ? profile.ActivePaneNumber : 1;
        if (activePaneNumber > PaneLayoutInfo.GetPaneCount(layout))
            activePaneNumber = 1;

        return new WorkspaceProfile
        {
            Name = WorkspaceProfileService.NormalizeName(profile.Name) ?? "",
            Layout = layout,
            ActivePaneNumber = activePaneNumber,
            LayoutRatios = NormalizeLayoutRatios(profile.LayoutRatios),
            Panes = NormalizePanes(profile.Panes)
        };
    }

    private static Dictionary<PaneLayout, PaneSplitRatios> NormalizeLayoutRatios(
        Dictionary<PaneLayout, PaneSplitRatios>? source)
    {
        var result = new Dictionary<PaneLayout, PaneSplitRatios>();
        foreach (var (layout, ratios) in source ?? [])
        {
            if (!Enum.IsDefined(layout) || ratios is null)
                continue;

            result[layout] = new PaneSplitRatios
            {
                FirstColumn = SafeRatio(ratios.FirstColumn),
                FirstRow = SafeRatio(ratios.FirstRow),
                RowWeights = SafeRowWeights(ratios.RowWeights)
            };
        }
        return result;
    }

    private static List<PaneSession> NormalizePanes(List<PaneSession>? source)
    {
        var result = new List<PaneSession>();
        foreach (var pane in (source ?? []).Take(4))
        {
            var paths = (pane?.TabPaths ?? []).Take(MaxTabsPerPane)
                .Select(SafePath).ToList();
            if (paths.Count == 0)
                paths.Add(ExplorerLocations.ThisPc);

            result.Add(new PaneSession
            {
                TabPaths = paths,
                ActiveTabIndex = Math.Clamp(pane?.ActiveTabIndex ?? 0, 0, paths.Count - 1),
                TabStates = Enumerable.Range(0, paths.Count).Select(index =>
                    SafeTabState(pane?.TabStates?.ElementAtOrDefault(index))).ToList()
            });
        }

        while (result.Count < 4)
        {
            result.Add(new PaneSession
            {
                TabPaths = [ExplorerLocations.ThisPc],
                TabStates = [new TabViewState()]
            });
        }

        return result;
    }

    private static DateTime? SafeUtcTimestamp(DateTime? value)
    {
        if (value is null)
            return null;
        var utc = value.Value.Kind == DateTimeKind.Utc
            ? value.Value
            : value.Value.ToUniversalTime();
        return utc.Year is >= 2020 and <= 2100 ? utc : null;
    }

    private static string? SafeVersionString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 32)
            return null;
        return UpdateCheckService.TryParseVersion(value, out var parsed)
            ? parsed!.ToString()
            : null;
    }

    private static double SafeRatio(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0.1, 0.9) : 0.5;

    private static double SafeSidebarWidth(double value, double min, double max, double fallback) =>
        double.IsFinite(value) && value > 0 ? Math.Clamp(value, min, max) : fallback;

    private static List<double>? SafeRowWeights(List<double>? weights)
    {
        if (weights is null || weights.Count < 2 || weights.Count > 4)
            return null;

        var total = 0.0;
        foreach (var value in weights)
        {
            if (!double.IsFinite(value) || value <= 0)
                return null;
            total += value;
        }
        if (total <= 0)
            return null;

        var clamped = weights.Select(v => Math.Clamp(v / total, 0.05, 0.95)).ToArray();
        var clampedTotal = clamped.Sum();
        return clamped.Select(v => v / clampedTotal).ToList();
    }

    private static WindowPlacementSession? SafeWindowPlacement(WindowPlacementSession? value)
    {
        if (value is null || !double.IsFinite(value.Left) || !double.IsFinite(value.Top)
            || !double.IsFinite(value.Width) || !double.IsFinite(value.Height)
            || value.Width < 760 || value.Height < 550 || value.Width > 10000
            || value.Height > 10000 || Math.Abs(value.Left) > 100000
            || Math.Abs(value.Top) > 100000)
            return null;

        return new WindowPlacementSession
        {
            Left = value.Left,
            Top = value.Top,
            Width = value.Width,
            Height = value.Height,
            IsMaximized = value.IsMaximized
        };
    }

    private static TabViewState SafeTabState(TabViewState? state) => new()
    {
        FilterText = state?.FilterText is { } filter ? filter[..Math.Min(filter.Length, 256)] : "",
        FilterVisible = state?.FilterVisible ?? false,
        ShowHidden = state?.ShowHidden ?? false,
        SortColumn = state?.SortColumn is { } column && SortColumns.Contains(column)
            ? column : null,
        SortDescending = state?.SortDescending ?? false,
        IsLocked = state?.IsLocked ?? false,
        GroupByDate = state?.GroupByDate ?? false,
        ThumbnailView = state?.ThumbnailView ?? false
    };

    private static string SafePath(string? path)
    {
        if (ExplorerLocations.IsThisPc(path))
            return ExplorerLocations.ThisPc;

        if (string.IsNullOrWhiteSpace(path) || path.Length > 32767)
            return ExplorerLocations.ThisPc;

        try
        {
            return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path)
                : ExplorerLocations.ThisPc;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                                   or PathTooLongException)
        {
            return ExplorerLocations.ThisPc;
        }
    }
}
