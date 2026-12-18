using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

/// <summary>
/// Normalizes, deduplicates, reorders, and resolves quick-slot paths for
/// user-pinned bookmark folders without touching the file system.
/// </summary>
public static class PinnedFolderService
{
    public const int QuickSlotCount = 9;
    public const int MaxPinnedFolders = QuickSlotCount;

    public static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || path.Length > 32767
            || ExplorerLocations.IsThisPc(path))
            return null;

        try
        {
            if (!Path.IsPathFullyQualified(path))
                return null;

            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root)
                && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                return full;

            return Path.TrimEndingDirectorySeparator(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                                   or PathTooLongException)
        {
            return null;
        }
    }

    public static IReadOnlyList<string> NormalizeList(IEnumerable<string>? paths)
    {
        if (paths is null)
            return [];

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in paths)
        {
            var normalized = NormalizePath(candidate);
            if (normalized is null || !seen.Add(normalized))
                continue;

            result.Add(normalized);
            if (result.Count >= MaxPinnedFolders)
                break;
        }
        return result;
    }

    public static bool CanPin(string? path) => NormalizePath(path) is not null;

    public static bool IsPinned(IEnumerable<string> pinned, string? path)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        var normalized = NormalizePath(path);
        if (normalized is null)
            return false;

        return pinned.Any(item =>
            string.Equals(NormalizePath(item), normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> Toggle(
        IReadOnlyList<string> pinned, string? path, out bool added)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        var normalized = NormalizePath(path);
        if (normalized is null)
        {
            added = false;
            return NormalizeList(pinned);
        }

        var list = NormalizeList(pinned).ToList();
        var existing = list.FindIndex(item =>
            string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            list.RemoveAt(existing);
            added = false;
            return list;
        }

        if (list.Count >= MaxPinnedFolders)
        {
            added = false;
            return list;
        }

        list.Add(normalized);
        added = true;
        return list;
    }

    public static IReadOnlyList<string> Remove(IReadOnlyList<string> pinned, string? path)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        var normalized = NormalizePath(path);
        if (normalized is null)
            return NormalizeList(pinned);

        return NormalizeList(pinned)
            .Where(item => !string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public static IReadOnlyList<string> Move(
        IReadOnlyList<string> pinned, int fromIndex, int toIndex)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        var list = NormalizeList(pinned).ToList();
        if (fromIndex < 0 || fromIndex >= list.Count
            || toIndex < 0 || toIndex >= list.Count
            || fromIndex == toIndex)
            return list;

        var item = list[fromIndex];
        list.RemoveAt(fromIndex);
        list.Insert(toIndex, item);
        return list;
    }

    public static string GetDisplayName(string path)
    {
        var normalized = NormalizePath(path) ?? path;
        var root = Path.GetPathRoot(normalized);
        if (!string.IsNullOrEmpty(root)
            && (string.Equals(normalized, Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase)))
            return normalized;

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(normalized));
        return string.IsNullOrWhiteSpace(name) ? normalized : name;
    }

    public static string? TryGetSlotPath(IReadOnlyList<string> pinned, int slotNumber)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        if (slotNumber is < 1 or > QuickSlotCount)
            return null;

        var index = slotNumber - 1;
        return index < pinned.Count ? pinned[index] : null;
    }
}
