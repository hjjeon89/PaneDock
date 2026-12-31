using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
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
            LatestKnownVersion = "not-a-version",
            SkippedUpdateVersion = "invalid-skip"
        });
        Assert.IsNull(invalid.LastUpdateCheckUtc);
        Assert.IsNull(invalid.LatestKnownVersion);
        Assert.IsNull(invalid.SkippedUpdateVersion);
    }

    [TestMethod]
    public void SessionStorePreservesAndSanitizesSkippedUpdateVersion()
    {
        var sanitized = WorkspaceSessionStore.Normalize(new WorkspaceSession
        {
            SkippedUpdateVersion = "PaneDockV1.5.0"
        });
        Assert.AreEqual("1.5.0", sanitized.SkippedUpdateVersion);
    }

    [TestMethod]
    public void ShouldPromptForUpdateHandlesNewerCurrentOlderAndSkippedVersions()
    {
        var current = new Version(1, 4, 2);

        Assert.IsTrue(UpdateCheckService.ShouldPromptForUpdate(current, new Version(1, 4, 3), null));
        Assert.IsTrue(UpdateCheckService.ShouldPromptForUpdate(current, new Version(1, 5, 0), "1.4.3"));

        Assert.IsFalse(UpdateCheckService.ShouldPromptForUpdate(current, null, null));
        Assert.IsFalse(UpdateCheckService.ShouldPromptForUpdate(current, new Version(1, 4, 2), null));
        Assert.IsFalse(UpdateCheckService.ShouldPromptForUpdate(current, new Version(1, 4, 1), null));
        Assert.IsFalse(UpdateCheckService.ShouldPromptForUpdate(current, new Version(1, 5, 0), "1.5.0"));
        Assert.IsFalse(UpdateCheckService.ShouldPromptForUpdate(current, new Version(1, 5, 0), "PaneDockV1.6.0"));
    }

    [TestMethod]
    public void IsTrustedInstallerDownloadUrlAllowsOnlyHttpsGitHubExeAssets()
    {
        Assert.IsTrue(UpdateCheckService.IsTrustedInstallerDownloadUrl(
            "https://github.com/hjjeon89/PaneDock/releases/download/PaneDockV1.5.0/PaneDock-Setup-V1.5.0.exe"));
        Assert.IsTrue(UpdateCheckService.IsTrustedInstallerDownloadUrl(
            "https://objects.githubusercontent.com/github-production-release-asset-123/PaneDock-Setup-V1.5.0.exe"));

        Assert.IsFalse(UpdateCheckService.IsTrustedInstallerDownloadUrl(null));
        Assert.IsFalse(UpdateCheckService.IsTrustedInstallerDownloadUrl(
            "http://github.com/hjjeon89/PaneDock/releases/download/PaneDockV1.5.0/PaneDock-Setup-V1.5.0.exe"));
        Assert.IsFalse(UpdateCheckService.IsTrustedInstallerDownloadUrl(
            "https://evil.example.com/PaneDock-Setup-V1.5.0.exe"));
        Assert.IsFalse(UpdateCheckService.IsTrustedInstallerDownloadUrl(
            "https://github.com/hjjeon89/PaneDock/archive/refs/tags/V1.5.0.zip"));
    }

    [TestMethod]
    public async Task DownloadInstallerAsyncWritesVerifiedPeFileAndReportsProgress()
    {
        var payload = new byte[128];
        payload[0] = (byte)'M';
        payload[1] = (byte)'Z';
        payload[127] = 0x42;

        var tempDir = Path.Combine(Path.GetTempPath(), "PaneDock-UpdateTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new UpdateCheckService(
                _ => Task.FromResult("[]"),
                (url, _) =>
                {
                    var response = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(payload)
                        {
                            Headers = { ContentLength = payload.Length }
                        },
                        RequestMessage = new HttpRequestMessage(HttpMethod.Get, url)
                    };
                    return Task.FromResult(response);
                });

            var destPath = UpdateCheckService.BuildInstallerCachePath(new Version(1, 5, 0), tempDir);
            var reports = new List<UpdateDownloadProgress>();
            var progress = new SyncProgress<UpdateDownloadProgress>(reports.Add);

            var saved = await service.DownloadInstallerAsync(
                "https://github.com/hjjeon89/PaneDock/releases/download/PaneDockV1.5.0/PaneDock-Setup-V1.5.0.exe",
                destPath,
                progress);

            Assert.AreEqual(Path.GetFullPath(destPath), saved);
            Assert.IsTrue(File.Exists(saved));
            CollectionAssert.AreEqual(payload, await File.ReadAllBytesAsync(saved));
            Assert.IsTrue(reports.Count >= 1);
            Assert.AreEqual(payload.Length, reports[^1].BytesReceived);
            Assert.AreEqual(1.0, reports[^1].Fraction);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestMethod]
    public async Task DownloadInstallerAsyncRejectsNonPePayloadAndCleansUpPartFile()
    {
        var badPayload = System.Text.Encoding.UTF8.GetBytes("<html>not an executable</html>");
        var tempDir = Path.Combine(Path.GetTempPath(), "PaneDock-UpdateTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new UpdateCheckService(
                _ => Task.FromResult("[]"),
                (url, _) =>
                {
                    var response = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(badPayload),
                        RequestMessage = new HttpRequestMessage(HttpMethod.Get, url)
                    };
                    return Task.FromResult(response);
                });

            var destPath = UpdateCheckService.BuildInstallerCachePath(new Version(1, 5, 0), tempDir);
            await Assert.ThrowsExceptionAsync<InvalidDataException>(() =>
                service.DownloadInstallerAsync(
                    "https://github.com/hjjeon89/PaneDock/releases/download/PaneDockV1.5.0/PaneDock-Setup-V1.5.0.exe",
                    destPath));

            Assert.IsFalse(File.Exists(destPath));
            Assert.AreEqual(0, Directory.GetFiles(tempDir).Length);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
