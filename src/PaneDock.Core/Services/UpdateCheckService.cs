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

    private readonly Func<CancellationToken, Task<string>> _fetchReleasesJson;

    public UpdateCheckService()
        : this(FetchGitHubReleasesJsonAsync)
    {
    }

    internal UpdateCheckService(Func<CancellationToken, Task<string>> fetchReleasesJson)
    {
        _fetchReleasesJson = fetchReleasesJson ?? throw new ArgumentNullException(nameof(fetchReleasesJson));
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
            var url = SafeHttpsUrl(GetString(asset, "browser_download_url"));
            if (url is null || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                continue;
            if (name.StartsWith("PaneDock-Setup-", StringComparison.OrdinalIgnoreCase))
                return url;
            fallbackExe ??= url;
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
