using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class FolderAnalysisFooterTests
{
    [TestMethod]
    public async Task SelectedFoldersReturnIndividualAndAggregateCountsForFooterAndPopup()
    {
        var root = Path.Combine(Path.GetTempPath(),
            "PaneDock-footer-analysis-" + Guid.NewGuid().ToString("N"));
        try
        {
            var alpha = Directory.CreateDirectory(Path.Combine(root, "FolderAlpha"));
            var nested = Directory.CreateDirectory(Path.Combine(alpha.FullName, "Nested"));
            var beta = Directory.CreateDirectory(Path.Combine(root, "FolderBeta"));
            File.WriteAllBytes(Path.Combine(alpha.FullName, "first.bin"), new byte[3]);
            File.WriteAllBytes(Path.Combine(nested.FullName, "second.bin"), new byte[5]);
            File.WriteAllBytes(Path.Combine(beta.FullName, "third.bin"), new byte[7]);

            var report = await new FolderAnalysisService().AnalyzeAsync(
                [alpha.FullName, beta.FullName], null, CancellationToken.None);

            Assert.AreEqual(2, report.Roots.Count);
            Assert.AreEqual(3L, report.TotalFiles);
            Assert.AreEqual(1L, report.TotalSubfolders);
            Assert.AreEqual(15L, report.TotalBytes);
            Assert.IsTrue(report.Roots.Any(item =>
                item.Path == alpha.FullName && item.FileCount == 2
                && item.SubfolderCount == 1 && item.TotalBytes == 8));
            Assert.IsTrue(report.Roots.Any(item =>
                item.Path == beta.FullName && item.FileCount == 1
                && item.SubfolderCount == 0 && item.TotalBytes == 7));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task UiAnalysisWithCanceledTokenReturnsNoResult()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await new FolderAnalysisService().AnalyzeForUiAsync(
            [Path.GetTempPath()], null, cancellation.Token);

        Assert.IsNull(result);
    }

    [TestMethod]
    public async Task UiAnalysisCanceledAfterFirstFolderSkipsRemainingFolders()
    {
        var root = Path.Combine(Path.GetTempPath(),
            "PaneDock-cancel-analysis-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = Directory.CreateDirectory(Path.Combine(root, "First"));
            var second = Directory.CreateDirectory(Path.Combine(root, "Second"));
            File.WriteAllText(Path.Combine(first.FullName, "one.txt"), "one");
            File.WriteAllText(Path.Combine(second.FullName, "two.txt"), "two");
            using var cancellation = new CancellationTokenSource();
            var progress = new ImmediateProgress<FolderAnalysisProgress>(update =>
            {
                if (update.CompletedRoot is not null)
                    cancellation.Cancel();
            });

            var result = await new FolderAnalysisService().AnalyzeForUiAsync(
                [first.FullName, second.FullName], progress, cancellation.Token);

            Assert.IsNull(result, "Canceled analysis must not present partial totals.");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task AnalyzeDiskUsageAsync_SortsSubfoldersAndDirectFilesBySizeAndAggregatesTail()
    {
        var root = Path.Combine(Path.GetTempPath(),
            "PaneDock-disk-usage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var large = Directory.CreateDirectory(Path.Combine(root, "LargeFolder"));
            var medium = Directory.CreateDirectory(Path.Combine(root, "MediumFolder"));
            var small = Directory.CreateDirectory(Path.Combine(root, "SmallFolder"));
            var nested = Directory.CreateDirectory(Path.Combine(large.FullName, "Nested"));
            File.WriteAllBytes(Path.Combine(large.FullName, "a.bin"), new byte[40]);
            File.WriteAllBytes(Path.Combine(nested.FullName, "b.bin"), new byte[20]);
            File.WriteAllBytes(Path.Combine(medium.FullName, "c.bin"), new byte[25]);
            File.WriteAllBytes(Path.Combine(small.FullName, "d.bin"), new byte[5]);
            File.WriteAllBytes(Path.Combine(root, "direct.bin"), new byte[10]);

            var report = await new FolderAnalysisService().AnalyzeDiskUsageAsync(
                root, null, CancellationToken.None);

            Assert.IsNotNull(report);
            Assert.IsNull(report.Error);
            Assert.AreEqual(100L, report.TotalBytes);
            Assert.AreEqual(5L, report.TotalFiles);
            Assert.AreEqual(4L, report.TotalSubfolders);
            Assert.AreEqual(4, report.Items.Count);
            Assert.AreEqual("LargeFolder", report.Items[0].Name);
            Assert.AreEqual(60.0, report.Items[0].SharePercent);
            Assert.IsTrue(report.Items[0].CanNavigate);
            Assert.AreEqual("MediumFolder", report.Items[1].Name);
            Assert.AreEqual(25.0, report.Items[1].SharePercent);
            Assert.AreEqual("[현재 폴더 직접 파일]", report.Items[2].Name);
            Assert.AreEqual(10.0, report.Items[2].SharePercent);
            Assert.IsFalse(report.Items[2].CanNavigate);
            Assert.AreEqual("SmallFolder", report.Items[3].Name);
            Assert.AreEqual(5.0, report.Items[3].SharePercent);

            var aggregated = await new FolderAnalysisService().AnalyzeDiskUsageAsync(
                root, null, CancellationToken.None, maxItems: 3);
            Assert.IsNotNull(aggregated);
            Assert.AreEqual(3, aggregated.Items.Count);
            Assert.AreEqual("기타 2개 항목", aggregated.Items[2].Name);
            Assert.AreEqual(15L, aggregated.Items[2].TotalBytes);
            Assert.IsFalse(aggregated.Items[2].CanNavigate);

            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            var canceledReport = await new FolderAnalysisService().AnalyzeDiskUsageAsync(
                root, null, canceled.Token);
            Assert.IsNull(canceledReport);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void BuildUsageBarsFromRoots_ComputesSortedPercentages()
    {
        var report = new FolderAnalysisReport(
        [
            new FolderAnalysisItem(@"C:\Work\Small", 2, 0, 250, 0),
            new FolderAnalysisItem(@"C:\Work\Big", 5, 1, 750, 0),
            new FolderAnalysisItem(@"C:\Work\Broken", 0, 0, 0, 0, "오류")
        ], OverlappingRootsSkipped: 0);

        var bars = FolderAnalysisService.BuildUsageBarsFromRoots(report);
        Assert.AreEqual(3, bars.Count);
        Assert.AreEqual("Big", bars[0].Name);
        Assert.AreEqual(75.0, bars[0].SharePercent);
        Assert.IsTrue(bars[0].CanNavigate);
        Assert.AreEqual("Small", bars[1].Name);
        Assert.AreEqual(25.0, bars[1].SharePercent);
        Assert.AreEqual("Broken", bars[2].Name);
        Assert.IsFalse(bars[2].CanNavigate);
    }
}
