using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PaneDock.Core.Services;

public enum FilePreviewKind
{
    None,
    Unsupported,
    Image,
    Text,
    Archive,
    TooLarge,
    Error
}

public sealed record FilePreviewContent(
    FilePreviewKind Kind,
    string FilePath,
    string FileName,
    long FileSize,
    DateTime ModifiedAt,
    string? TextContent = null,
    bool IsTruncated = false,
    string? Message = null,
    ZipArchiveSummary? ArchiveSummary = null,
    bool IsTailMode = false,
    bool CanPrettyPrintJson = false);

/// <summary>
/// Reads lightweight text and image file previews off the UI thread without
/// holding exclusive locks on the target file.
/// </summary>
public static class FilePreviewService
{
    public const int MaxTextPreviewBytes = 128 * 1024;
    public const long MaxImagePreviewBytes = 25 * 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico", ".tif", ".tiff"
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".log", ".json", ".jsonl", ".xml", ".xaml", ".yaml", ".yml",
        ".csv", ".tsv", ".ini", ".cfg", ".conf", ".config", ".toml", ".props", ".targets",
        ".csproj", ".sln", ".slnx", ".cs", ".fs", ".vb", ".cpp", ".c", ".h", ".hpp",
        ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx", ".css", ".scss", ".html", ".htm",
        ".svg", ".py", ".rb", ".go", ".rs", ".java", ".kt", ".swift", ".sql",
        ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".sh", ".bash", ".zsh",
        ".gitignore", ".gitattributes", ".editorconfig", ".env", ".reg"
    };

    private static readonly HashSet<string> ExtensionlessTextNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "README", "LICENSE", "NOTICE", "CHANGELOG", "Dockerfile", "Makefile", "Procfile"
    };

    public static bool IsImageExtension(string? extension) =>
        !string.IsNullOrWhiteSpace(extension) && ImageExtensions.Contains(extension);

    public static bool IsTextFile(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        if (!string.IsNullOrWhiteSpace(ext) && TextExtensions.Contains(ext))
            return true;

        var name = Path.GetFileName(filePath);
        return ExtensionlessTextNames.Contains(name);
    }

    public static Task<FilePreviewContent> LoadPreviewAsync(
        string filePath,
        CancellationToken cancellationToken,
        bool tailMode = false,
        bool prettyPrintJson = false) =>
        Task.Run(() => LoadPreviewCore(filePath, cancellationToken, tailMode, prettyPrintJson), cancellationToken);

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 65536,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static FilePreviewContent LoadPreviewCore(
        string filePath,
        CancellationToken cancellationToken,
        bool tailMode,
        bool prettyPrintJson)
    {
        var name = Path.GetFileName(filePath);
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists)
            {
                return new FilePreviewContent(
                    FilePreviewKind.Error, filePath, name, 0, default,
                    Message: "파일을 찾을 수 없습니다.");
            }

            var ext = info.Extension;
            if (IsImageExtension(ext))
            {
                if (info.Length > MaxImagePreviewBytes)
                {
                    return new FilePreviewContent(
                        FilePreviewKind.TooLarge, filePath, name, info.Length, info.LastWriteTime,
                        Message: $"이미지 크기가 너무 큽니다 ({info.Length:N0} B · 최대 25 MB).");
                }

                return new FilePreviewContent(
                    FilePreviewKind.Image, filePath, name, info.Length, info.LastWriteTime);
            }

            if (ZipArchiveService.IsZipFile(filePath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var summary = ZipArchiveService.Inspect(filePath, maxEntries: 500, cancellationToken);
                    return new FilePreviewContent(
                        FilePreviewKind.Archive,
                        filePath,
                        name,
                        info.Length,
                        info.LastWriteTime,
                        IsTruncated: summary.IsTruncated,
                        ArchiveSummary: summary);
                }
                catch (InvalidDataException)
                {
                    return new FilePreviewContent(
                        FilePreviewKind.Error, filePath, name, info.Length, info.LastWriteTime,
                        Message: "유효한 ZIP 압축 파일이 아니거나 손상되었습니다.");
                }
            }

            if (!IsTextFile(filePath))
            {
                return new FilePreviewContent(
                    FilePreviewKind.Unsupported, filePath, name, info.Length, info.LastWriteTime,
                    Message: "텍스트·코드·이미지·ZIP 파일만 빠른 미리보기를 지원합니다.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            var isTail = tailMode && info.Length > MaxTextPreviewBytes;
            if (isTail)
                stream.Seek(-MaxTextPreviewBytes, SeekOrigin.End);

            var buffer = new byte[MaxTextPreviewBytes + 1];
            var totalRead = 0;
            while (totalRead < buffer.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                if (read == 0)
                    break;
                totalRead += read;
            }

            var inspectLength = Math.Min(totalRead, 4096);
            for (var i = 0; i < inspectLength; i++)
            {
                if (buffer[i] == 0)
                {
                    return new FilePreviewContent(
                        FilePreviewKind.Unsupported, filePath, name, info.Length, info.LastWriteTime,
                        Message: "바이너리 파일은 텍스트 미리보기를 지원하지 않습니다.");
                }
            }

            var isTruncated = isTail || totalRead > MaxTextPreviewBytes;
            var decodeLength = Math.Min(totalRead, MaxTextPreviewBytes);
            using var memory = new MemoryStream(buffer, 0, decodeLength, writable: false);
            using var reader = new StreamReader(memory, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            if (isTail)
            {
                var firstNewLine = text.IndexOf('\n');
                if (firstNewLine >= 0 && firstNewLine + 1 < text.Length)
                    text = text[(firstNewLine + 1)..];
            }

            var isJson = string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase);
            var canPrettyPrintJson = isJson && !isTruncated;
            if (prettyPrintJson && canPrettyPrintJson && !string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    text = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions
                    {
                        WriteIndented = true
                    });
                }
                catch (JsonException)
                {
                    // Keep raw text when JSON is invalid or comments/trailing commas exist.
                }
            }

            return new FilePreviewContent(
                FilePreviewKind.Text,
                filePath,
                name,
                info.Length,
                info.LastWriteTime,
                TextContent: text,
                IsTruncated: isTruncated,
                IsTailMode: isTail,
                CanPrettyPrintJson: canPrettyPrintJson);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            return new FilePreviewContent(
                FilePreviewKind.Error, filePath, name, 0, default,
                Message: $"미리보기를 읽을 수 없습니다: {ex.Message}");
        }
    }
}
