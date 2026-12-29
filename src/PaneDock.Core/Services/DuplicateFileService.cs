using System.ComponentModel;
using System.Security.Cryptography;
using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

public sealed class DuplicateFileItem : INotifyPropertyChanged
{
    private bool _isChecked;

    public int GroupNumber { get; init; }
    public string FullPath { get; init; } = "";
    public string Name { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public long Size { get; init; }
    public DateTime ModifiedAt { get; init; }
    public string HashPrefix { get; init; } = "";
    public string SizeText => FolderAnalysisItem.FormatSize(Size);
    public string ModifiedText => ModifiedAt.ToString("yyyy-MM-dd HH:mm");

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
                return;
            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed record DuplicateFileGroup(
    int GroupNumber,
    string Sha256,
    long FileSize,
    IReadOnlyList<DuplicateFileItem> Files)
{
    public long WastedBytes => FileSize * Math.Max(0, Files.Count - 1);
}

public sealed record DuplicateScanProgress(
    string Stage,
    int FilesScanned,
    int CandidatesChecked);

public sealed record DuplicateScanReport(
    string TargetPath,
    int FilesScanned,
    int SkippedFiles,
    IReadOnlyList<DuplicateFileGroup> Groups,
    long TotalWastedBytes,
    string? Error = null);

/// <summary>
/// Finds byte-identical duplicate files using a 3-stage pipeline:
/// 1) group by file length, 2) compare 4KB head+tail sample hashes,
/// 3) compare full SHA-256 hashes without holding file locks.
/// </summary>
public sealed class DuplicateFileService
{
    public Task<DuplicateScanReport> ScanAsync(
        string rootDirectory,
        bool includeSubdirectories,
        IProgress<DuplicateScanProgress>? progress,
        CancellationToken cancellationToken) =>
        Task.Run(() => ScanCore(rootDirectory, includeSubdirectories, progress, cancellationToken), cancellationToken);

    private static DuplicateScanReport ScanCore(
        string rootDirectory,
        bool includeSubdirectories,
        IProgress<DuplicateScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
            return new DuplicateScanReport(rootDirectory, 0, 0, [], 0, "폴더를 찾을 수 없습니다.");

        var fullRoot = Path.GetFullPath(rootDirectory);
        var bySize = new Dictionary<long, List<FileInfo>>();
        var filesScanned = 0;
        var skipped = 0;

        var stack = new Stack<string>();
        stack.Push(fullRoot);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = stack.Pop();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(currentDir).EnumerateFileSystemInfos();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }

            foreach (var info in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try { attributes = info.Attributes; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    skipped++;
                    continue;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (includeSubdirectories)
                        stack.Push(info.FullName);
                    continue;
                }

                var file = (FileInfo)info;
                if (file.Length <= 0)
                    continue;

                filesScanned++;
                if (!bySize.TryGetValue(file.Length, out var bucket))
                {
                    bucket = [];
                    bySize[file.Length] = bucket;
                }
                bucket.Add(file);

                if (filesScanned % 256 == 0)
                    progress?.Report(new DuplicateScanProgress("크기 비교 중…", filesScanned, 0));
            }
        }

        var sizeCandidates = bySize.Values.Where(list => list.Count >= 2).ToList();
        var bySampleHash = new Dictionary<(long Size, string SampleHash), List<FileInfo>>();
        var candidatesChecked = 0;

        foreach (var group in sizeCandidates)
        {
            foreach (var file in group)
            {
                cancellationToken.ThrowIfCancellationRequested();
                candidatesChecked++;
                var sampleHash = TryComputeSampleHash(file.FullName, file.Length);
                if (sampleHash is null)
                {
                    skipped++;
                    continue;
                }

                var key = (file.Length, sampleHash);
                if (!bySampleHash.TryGetValue(key, out var bucket))
                {
                    bucket = [];
                    bySampleHash[key] = bucket;
                }
                bucket.Add(file);

                if (candidatesChecked % 32 == 0)
                    progress?.Report(new DuplicateScanProgress("부분 해시 비교 중…", filesScanned, candidatesChecked));
            }
        }

        var byFullHash = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
        foreach (var group in bySampleHash.Values.Where(list => list.Count >= 2))
        {
            foreach (var file in group)
            {
                cancellationToken.ThrowIfCancellationRequested();
                candidatesChecked++;
                var fullHash = TryComputeFullHash(file.FullName);
                if (fullHash is null)
                {
                    skipped++;
                    continue;
                }

                if (!byFullHash.TryGetValue(fullHash, out var bucket))
                {
                    bucket = [];
                    byFullHash[fullHash] = bucket;
                }
                bucket.Add(file);

                if (candidatesChecked % 16 == 0)
                    progress?.Report(new DuplicateScanProgress("SHA-256 검증 중…", filesScanned, candidatesChecked));
            }
        }

        var duplicateGroups = byFullHash
            .Where(pair => pair.Value.Count >= 2)
            .OrderByDescending(pair => pair.Value[0].Length * (pair.Value.Count - 1))
            .ThenByDescending(pair => pair.Value[0].Length)
            .Select((pair, index) =>
            {
                var groupNumber = index + 1;
                var hashPrefix = pair.Key.Length >= 8 ? pair.Key[..8] : pair.Key;
                var ordered = pair.Value
                    .OrderBy(f => f.LastWriteTimeUtc)
                    .ThenBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                var items = ordered.Select((file, fileIdx) => new DuplicateFileItem
                {
                    GroupNumber = groupNumber,
                    FullPath = file.FullName,
                    Name = file.Name,
                    FolderPath = file.DirectoryName ?? "",
                    Size = file.Length,
                    ModifiedAt = file.LastWriteTime,
                    HashPrefix = hashPrefix,
                    IsChecked = fileIdx > 0 // Keep oldest file unchecked by default
                }).ToArray();

                return new DuplicateFileGroup(groupNumber, pair.Key, ordered[0].Length, items);
            })
            .ToArray();

        var totalWasted = duplicateGroups.Sum(g => g.WastedBytes);
        return new DuplicateScanReport(fullRoot, filesScanned, skipped, duplicateGroups, totalWasted);
    }

    private static string? TryComputeSampleHash(string filePath, long length)
    {
        try
        {
            using var stream = new FileStream(
                filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            var buffer = new byte[4096];
            var headRead = stream.Read(buffer, 0, buffer.Length);
            sha.AppendData(buffer, 0, headRead);

            if (length > buffer.Length)
            {
                stream.Seek(-Math.Min(buffer.Length, length - headRead), SeekOrigin.End);
                var tailRead = stream.Read(buffer, 0, buffer.Length);
                sha.AppendData(buffer, 0, tailRead);
            }

            return Convert.ToHexStringLower(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? TryComputeFullHash(string filePath)
    {
        try
        {
            using var stream = new FileStream(
                filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var hash = SHA256.HashData(stream);
            return Convert.ToHexStringLower(hash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
