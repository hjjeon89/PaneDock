using System.IO.Compression;
using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

public sealed record ZipArchiveEntryInfo(
    string FullName,
    bool IsDirectory,
    long UncompressedSize,
    long CompressedSize,
    DateTime LastWriteTime)
{
    public string DisplayUncompressedSize =>
        IsDirectory ? "폴더" : FolderAnalysisItem.FormatSize(UncompressedSize);

    public string DisplayCompressedSize =>
        IsDirectory ? "—" : FolderAnalysisItem.FormatSize(CompressedSize);
}

public sealed record ZipArchiveSummary(
    string ArchivePath,
    int FileCount,
    int DirectoryCount,
    long TotalUncompressedBytes,
    long TotalCompressedBytes,
    IReadOnlyList<ZipArchiveEntryInfo> Entries,
    bool IsTruncated)
{
    public int CompressionPercent =>
        TotalUncompressedBytes > 0
            ? (int)Math.Clamp(
                Math.Round((1.0 - (double)TotalCompressedBytes / TotalUncompressedBytes) * 100.0),
                0, 100)
            : 0;
}

public sealed record ZipOperationResult(
    bool Succeeded,
    string OutputPath,
    int ProcessedCount,
    int SkippedCount,
    string? Error = null);

/// <summary>
/// Provides safe, non-overwriting ZIP compression, extraction (with Zip Slip
/// protection), and non-locking archive inspection using <c>System.IO.Compression</c>.
/// </summary>
public static class ZipArchiveService
{
    public static bool IsZipFile(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase);

    public static string SuggestArchivePath(IReadOnlyList<string> sourcePaths, string destinationDirectory)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

        string baseName;
        if (sourcePaths.Count == 1)
        {
            var single = Path.TrimEndingDirectorySeparator(sourcePaths[0]);
            if (Directory.Exists(single))
            {
                baseName = Path.GetFileName(single);
            }
            else
            {
                var withoutExt = Path.GetFileNameWithoutExtension(single);
                baseName = string.IsNullOrWhiteSpace(withoutExt) ? Path.GetFileName(single) : withoutExt;
            }
        }
        else
        {
            baseName = Path.GetFileName(Path.TrimEndingDirectorySeparator(destinationDirectory));
        }

        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "archive";

