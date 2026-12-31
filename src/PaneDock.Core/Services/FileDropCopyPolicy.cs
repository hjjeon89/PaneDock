using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

/// <summary>
/// Validates paths before a drag-and-drop copy. Never requests a move.
    /// Call with verifyExists=false for the frequently raised DragOver event,
    /// then verify again before invoking Windows Shell at Drop.
/// </summary>
public static class FileDropCopyPolicy
{
    /// <summary>
    /// Preserve the selection captured before DataGrid changes it on MouseDown.
    /// A drag from an unselected row moves only that row's copy payload.
    /// </summary>
    public static string[] GetDraggedPaths(IEnumerable<ExplorerEntry> selected, ExplorerEntry dragged)
    {
        var entries = selected.Where(item => !item.IsDrive).ToArray();
        if (!entries.Contains(dragged))
            entries = [dragged];
        return entries.Where(item => !item.IsDrive && !ExplorerLocations.IsThisPc(item.FullPath))
            .Select(item => item.FullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string? GetRejectionReason(
        IEnumerable<string>? sources, string? destination, bool verifyExists = true)
    {
        if (sources is null)
            return "복사할 파일이나 폴더가 없습니다.";
        var sourceList = sources.ToArray();
        if (sourceList.Length == 0)
            return "복사할 파일이나 폴더가 없습니다.";
        if (string.IsNullOrWhiteSpace(destination) || ExplorerLocations.IsThisPc(destination))
            return "복사할 드라이브나 폴더를 선택하세요.";

        string fullDestination;
        try
        {
            if (!Path.IsPathFullyQualified(destination))
                return "대상 폴더는 절대 경로여야 합니다.";
            fullDestination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "대상 폴더 경로가 올바르지 않습니다.";
        }

        if (verifyExists && !Directory.Exists(fullDestination))
            return "대상 폴더가 없거나 접근할 수 없습니다.";

        foreach (var source in sourceList)
        {
            string fullSource;
            try
            {
                if (string.IsNullOrWhiteSpace(source) || !Path.IsPathFullyQualified(source))
                    return "복사할 항목의 경로가 올바르지 않습니다.";
                fullSource = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return "복사할 항목의 경로가 올바르지 않습니다.";
            }

            if (verifyExists && !File.Exists(fullSource) && !Directory.Exists(fullSource))
                return "복사할 파일 또는 폴더가 없어졌습니다.";

            // Compare path boundaries even during DragOver. A directory cannot
            // exist beneath a file, so this is safe for both file and folder
            // sources without a blocking Directory.Exists call on each mouse move.
            // Shell still handles ordinary same-parent filename collisions.
            if (IsInsideOrSame(fullDestination, fullSource))
                return "폴더를 자기 자신이나 하위 폴더에 복사할 수 없습니다.";
        }

        return null;
    }

    public static string? GetMoveRejectionReason(
        IEnumerable<string>? sources, string? destination, bool verifyExists = true)
    {
        var copyReason = GetRejectionReason(sources, destination, verifyExists);
        if (copyReason is not null)
            return copyReason;

        var fullDestination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination!));
        foreach (var source in sources!)
        {
            var fullSource = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            var parent = Path.GetDirectoryName(fullSource);
            if (!string.IsNullOrEmpty(parent)
                && string.Equals(Path.TrimEndingDirectorySeparator(parent), fullDestination, StringComparison.OrdinalIgnoreCase))
            {
                return "원본과 대상이 같은 폴더입니다.";
            }
        }

        return null;
    }

    public static string? GetShortcutRejectionReason(
        IEnumerable<string>? sources, string? destination, bool verifyExists = true)
    {
        if (sources is null)
            return "바로 가기를 만들 파일이나 폴더가 없습니다.";
        var sourceList = sources.ToArray();
        if (sourceList.Length == 0)
            return "바로 가기를 만들 파일이나 폴더가 없습니다.";
        if (string.IsNullOrWhiteSpace(destination) || ExplorerLocations.IsThisPc(destination))
            return "바로 가기를 만들 드라이브나 폴더를 선택하세요.";

        string fullDestination;
        try
        {
            if (!Path.IsPathFullyQualified(destination))
                return "대상 폴더는 절대 경로여야 합니다.";
            fullDestination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "대상 폴더 경로가 올바르지 않습니다.";
        }

        if (verifyExists && !Directory.Exists(fullDestination))
            return "대상 폴더가 없거나 접근할 수 없습니다.";

        foreach (var source in sourceList)
        {
            string fullSource;
            try
            {
                if (string.IsNullOrWhiteSpace(source) || !Path.IsPathFullyQualified(source))
                    return "바로 가기를 만들 항목의 경로가 올바르지 않습니다.";
                fullSource = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return "바로 가기를 만들 항목의 경로가 올바르지 않습니다.";
            }

            if (verifyExists && !File.Exists(fullSource) && !Directory.Exists(fullSource))
                return "바로 가기를 만들 파일 또는 폴더가 없어졌습니다.";
        }

        return null;
    }

    public static string BuildUniqueShortcutPath(
        string sourcePath, string destinationFolder, bool isDirectory, Func<string, bool> exists)
    {
        var trimmedSource = Path.TrimEndingDirectorySeparator(sourcePath);
        var trimmedDest = Path.TrimEndingDirectorySeparator(destinationFolder);

        string stem;
        if (isDirectory)
        {
            stem = Path.GetFileName(trimmedSource);
            if (string.IsNullOrEmpty(stem))
            {
                stem = trimmedSource.TrimEnd(':', '\\', '/');
                if (string.IsNullOrEmpty(stem))
                    stem = "바로 가기";
            }
        }
        else
        {
            stem = Path.GetFileNameWithoutExtension(trimmedSource);
            if (string.IsNullOrEmpty(stem))
                stem = Path.GetFileName(trimmedSource);
            if (string.IsNullOrEmpty(stem))
                stem = "바로 가기";
        }

        var candidate = Path.Combine(trimmedDest, $"{stem} - 바로 가기.lnk");
        var index = 2;
        while (exists(candidate))
        {
            candidate = Path.Combine(trimmedDest, $"{stem} - 바로 가기 ({index}).lnk");
            index++;
        }

        return candidate;
    }

    private static bool IsInsideOrSame(string path, string ancestor)
    {
        if (string.Equals(path, ancestor, StringComparison.OrdinalIgnoreCase))
            return true;
        var prefix = Path.EndsInDirectorySeparator(ancestor)
            ? ancestor : ancestor + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
