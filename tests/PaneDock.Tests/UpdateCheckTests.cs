using System.Net.Http;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class UpdateCheckTests
{
    [TestMethod]
    public void ParsesGitHubTagAndSemanticVersions()
    {
        Assert.IsTrue(UpdateCheckService.TryParseVersion("PaneDockV1.2.0", out var v1));
        Assert.AreEqual(new Version(1, 2, 0), v1);

        Assert.IsTrue(UpdateCheckService.TryParseVersion("v1.1.2-rc1", out var v2));
        Assert.AreEqual(new Version(1, 1, 2), v2);

        Assert.IsTrue(UpdateCheckService.TryParseVersion("2.0", out var v3));
        Assert.AreEqual(new Version(2, 0, 0), v3);

        Assert.IsFalse(UpdateCheckService.TryParseVersion("latest", out _));
        Assert.IsFalse(UpdateCheckService.TryParseVersion("", out _));
    }

    [TestMethod]
    public void ParsesReleasesJsonIgnoresDraftsAndUnsafeUrls()
    {
        const string json = """
        [
          {
            "tag_name": "PaneDockV1.3.0-draft",
            "name": "Draft",
            "draft": true,
            "prerelease": false,
            "html_url": "https://github.com/hjjeon89/PaneDock/releases/tag/draft",
            "body": "draft notes"
          },
          {
            "tag_name": "PaneDockV1.2.5-beta",
            "name": "Beta",
            "draft": false,
            "prerelease": true,
            "html_url": "https://github.com/hjjeon89/PaneDock/releases/tag/beta",
            "body": "beta notes"
          },
          {
            "tag_name": "PaneDockV1.2.1",
            "name": "PaneDock V1.2.1",
            "draft": false,
            "prerelease": false,
            "html_url": "https://github.com/hjjeon89/PaneDock/releases/tag/PaneDockV1.2.1",
            "published_at": "2026-12-18T01:00:00Z",
            "body": "Bug fixes and polish",
            "assets": [
              {
                "name": "PaneDock-Setup-V1.2.1.exe",
                "browser_download_url": "https://github.com/hjjeon89/PaneDock/releases/download/PaneDockV1.2.1/PaneDock-Setup-V1.2.1.exe"
              }
            ]
          },
          {
            "tag_name": "PaneDockV1.0.0",
            "name": "PaneDock V1.0.0",
            "draft": false,
            "prerelease": false,
            "html_url": "http://insecure.example.com/release",
            "body": "Initial release"
          }
        ]
        """;

        var result = UpdateCheckService.ParseReleasesJson(json, new Version(1, 2, 0));
        Assert.IsTrue(result.Succeeded);
        Assert.IsTrue(result.IsUpdateAvailable);
        Assert.AreEqual(2, result.Releases.Count);
        Assert.IsNotNull(result.LatestRelease);
        Assert.AreEqual(new Version(1, 2, 1), result.LatestRelease.Version);
        Assert.AreEqual("https://github.com/hjjeon89/PaneDock/releases/download/PaneDockV1.2.1/PaneDock-Setup-V1.2.1.exe",
            result.LatestRelease.InstallerDownloadUrl);
        Assert.AreEqual(UpdateCheckService.ReleasesPageUrl, result.Releases[1].ReleaseUrl,
            "Non-HTTPS release URLs must fall back to the official HTTPS releases page.");
    }

    [TestMethod]
    public async Task NetworkFailuresReturnGracefulOfflineResult()
    {
        var service = new UpdateCheckService(_ => throw new HttpRequestException("offline"));
        var result = await service.CheckForUpdatesAsync(new Version(1, 2, 0), CancellationToken.None);

        Assert.IsFalse(result.Succeeded);
        Assert.IsFalse(result.IsUpdateAvailable);
        Assert.IsNotNull(result.ErrorMessage);
    }

    [TestMethod]
    public void AutoCheckRespectsIntervalAndMergesHistoryWithRemote()
    {
        var now = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
        Assert.IsTrue(UpdateCheckService.ShouldAutoCheck(null, now));
        Assert.IsFalse(UpdateCheckService.ShouldAutoCheck(now.AddHours(-6), now));
        Assert.IsTrue(UpdateCheckService.ShouldAutoCheck(now.AddHours(-12), now));

        var current = UpdateHistoryCatalog.Entries[0].Version;
        var nextVersion = new Version(current.Major, current.Minor + 1, 0);
        var remote = new UpdateCheckResult(
            current,
            new ReleaseNoteInfo(nextVersion, $"PaneDockV{nextVersion}", $"V{nextVersion}",
                "Remote release notes", UpdateCheckService.ReleasesPageUrl, null,
                new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero)),
            [
                new ReleaseNoteInfo(nextVersion, $"PaneDockV{nextVersion}", $"V{nextVersion}",
                    "Remote release notes", UpdateCheckService.ReleasesPageUrl, null,
                    new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero))
            ],
            IsUpdateAvailable: true,
            Succeeded: true);

        var summary = UpdateHistoryCatalog.BuildSummaryText(current, remote);
        StringAssert.Contains(summary, $"V{nextVersion}");
        StringAssert.Contains(summary, "[새 버전]");
        StringAssert.Contains(summary, "Remote release notes");
        StringAssert.Contains(summary, $"V{current}");
        StringAssert.Contains(summary, "[현재 버전]");
        Assert.IsFalse(summary.Contains("V1.0.0", StringComparison.Ordinal),
            "Summary should show at most the 5 most recent versions.");
    }

    [TestMethod]
    public void SessionStorePreservesAndSanitizesUpdateMetadata()
    {
        var sanitized = WorkspaceSessionStore.Normalize(new WorkspaceSession
        {
            LastUpdateCheckUtc = new DateTime(2026, 12, 17, 4, 0, 0, DateTimeKind.Utc),
            LatestKnownVersion = "PaneDockV1.2.0"
        });
        Assert.AreEqual(new DateTime(2026, 12, 17, 4, 0, 0, DateTimeKind.Utc), sanitized.LastUpdateCheckUtc);
        Assert.AreEqual("1.2.0", sanitized.LatestKnownVersion);

        var invalid = WorkspaceSessionStore.Normalize(new WorkspaceSession
        {
            LastUpdateCheckUtc = new DateTime(1999, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            LatestKnownVersion = "not-a-version"
        });
        Assert.IsNull(invalid.LastUpdateCheckUtc);
        Assert.IsNull(invalid.LatestKnownVersion);
    }
}