        return ResolveNonOverwritingFilePath(Path.Combine(destinationDirectory, baseName + ".zip"));
    }

    public static string SuggestExtractFolderPath(string archivePath, string destinationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

        var baseName = Path.GetFileNameWithoutExtension(archivePath);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "extracted";

        return ResolveNonOverwritingDirectoryPath(Path.Combine(destinationDirectory, baseName));
    }

    public static string ResolveNonOverwritingFilePath(string targetPath)
    {
        if (!File.Exists(targetPath))
            return targetPath;

        var dir = Path.GetDirectoryName(targetPath) ?? "";
        var stem = Path.GetFileNameWithoutExtension(targetPath);
        var ext = Path.GetExtension(targetPath);
        for (var i = 2; i < 10_000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate))
                return candidate;
        }
        return Path.Combine(dir, $"{stem} ({Guid.NewGuid():N}){ext}");
    }

    public static string ResolveNonOverwritingDirectoryPath(string targetDirectory)
    {
        if (!Directory.Exists(targetDirectory) && !File.Exists(targetDirectory))
            return targetDirectory;

        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(targetDirectory)) ?? "";
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(targetDirectory));
        for (var i = 2; i < 10_000; i++)
        {
            var candidate = Path.Combine(parent, $"{name} ({i})");
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
                return candidate;
        }
        return Path.Combine(parent, $"{name} ({Guid.NewGuid():N})");
    }

    /// <summary>
    /// Resolves an archive entry path inside <paramref name="destinationRoot"/> and
    /// throws <see cref="InvalidDataException"/> on path traversal (Zip Slip) attempts.
    /// </summary>
    public static string ResolveSafeExtractPath(string destinationRoot, string entryFullName)
    {
        if (string.IsNullOrWhiteSpace(entryFullName))
            throw new InvalidDataException("압축 항목 경로가 비어 있습니다.");

        var normalizedRoot = Path.GetFullPath(destinationRoot);
        if (!normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
            normalizedRoot += Path.DirectorySeparatorChar;

        var sanitized = entryFullName.Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .TrimEnd(Path.DirectorySeparatorChar);

        if (string.IsNullOrWhiteSpace(sanitized)
            || Path.IsPathRooted(sanitized)
            || sanitized.Contains(':', StringComparison.Ordinal))
            throw new InvalidDataException($"안전하지 않은 압축 경로입니다: {entryFullName}");

        var combined = Path.GetFullPath(Path.Combine(normalizedRoot, sanitized));
        if (!combined.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"압축 경로가 대상 폴더를 벗어납니다: {entryFullName}");

        return combined;
    }

    public static ZipArchiveSummary Inspect(
        string archivePath, int maxEntries = 500, CancellationToken cancellationToken = default)
    {
        using var stream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

        var fileCount = 0;
        var dirCount = 0;
        long totalUncompressed = 0;
        long totalCompressed = 0;
        var collected = new List<ZipArchiveEntryInfo>(Math.Min(maxEntries, archive.Entries.Count));

        foreach (var entry in archive.Entries.OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var isDir = string.IsNullOrEmpty(entry.Name)
                        && (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'));
            if (isDir)
            {
                dirCount++;
            }
            else
            {
                fileCount++;
                totalUncompressed += entry.Length;
                totalCompressed += entry.CompressedLength;
            }

            if (collected.Count < maxEntries)
            {
                collected.Add(new ZipArchiveEntryInfo(
                    entry.FullName,
                    isDir,
                    entry.Length,
                    entry.CompressedLength,
                    entry.LastWriteTime.LocalDateTime));
            }
        }

        return new ZipArchiveSummary(
            archivePath,
            fileCount,
            dirCount,
            totalUncompressed,
            totalCompressed,
            collected,
            archive.Entries.Count > maxEntries);
    }

    public static Task<ZipOperationResult> CompressAsync(
        IReadOnlyList<string> sourcePaths,
        string destinationZipPath,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => CompressCore(sourcePaths, destinationZipPath, cancellationToken), cancellationToken);

    private static ZipOperationResult CompressCore(
        IReadOnlyList<string> sourcePaths,
        string destinationZipPath,
        CancellationToken cancellationToken)
    {
        if (sourcePaths is null || sourcePaths.Count == 0)
            return new ZipOperationResult(false, destinationZipPath, 0, 0, "압축할 항목이 없습니다.");

        var fullDestZip = Path.GetFullPath(destinationZipPath);
        var destDir = Path.GetDirectoryName(fullDestZip);
        if (string.IsNullOrWhiteSpace(destDir))
            return new ZipOperationResult(false, fullDestZip, 0, 0, "대상 폴더를 확인할 수 없습니다.");

        Directory.CreateDirectory(destDir);
        var tempZip = fullDestZip + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var processed = 0;
        var skipped = 0;

        try
        {
            using (var stream = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                var usedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var rawSource in sourcePaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(rawSource))
                        continue;

                    var fullSource = Path.GetFullPath(rawSource);
                    if (string.Equals(fullSource, fullDestZip, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(fullSource, tempZip, StringComparison.OrdinalIgnoreCase))
                    {
                        skipped++;
                        continue;
                    }

                    if (File.Exists(fullSource))
                    {
                        var entryName = EnsureUniqueEntryName(usedEntryNames, Path.GetFileName(fullSource));
                        AddFileEntry(archive, fullSource, entryName, cancellationToken);
                        processed++;
                    }
                    else if (Directory.Exists(fullSource))
                    {
                        var rootName = Path.GetFileName(Path.TrimEndingDirectorySeparator(fullSource));
                        if (string.IsNullOrWhiteSpace(rootName))
                            rootName = "folder";
                        rootName = EnsureUniqueEntryName(usedEntryNames, rootName);

                        AddDirectoryRecursive(
                            archive,
                            fullSource,
                            rootName,
                            fullDestZip,
                            tempZip,
                            ref processed,
                            ref skipped,
                            cancellationToken);
                    }
                    else
                    {
                        skipped++;
                    }
                }
            }

            File.Move(tempZip, fullDestZip, overwrite: false);
            return new ZipOperationResult(true, fullDestZip, processed, skipped);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempZip);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException or InvalidDataException)
        {
            TryDeleteFile(tempZip);
            return new ZipOperationResult(false, fullDestZip, processed, skipped, ex.Message);
        }
    }

    private static void AddDirectoryRecursive(
        ZipArchive archive,
        string rootDirectory,
        string archivePrefix,
        string fullDestZip,
        string tempZip,
        ref int processed,
        ref int skipped,
        CancellationToken cancellationToken)
    {
        var stack = new Stack<string>();
        stack.Push(rootDirectory);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = stack.Pop();
            var relativeDir = Path.GetRelativePath(rootDirectory, currentDir);
            var entryPrefix = relativeDir == "."
                ? archivePrefix
                : archivePrefix + "/" + relativeDir.Replace('\\', '/');

            string[] subDirs;
            string[] files;
            try
            {
                subDirs = Directory.GetDirectories(currentDir);
                files = Directory.GetFiles(currentDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }

            if (subDirs.Length == 0 && files.Length == 0)
            {
                archive.CreateEntry(entryPrefix.TrimEnd('/') + "/");
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fullFile = Path.GetFullPath(file);
                if (string.Equals(fullFile, fullDestZip, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fullFile, tempZip, StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    continue;
                }

                try
                {
                    var entryName = entryPrefix.TrimEnd('/') + "/" + Path.GetFileName(file);
                    AddFileEntry(archive, fullFile, entryName, cancellationToken);
                    processed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }

            foreach (var subDir in subDirs)
                stack.Push(subDir);
        }
    }

    private static void AddFileEntry(
        ZipArchive archive, string filePath, string entryName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var info = new FileInfo(filePath);
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        entry.LastWriteTime = info.LastWriteTime;

        using var source = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = entry.Open();
        source.CopyTo(target);
    }

    private static string EnsureUniqueEntryName(HashSet<string> used, string candidate)
    {
        if (used.Add(candidate))
            return candidate;

        var stem = Path.GetFileNameWithoutExtension(candidate);
        var ext = Path.GetExtension(candidate);
        for (var i = 2; i < 10_000; i++)
        {
            var next = $"{stem} ({i}){ext}";
            if (used.Add(next))
                return next;
        }
        return candidate;
    }

    public static Task<ZipOperationResult> ExtractAsync(
        string archivePath,
        string destinationDirectory,
        bool createSubfolder,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => ExtractCore(archivePath, destinationDirectory, createSubfolder, cancellationToken), cancellationToken);

    private static ZipOperationResult ExtractCore(
        string archivePath,
        string destinationDirectory,
        bool createSubfolder,
        CancellationToken cancellationToken)
    {
        var targetRoot = createSubfolder
            ? SuggestExtractFolderPath(archivePath, destinationDirectory)
            : Path.GetFullPath(destinationDirectory);

        var processed = 0;
        var skipped = 0;

        try
        {
            Directory.CreateDirectory(targetRoot);

            using var stream = new FileStream(
                archivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var safePath = ResolveSafeExtractPath(targetRoot, entry.FullName);
                var isDir = string.IsNullOrEmpty(entry.Name)
                            && (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'));
                if (isDir)
                {
                    Directory.CreateDirectory(safePath);
                    continue;
                }

                var parentDir = Path.GetDirectoryName(safePath);
                if (!string.IsNullOrWhiteSpace(parentDir))
                    Directory.CreateDirectory(parentDir);

                var outputFile = createSubfolder ? safePath : ResolveNonOverwritingFilePath(safePath);
                using (var entryStream = entry.Open())
                using (var fileStream = new FileStream(outputFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    entryStream.CopyTo(fileStream);
                }

                var lastWrite = entry.LastWriteTime.LocalDateTime;
                if (lastWrite.Year is >= 1980 and <= 2100)
                {
                    try { File.SetLastWriteTime(outputFile, lastWrite); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
                    {
                        // Ignore invalid metadata timestamps from third-party archives.
                    }
                }

                processed++;
            }

            return new ZipOperationResult(true, targetRoot, processed, skipped);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return new ZipOperationResult(false, targetRoot, processed, skipped, ex.Message);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp archive.
        }
    }
}
