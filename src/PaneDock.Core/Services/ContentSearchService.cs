using System.Text;
using System.Text.RegularExpressions;

namespace PaneDock.Core.Services;

public sealed record ContentSearchOptions(
    string Query,
    bool IncludeSubdirectories = true,
    bool MatchCase = false,
    bool UseRegex = false,
    string ExtensionFilter = "",
    int MaxMatches = 1000,
    long MaxFileBytes = 10 * 1024 * 1024);

public sealed record ContentSearchMatch(
    string FilePath,
    string FileName,
    string FolderPath,
    int LineNumber,
    string LineText);

public sealed record ContentSearchProgress(
    int FilesScanned,
    int MatchesFound,
    IReadOnlyList<ContentSearchMatch> NewMatches);

public sealed record ContentSearchSummary(
    int FilesScanned,
    int MatchesFound,
    int SkippedFiles,
    bool LimitReached,
    string? Error = null);

/// <summary>
/// Searches text, code, and log files inside a directory for matching lines
/// without holding exclusive file locks and skipping binary files automatically.
/// </summary>
public sealed class ContentSearchService
{
    public Task<ContentSearchSummary> SearchAsync(
        string rootDirectory,
        ContentSearchOptions options,
        IProgress<ContentSearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run(
            () => SearchCore(rootDirectory, options, progress, cancellationToken),
            cancellationToken);
    }

    private static ContentSearchSummary SearchCore(
        string rootDirectory,
        ContentSearchOptions options,
        IProgress<ContentSearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.Query))
            return new ContentSearchSummary(0, 0, 0, false, "검색할 내용을 입력하세요.");

        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
            return new ContentSearchSummary(0, 0, 0, false, "검색할 폴더를 찾을 수 없습니다.");

        Regex? regex = null;
        if (options.UseRegex)
        {
            var regexOptions = options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
            try
            {
                regex = new Regex(options.Query, regexOptions, TimeSpan.FromMilliseconds(250));
            }
            catch (ArgumentException ex)
            {
                return new ContentSearchSummary(0, 0, 0, false, $"정규식 문법 오류: {ex.Message}");
            }
        }

        var extensions = ParseExtensions(options.ExtensionFilter);
        var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var maxMatches = Math.Max(1, options.MaxMatches);

        var filesScanned = 0;
        var matchesFound = 0;
        var skippedFiles = 0;
        var limitReached = false;
        var batch = new List<ContentSearchMatch>(32);
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(rootDirectory));

        while (stack.Count > 0 && !limitReached)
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
                skippedFiles++;
                continue;
            }

            foreach (var info in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try { attributes = info.Attributes; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skippedFiles++;
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    skippedFiles++;
                    continue;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (options.IncludeSubdirectories)
                        stack.Push(info.FullName);
                    continue;
                }

                if (extensions is not null && !extensions.Contains(info.Extension))
                    continue;

                var fileInfo = (FileInfo)info;
                if (fileInfo.Length <= 0 || fileInfo.Length > options.MaxFileBytes)
                {
                    skippedFiles++;
                    continue;
                }

                filesScanned++;
                try
                {
                    using var stream = new FileStream(
                        fileInfo.FullName,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);

                    if (LooksBinary(stream))
                    {
                        skippedFiles++;
                        continue;
                    }

                    stream.Position = 0;
                    using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    var lineNumber = 0;
                    while (reader.ReadLine() is { } line)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        lineNumber++;

                        var matched = regex is not null
                            ? regex.IsMatch(line)
                            : line.Contains(options.Query, comparison);

                        if (!matched)
                            continue;

                        var trimmed = line.Trim();
                        if (trimmed.Length > 240)
                            trimmed = trimmed[..240] + "…";

                        batch.Add(new ContentSearchMatch(
                            fileInfo.FullName,
                            fileInfo.Name,
                            fileInfo.DirectoryName ?? currentDir,
                            lineNumber,
                            trimmed));
                        matchesFound++;

                        if (batch.Count >= 25)
                        {
                            progress?.Report(new ContentSearchProgress(filesScanned, matchesFound, batch.ToArray()));
                            batch.Clear();
                        }

                        if (matchesFound >= maxMatches)
                        {
                            limitReached = true;
                            break;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (RegexMatchTimeoutException)
                {
                    skippedFiles++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    skippedFiles++;
                }

                if (limitReached)
                    break;
            }
        }

        if (batch.Count > 0)
            progress?.Report(new ContentSearchProgress(filesScanned, matchesFound, batch.ToArray()));

        return new ContentSearchSummary(filesScanned, matchesFound, skippedFiles, limitReached);
    }

    private static bool LooksBinary(Stream stream)
    {
        var probe = new byte[4096];
        var read = stream.Read(probe, 0, probe.Length);
        for (var i = 0; i < read; i++)
        {
            if (probe[i] == 0)
                return true;
        }
        return false;
    }

    private static HashSet<string>? ParseExtensions(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = raw.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            var ext = part.TrimStart('*');
            if (!ext.StartsWith('.'))
                ext = "." + ext;
            if (ext.Length > 1)
                set.Add(ext);
        }
        return set.Count > 0 ? set : null;
    }
}
