using PaneDock.Core.Models;
using System.Diagnostics;

namespace PaneDock.Core.Services;

/// <summary>
/// Recursively counts files and sizes for multiple selected folders.
/// Parent-child overlap and duplicate roots are removed before calculation.
/// Reparse-point directories are not traversed (prevents cycles/double counting).
/// </summary>
public sealed class FolderAnalysisService
{
    public Task<FolderAnalysisReport> AnalyzeAsync(
        IEnumerable<string> paths,
        IProgress<FolderAnalysisProgress>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var selected = paths.ToArray();
        return Task.Run(() => Analyze(selected, progress, token, silentCancellation: false)!, token);
    }

    // UI selection changes cancel the old analysis routinely. Return null
    // instead of throwing a first-chance exception on every panel switch.
    public Task<FolderAnalysisReport?> AnalyzeForUiAsync(
        IEnumerable<string> paths,
        IProgress<FolderAnalysisProgress>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var selected = paths.ToArray();
        return Task.Run(() => Analyze(selected, progress, token, silentCancellation: true));
    }

    public static IReadOnlyList<string> DistinctRoots(IEnumerable<string> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        var roots = selected.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path.Length)
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase);

        var finalRoots = new List<string>();
        foreach (var path in roots)
        {
            if (finalRoots.Any(parent => IsDescendant(path, parent)))
                continue;
            finalRoots.Add(path);
        }
        return finalRoots;
    }

    private static bool IsDescendant(string child, string parent)
    {
        var prefix = parent.EndsWith(Path.DirectorySeparatorChar)
            ? parent : parent + Path.DirectorySeparatorChar;
        return child.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static FolderAnalysisReport? Analyze(string[] selected,
        IProgress<FolderAnalysisProgress>? progress, CancellationToken token,
        bool silentCancellation)
    {
        var validInput = selected.Count(value => !string.IsNullOrWhiteSpace(value));
        var roots = DistinctRoots(selected);
        var results = new List<FolderAnalysisItem>(roots.Count);

        foreach (var root in roots)
        {
            if (token.IsCancellationRequested)
            {
                if (silentCancellation) return null;
                token.ThrowIfCancellationRequested();
            }
            long files = 0, folders = 0, bytes = 0, skipped = 0;
            string? error = null;
            if (!Directory.Exists(root))
            {
                results.Add(new FolderAnalysisItem(root, 0, 0, 0, 0, "폴더가 없거나 접근할 수 없습니다."));
                continue;
            }

            var stack = new Stack<string>();
            stack.Push(root);
            var lastProgress = Stopwatch.GetTimestamp();
            while (stack.Count > 0)
            {
                if (token.IsCancellationRequested)
                {
                    if (silentCancellation) return null;
                    token.ThrowIfCancellationRequested();
                }
                var current = stack.Pop();
                try
                {
                    foreach (var info in new DirectoryInfo(current).EnumerateFileSystemInfos())
                    {
                        if (token.IsCancellationRequested)
                        {
                            if (silentCancellation) return null;
                            token.ThrowIfCancellationRequested();
                        }
                        FileAttributes attributes;
                        try { attributes = info.Attributes; }
                        catch (IOException) { skipped++; continue; }
                        catch (UnauthorizedAccessException) { skipped++; continue; }

                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            skipped++;
                            continue;
                        }
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            folders++;
                            stack.Push(info.FullName);
                        }
                        else
                        {
                            files++;
                            try { bytes += ((FileInfo)info).Length; }
                            catch (IOException) { skipped++; }
                            catch (UnauthorizedAccessException) { skipped++; }
                        }
                        if ((files + folders) % 128 == 0
                            && Stopwatch.GetElapsedTime(lastProgress) >= TimeSpan.FromMilliseconds(120))
                        {
                            progress?.Report(new FolderAnalysisProgress(current, files, folders, bytes));
                            lastProgress = Stopwatch.GetTimestamp();
                        }
                    }
                }
                catch (IOException) { skipped++; }
                catch (UnauthorizedAccessException) { skipped++; }
            }
            var item = new FolderAnalysisItem(root, files, folders, bytes, skipped, error);
            results.Add(item);
            progress?.Report(new FolderAnalysisProgress(root, files, folders, bytes, item));
        }

        return new FolderAnalysisReport(results, validInput - roots.Count);
    }

    public Task<FolderDiskUsageReport?> AnalyzeDiskUsageAsync(
        string targetFolderPath,
        IProgress<FolderAnalysisProgress>? progress,
        CancellationToken token,
        int maxItems = 25)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFolderPath);
        return Task.Run(() => AnalyzeDiskUsage(targetFolderPath, progress, token, maxItems));
    }

    public static IReadOnlyList<FolderDiskUsageEntry> BuildUsageBarsFromRoots(FolderAnalysisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var totalBytes = report.TotalBytes;
        return report.Roots
            .OrderByDescending(root => root.TotalBytes)
            .ThenBy(root => root.Path, StringComparer.OrdinalIgnoreCase)
            .Select(root =>
            {
                var share = totalBytes > 0 ? Math.Round(root.TotalBytes * 100.0 / totalBytes, 1) : 0.0;
                return new FolderDiskUsageEntry(
                    PinnedFolderService.GetDisplayName(root.Path),
                    root.Path,
                    root.TotalBytes,
                    root.FileCount,
                    root.SubfolderCount,
                    share,
                    IsDirectory: true,
                    CanNavigate: root.Error is null);
            })
            .ToArray();
    }

    private static FolderDiskUsageReport? AnalyzeDiskUsage(
        string targetFolderPath,
        IProgress<FolderAnalysisProgress>? progress,
        CancellationToken token,
        int maxItems)
    {
        var fullTarget = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetFolderPath));
        if (!Directory.Exists(fullTarget))
        {
            return new FolderDiskUsageReport(
                fullTarget, 0, 0, 0, 0, [], "폴더가 없거나 접근할 수 없습니다.");
        }

        long directBytes = 0, directFiles = 0, skipped = 0;
        var childDirs = new List<string>();
        try
        {
            foreach (var info in new DirectoryInfo(fullTarget).EnumerateFileSystemInfos())
            {
                if (token.IsCancellationRequested)
                    return null;

                FileAttributes attributes;
                try { attributes = info.Attributes; }
                catch (IOException) { skipped++; continue; }
                catch (UnauthorizedAccessException) { skipped++; continue; }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    skipped++;
                    continue;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    childDirs.Add(info.FullName);
                }
                else
                {
                    directFiles++;
                    try { directBytes += ((FileInfo)info).Length; }
                    catch (IOException) { skipped++; }
                    catch (UnauthorizedAccessException) { skipped++; }
                }
            }
        }
        catch (IOException ex)
        {
            return new FolderDiskUsageReport(fullTarget, 0, 0, 0, skipped, [], ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new FolderDiskUsageReport(fullTarget, 0, 0, 0, skipped, [], ex.Message);
        }

        var childResults = new List<(string Name, string Path, long Bytes, long Files, long Subfolders)>(childDirs.Count);
        long totalBytes = directBytes;
        long totalFiles = directFiles;
        long totalSubfolders = childDirs.Count;
        var lastProgress = Stopwatch.GetTimestamp();

        foreach (var childDir in childDirs)
        {
            if (token.IsCancellationRequested)
                return null;

            long files = 0, folders = 0, bytes = 0;
            var stack = new Stack<string>();
            stack.Push(childDir);

            while (stack.Count > 0)
            {
                if (token.IsCancellationRequested)
                    return null;

                var current = stack.Pop();
                try
                {
                    foreach (var info in new DirectoryInfo(current).EnumerateFileSystemInfos())
                    {
                        if (token.IsCancellationRequested)
                            return null;

                        FileAttributes attributes;
                        try { attributes = info.Attributes; }
                        catch (IOException) { skipped++; continue; }
                        catch (UnauthorizedAccessException) { skipped++; continue; }

                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            skipped++;
                            continue;
                        }

                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            folders++;
                            stack.Push(info.FullName);
                        }
                        else
                        {
                            files++;
                            try { bytes += ((FileInfo)info).Length; }
                            catch (IOException) { skipped++; }
                            catch (UnauthorizedAccessException) { skipped++; }
                        }

                        if ((files + folders) % 128 == 0
                            && Stopwatch.GetElapsedTime(lastProgress) >= TimeSpan.FromMilliseconds(120))
                        {
                            progress?.Report(new FolderAnalysisProgress(
                                current, totalFiles + files, totalSubfolders + folders, totalBytes + bytes));
                            lastProgress = Stopwatch.GetTimestamp();
                        }
                    }
                }
                catch (IOException) { skipped++; }
                catch (UnauthorizedAccessException) { skipped++; }
            }

            totalBytes += bytes;
            totalFiles += files;
            totalSubfolders += folders;
            childResults.Add((Path.GetFileName(childDir), childDir, bytes, files, folders));
        }

        var entries = new List<FolderDiskUsageEntry>(childResults.Count + (directFiles > 0 ? 1 : 0));
        foreach (var child in childResults)
        {
            var share = totalBytes > 0 ? Math.Round(child.Bytes * 100.0 / totalBytes, 1) : 0.0;
            entries.Add(new FolderDiskUsageEntry(
                child.Name, child.Path, child.Bytes, child.Files, child.Subfolders,
                share, IsDirectory: true, CanNavigate: true));
        }

        if (directFiles > 0)
        {
            var directShare = totalBytes > 0 ? Math.Round(directBytes * 100.0 / totalBytes, 1) : 0.0;
            entries.Add(new FolderDiskUsageEntry(
                "[현재 폴더 직접 파일]", fullTarget, directBytes, directFiles, 0,
                directShare, IsDirectory: false, CanNavigate: false));
        }

        var sorted = entries
            .OrderByDescending(entry => entry.TotalBytes)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (maxItems >= 2 && sorted.Count > maxItems)
        {
            var head = sorted.Take(maxItems - 1).ToList();
            var tail = sorted.Skip(maxItems - 1).ToList();
            var tailBytes = tail.Sum(item => item.TotalBytes);
            var tailFiles = tail.Sum(item => item.FileCount);
            var tailSubfolders = tail.Sum(item => item.SubfolderCount);
            var tailShare = totalBytes > 0 ? Math.Round(tailBytes * 100.0 / totalBytes, 1) : 0.0;
            head.Add(new FolderDiskUsageEntry(
                $"기타 {tail.Count:N0}개 항목",
                fullTarget,
                tailBytes,
                tailFiles,
                tailSubfolders,
                tailShare,
                IsDirectory: true,
                CanNavigate: false));
            sorted = head;
        }

        return new FolderDiskUsageReport(
            fullTarget, totalBytes, totalFiles, totalSubfolders, skipped, sorted);
    }
}
