using System.Net.Http.Headers;
using System.Text.Json;

namespace PaneDock.Core.Services;

public sealed record ReleaseNoteInfo(
    Version Version,
    string TagName,
    string Title,
    string Notes,
    string ReleaseUrl,
    string? InstallerDownloadUrl,
    DateTimeOffset? PublishedAt);

public sealed record UpdateCheckResult(
    Version CurrentVersion,
    ReleaseNoteInfo? LatestRelease,
    IReadOnlyList<ReleaseNoteInfo> Releases,
    bool IsUpdateAvailable,
    bool Succeeded,
    string? ErrorMessage = null);

public readonly record struct UpdateDownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0
        ? Math.Clamp((double)BytesReceived / TotalBytes.Value, 0.0, 1.0)
        : null;
}

/// <summary>
/// Checks GitHub Releases asynchronously for newer PaneDock versions and release notes.
/// Never throws on network or API errors so offline usage is unaffected.
/// </summary>
public sealed class UpdateCheckService
{
    public const string ReleasesApiUrl =
        "https://api.github.com/repos/hjjeon89/PaneDock/releases?per_page=10";
    public const string ReleasesPageUrl =
        "https://github.com/hjjeon89/PaneDock/releases";
    public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(12);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);
    private const long MaxInstallerBytes = 512L * 1024 * 1024;
    private static readonly HttpClient SharedInstallerHttpClient = CreateInstallerHttpClient();

    private readonly Func<CancellationToken, Task<string>> _fetchReleasesJson;
    private readonly Func<string, CancellationToken, Task<HttpResponseMessage>> _fetchInstallerResponse;

    public UpdateCheckService()
        : this(FetchGitHubReleasesJsonAsync, FetchInstallerResponseAsync)
    {
    }

    internal UpdateCheckService(Func<CancellationToken, Task<string>> fetchReleasesJson)
        : this(fetchReleasesJson, FetchInstallerResponseAsync)
    {
    }

    internal UpdateCheckService(
        Func<CancellationToken, Task<string>> fetchReleasesJson,
        Func<string, CancellationToken, Task<HttpResponseMessage>> fetchInstallerResponse)
    {
        _fetchReleasesJson = fetchReleasesJson ?? throw new ArgumentNullException(nameof(fetchReleasesJson));
        _fetchInstallerResponse = fetchInstallerResponse ?? throw new ArgumentNullException(nameof(fetchInstallerResponse));
    }

    public static bool ShouldAutoCheck(DateTime? lastCheckUtc, DateTime utcNow)
    {
        if (lastCheckUtc is null)
            return true;
        var last = lastCheckUtc.Value.Kind == DateTimeKind.Utc
            ? lastCheckUtc.Value
            : lastCheckUtc.Value.ToUniversalTime();
        if (last > utcNow.AddMinutes(5))
            return true;
        return utcNow - last >= AutoCheckInterval;
    }

    public static bool TryParseVersion(string? raw, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var trimmed = raw.Trim();
        var start = 0;
        while (start < trimmed.Length && !char.IsAsciiDigit(trimmed[start]))
            start++;
        if (start >= trimmed.Length)
            return false;

        var end = start;
        while (end < trimmed.Length && (char.IsAsciiDigit(trimmed[end]) || trimmed[end] == '.'))
            end++;
        var numeric = trimmed[start..end].Trim('.');
        if (!Version.TryParse(numeric, out var parsed))
            return false;

        version = NormalizeVersion(parsed);
        return true;
    }

    public static Version NormalizeVersion(Version value) =>
        new(value.Major, Math.Max(0, value.Minor), Math.Max(0, value.Build));

    public static bool ShouldPromptForUpdate(
        Version currentVersion,
        Version? latestVersion,
        string? skippedVersionRaw)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        if (latestVersion is null)
            return false;

        var normalizedCurrent = NormalizeVersion(currentVersion);
        var normalizedLatest = NormalizeVersion(latestVersion);
        if (normalizedLatest <= normalizedCurrent)
            return false;

        if (TryParseVersion(skippedVersionRaw, out var skipped) && normalizedLatest <= skipped!)
            return false;

        return true;
    }

    public static bool IsTrustedInstallerDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var host = uri.Host;
        var trustedHost = string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

        return trustedHost && uri.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    public static string BuildInstallerCachePath(Version version, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(version);
        var dir = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(Path.GetTempPath(), "PaneDock-Updates")
            : baseDirectory;
        return Path.Combine(dir, $"PaneDock-Setup-V{NormalizeVersion(version)}.exe");
    }

    public async Task<string> DownloadInstallerAsync(
        string downloadUrl,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsTrustedInstallerDownloadUrl(downloadUrl))
            throw new InvalidOperationException("신뢰할 수 있는 GitHub HTTPS 설치 파일 URL이 아닙니다.");
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("저장 경로가 비어 있습니다.", nameof(destinationPath));

        var fullDestination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullDestination)!;
        Directory.CreateDirectory(directory);

        using var timeout = new CancellationTokenSource(DownloadTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        using var response = await _fetchInstallerResponse(downloadUrl, linked.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.RequestMessage?.RequestUri is { } finalUri
            && finalUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("HTTPS가 아닌 다운로드 경로로 리디렉션되어 중단했습니다.");
        }

        var totalBytes = response.Content.Headers.ContentLength;
        if (totalBytes is > MaxInstallerBytes)
            throw new InvalidDataException("설치 파일 크기가 허용 한도를 초과했습니다.");

        var partPath = fullDestination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            await using (var remoteStream = await response.Content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false))
            await using (var fileStream = new FileStream(
                partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                long totalReceived = 0;
                byte firstByte = 0;
                byte secondByte = 0;
                int bytesRead;

                while ((bytesRead = await remoteStream.ReadAsync(buffer, linked.Token).ConfigureAwait(false)) > 0)
                {
                    if (totalReceived == 0)
                        firstByte = buffer[0];
                    if (totalReceived == 0 && bytesRead >= 2)
                        secondByte = buffer[1];
                    else if (totalReceived == 1)
                        secondByte = buffer[0];

                    totalReceived += bytesRead;
                    if (totalReceived > MaxInstallerBytes)
                        throw new InvalidDataException("설치 파일 크기가 허용 한도를 초과했습니다.");

                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), linked.Token).ConfigureAwait(false);
                    progress?.Report(new UpdateDownloadProgress(totalReceived, totalBytes));
                }

                if (totalReceived < 64 || firstByte != (byte)'M' || secondByte != (byte)'Z')
                    throw new InvalidDataException("유효한 Windows 설치 파일(.exe)이 아닙니다.");

                await fileStream.FlushAsync(linked.Token).ConfigureAwait(false);
                progress?.Report(new UpdateDownloadProgress(totalReceived, totalBytes ?? totalReceived));
            }

            File.Move(partPath, fullDestination, overwrite: true);
            return fullDestination;
        }
        finally
        {
            if (File.Exists(partPath))
            {
                try { File.Delete(partPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        Version currentVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        var normalizedCurrent = NormalizeVersion(currentVersion);
        using var timeout = new CancellationTokenSource(RequestTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, timeout.Token);
        try
        {
            var json = await _fetchReleasesJson(linked.Token).ConfigureAwait(false);
            return ParseReleasesJson(json, normalizedCurrent);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(normalizedCurrent, null, [], false, false,
                "업데이트 확인이 취소되었습니다.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                   or JsonException or NotSupportedException)
        {
            return new UpdateCheckResult(normalizedCurrent, null, [], false, false,
                "GitHub에서 업데이트 정보를 불러오지 못했습니다. (" + ex.Message + ")");
        }
    }

    public static UpdateCheckResult ParseReleasesJson(string json, Version currentVersion)
    {
        var normalizedCurrent = NormalizeVersion(currentVersion);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new UpdateCheckResult(normalizedCurrent, null, [], false, false,
                "릴리스 응답이 비어 있습니다.");
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return new UpdateCheckResult(normalizedCurrent, null, [], false, false,
                "릴리스 응답 형식을 해석할 수 없습니다.");
        }

        var releases = new List<ReleaseNoteInfo>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
                continue;
            if (GetBool(element, "draft") || GetBool(element, "prerelease"))
                continue;

            var tagName = GetString(element, "tag_name") ?? "";
            var title = GetString(element, "name");
            if (!TryParseVersion(tagName, out var parsed)
                && !TryParseVersion(title, out parsed))
                continue;

            var htmlUrl = SafeHttpsUrl(GetString(element, "html_url")) ?? ReleasesPageUrl;
            var installerUrl = FindInstallerAssetUrl(element);
            var body = (GetString(element, "body") ?? "").Trim();
            DateTimeOffset? publishedAt = null;
            if (DateTimeOffset.TryParse(GetString(element, "published_at"), out var dt))
                publishedAt = dt;

            releases.Add(new ReleaseNoteInfo(
                parsed!,
                string.IsNullOrWhiteSpace(tagName) ? $"V{parsed}" : tagName,
                string.IsNullOrWhiteSpace(title) ? $"PaneDock V{parsed}" : title.Trim(),
                body,
                htmlUrl,
                installerUrl,
                publishedAt));
        }

        var ordered = releases
            .OrderByDescending(release => release.Version)
            .ToArray();
        var latest = ordered.FirstOrDefault();
        var isUpdateAvailable = latest is not null && latest.Version > normalizedCurrent;
        return new UpdateCheckResult(normalizedCurrent, latest, ordered, isUpdateAvailable, true);
    }

    private static string? FindInstallerAssetUrl(JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        string? fallbackExe = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
                continue;
            var name = GetString(asset, "name") ?? "";
            var url = GetString(asset, "browser_download_url");
            if (!IsTrustedInstallerDownloadUrl(url))
                continue;
            if (name.StartsWith("PaneDock-Setup-", StringComparison.OrdinalIgnoreCase))
                return url!.Trim();
            fallbackExe ??= url!.Trim();
        }
        return fallbackExe;
    }

    private static string? SafeHttpsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
            ? uri.AbsoluteUri
            : null;
    }

    private static bool GetBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static HttpClient CreateInstallerHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PaneDock", "1.0"));
        return client;
    }

    private static Task<HttpResponseMessage> FetchInstallerResponseAsync(string url, CancellationToken token) =>
        SharedInstallerHttpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);

    private static async Task<string> FetchGitHubReleasesJsonAsync(CancellationToken token)
    {
        using var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PaneDock", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.GetAsync(ReleasesApiUrl, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
    }
}
