using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

public enum CompareDifferenceKind
{
    None,
    OnlyHere,
    Newer,
    Older,
    SizeDifferent,
    TypeMismatch
}

public sealed record FolderCompareEntryStatus(
    CompareDifferenceKind Kind,
    string Summary);

public sealed record FolderCompareSnapshot(
    IReadOnlyDictionary<string, FolderCompareEntryStatus> Entries,
    bool DifferencesOnly,
    int CounterpartPaneNumber)
{
    public int DifferenceCount => Entries.Count;
}

/// <summary>
/// Compares visible entries between two explorer panes without performing extra
/// filesystem I/O, and computes target pane numbers for mirror/compare actions.
/// </summary>
public static class FolderComparisonService
{
    // FAT32/SMB timestamps can differ by up to ~2 seconds after copy.
    private static readonly TimeSpan TimestampTolerance = TimeSpan.FromSeconds(2);

    public static IReadOnlyDictionary<string, FolderCompareEntryStatus> Compare(
        IReadOnlyList<ExplorerEntry> currentEntries,
        IReadOnlyList<ExplorerEntry> counterpartEntries)
    {
        ArgumentNullException.ThrowIfNull(currentEntries);
        ArgumentNullException.ThrowIfNull(counterpartEntries);

        var otherByName = new Dictionary<string, ExplorerEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in counterpartEntries)
        {
            if (entry.IsDrive || string.IsNullOrEmpty(entry.Name))
                continue;
            otherByName.TryAdd(entry.Name, entry);
        }

        var differences = new Dictionary<string, FolderCompareEntryStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in currentEntries)
        {
            if (entry.IsDrive || string.IsNullOrEmpty(entry.Name))
                continue;

            var status = Evaluate(entry, otherByName);
            if (status is not null)
                differences[entry.Name] = status;
        }

        return differences;
    }

    private static FolderCompareEntryStatus? Evaluate(
        ExplorerEntry entry, IReadOnlyDictionary<string, ExplorerEntry> otherByName)
    {
        if (!otherByName.TryGetValue(entry.Name, out var other))
        {
            return new FolderCompareEntryStatus(
                CompareDifferenceKind.OnlyHere,
                "반대쪽 패널에 없는 항목");
        }

        if (entry.IsDirectory != other.IsDirectory)
        {
            return new FolderCompareEntryStatus(
                CompareDifferenceKind.TypeMismatch,
                "반대쪽 패널과 파일/폴더 유형이 다름");
        }

        if (entry.IsDirectory)
            return null;

        var sizeDiffers = entry.Size != other.Size;
        if (entry.ModifiedAt > other.ModifiedAt + TimestampTolerance)
        {
            return new FolderCompareEntryStatus(
                CompareDifferenceKind.Newer,
                sizeDiffers
                    ? "반대쪽 파일보다 수정 날짜가 최신이며 크기가 다름"
                    : "반대쪽 파일보다 수정 날짜가 최신임");
        }

        if (other.ModifiedAt > entry.ModifiedAt + TimestampTolerance)
        {
            return new FolderCompareEntryStatus(
                CompareDifferenceKind.Older,
                sizeDiffers
                    ? "반대쪽 파일보다 수정 날짜가 이전이며 크기가 다름"
                    : "반대쪽 파일보다 수정 날짜가 이전임");
        }

        if (sizeDiffers)
        {
            return new FolderCompareEntryStatus(
                CompareDifferenceKind.SizeDifferent,
                "수정 날짜는 같지만 파일 크기가 다름");
        }

        return null;
    }

    public static int GetMirrorTargetPaneNumber(int activePaneNumber, PaneLayout layout)
    {
        var visibleCount = PaneLayoutInfo.GetPaneCount(layout);
        if (visibleCount <= 1)
            return 2;

        var normalized = Math.Clamp(activePaneNumber, 1, visibleCount);
        return (normalized % visibleCount) + 1;
    }

    public static PaneLayout? GetExpandedLayoutForPane(int targetPaneNumber, PaneLayout currentLayout)
    {
        if (targetPaneNumber is < 1 or > 4
            || targetPaneNumber <= PaneLayoutInfo.GetPaneCount(currentLayout))
            return null;

        return targetPaneNumber switch
        {
            2 => PaneLayout.TwoColumns,
            3 => PaneLayout.ThreeLeft,
            _ => PaneLayout.FourGrid
        };
    }

    public static (int FirstPaneNumber, int SecondPaneNumber)? GetComparePanePair(
        int activePaneNumber, PaneLayout layout)
    {
        var visibleCount = PaneLayoutInfo.GetPaneCount(layout);
        if (visibleCount < 2)
            return null;

        if (visibleCount == 2)
            return (1, 2);

        var first = Math.Clamp(activePaneNumber, 1, visibleCount);
        var second = GetMirrorTargetPaneNumber(first, layout);
        return (first, second);
    }

    public static IReadOnlyList<ExplorerEntry> GetSyncCopyTargets(
        IReadOnlyList<ExplorerEntry> sourceEntries,
        IReadOnlyDictionary<string, FolderCompareEntryStatus> sourceDifferences)
    {
        ArgumentNullException.ThrowIfNull(sourceEntries);
        ArgumentNullException.ThrowIfNull(sourceDifferences);

        var targets = new List<ExplorerEntry>();
        foreach (var entry in sourceEntries)
        {
            if (entry.IsDrive || string.IsNullOrEmpty(entry.Name))
                continue;

            if (sourceDifferences.TryGetValue(entry.Name, out var status)
                && status.Kind is CompareDifferenceKind.OnlyHere or CompareDifferenceKind.Newer)
            {
                targets.Add(entry);
            }
        }
        return targets;
    }
}
