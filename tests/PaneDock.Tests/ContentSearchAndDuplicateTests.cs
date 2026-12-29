using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.Tests;

[TestClass]
public sealed class ContentSearchAndDuplicateTests
{
    [TestMethod]
    public async Task ContentSearchService_SearchesTextRegexExtensionsAndSkipsBinary()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-GrepTests-" + Guid.NewGuid().ToString("N"));
        var sub = Path.Combine(root, "logs");
        Directory.CreateDirectory(sub);

        try
        {
            File.WriteAllText(Path.Combine(root, "app.cs"), "var token = 42;\n// Error: timeout\n");
            File.WriteAllText(Path.Combine(sub, "today.log"), "INFO ok\nERROR: disk full\n");
            File.WriteAllBytes(Path.Combine(root, "data.bin"), [0x45, 0x52, 0x52, 0x00, 0x4F, 0x52]);

            var service = new ContentSearchService();

            var plain = await service.SearchAsync(
                root,
                new ContentSearchOptions("error", IncludeSubdirectories: true, MatchCase: false),
                null,
                CancellationToken.None);
            Assert.IsNull(plain.Error);
            Assert.AreEqual(2, plain.MatchesFound);

            var caseSensitive = await service.SearchAsync(
                root,
                new ContentSearchOptions("ERROR", IncludeSubdirectories: true, MatchCase: true),
                null,
                CancellationToken.None);
            Assert.AreEqual(1, caseSensitive.MatchesFound);

            var logOnly = await service.SearchAsync(
                root,
                new ContentSearchOptions(@"ERROR:\s+\w+", IncludeSubdirectories: true, UseRegex: true, ExtensionFilter: "*.log"),
                null,
                CancellationToken.None);
            Assert.AreEqual(1, logOnly.MatchesFound);

            var topOnly = await service.SearchAsync(
                root,
                new ContentSearchOptions("error", IncludeSubdirectories: false),
                null,
                CancellationToken.None);
            Assert.AreEqual(1, topOnly.MatchesFound);

            var badRegex = await service.SearchAsync(
                root,
                new ContentSearchOptions("[unclosed", UseRegex: true),
                null,
                CancellationToken.None);
            Assert.IsNotNull(badRegex.Error);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task DuplicateFileService_GroupsExactDuplicatesAndLeavesOldestUnchecked()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-DupTests-" + Guid.NewGuid().ToString("N"));
        var sub = Path.Combine(root, "copy");
        Directory.CreateDirectory(sub);

        try
        {
            var original = Path.Combine(root, "a.txt");
            var duplicate = Path.Combine(sub, "a-copy.txt");
            var sameSizeDifferent = Path.Combine(root, "b.txt");

            File.WriteAllText(original, "identical-content-12345");
            File.WriteAllText(duplicate, "identical-content-12345");
            File.WriteAllText(sameSizeDifferent, "different-content-12345");

            File.SetLastWriteTimeUtc(original, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(duplicate, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));

            var service = new DuplicateFileService();
            var report = await service.ScanAsync(root, includeSubdirectories: true, null, CancellationToken.None);

            Assert.IsNull(report.Error);
            Assert.AreEqual(3, report.FilesScanned);
            Assert.AreEqual(1, report.Groups.Count);
            Assert.AreEqual(2, report.Groups[0].Files.Count);
            Assert.AreEqual(original, report.Groups[0].Files[0].FullPath);
            Assert.IsFalse(report.Groups[0].Files[0].IsChecked, "Oldest file must remain unchecked by default.");
            Assert.IsTrue(report.Groups[0].Files[1].IsChecked, "Duplicate copy should be checked by default.");
            Assert.AreEqual(new FileInfo(original).Length, report.TotalWastedBytes);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void BatchRenameService_SupportsRegexDatePrefixAndSequentialNumbering()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-RenameExt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var first = Path.Combine(root, "IMG_1024.jpg");
            var second = Path.Combine(root, "IMG_2048.jpg");
            File.WriteAllText(first, "1");
            File.WriteAllText(second, "2");
            File.SetLastWriteTime(first, new DateTime(2026, 5, 3, 12, 0, 0));
            File.SetLastWriteTime(second, new DateTime(2026, 5, 4, 12, 0, 0));

            var service = new BatchRenameService();
            var plan = service.BuildPreview(
                [first, second],
                new BatchRenameOptions(
                    FindText: @"IMG_(\d+)",
                    ReplaceText: "photo_$1",
                    UseRegex: true,
                    AddDatePrefix: true,
                    AddNumbering: true,
                    NumberStart: 1,
                    NumberDigits: 3));

            Assert.IsTrue(plan.CanExecute);
            Assert.AreEqual("20260503_photo_1024_001.jpg", plan.Items[0].NewName);
            Assert.AreEqual("20260504_photo_2048_002.jpg", plan.Items[1].NewName);

            var badRegexPlan = service.BuildPreview(
                [first],
                new BatchRenameOptions(FindText: "[invalid", UseRegex: true));
            Assert.IsFalse(badRegexPlan.CanExecute);
            Assert.AreEqual(1, badRegexPlan.ErrorCount);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
