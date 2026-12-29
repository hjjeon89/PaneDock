using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.Tests;

[TestClass]
public sealed class DateGroupingTests
{
    [TestMethod]
    public void Classify_AssignsAllBucketsAccurately()
    {
        // Wednesday 2026-06-17: Sunday of this week is 2026-06-14, last week starts 2026-06-07.
        var reference = new DateTime(2026, 6, 17, 14, 30, 0);

        Assert.AreEqual(DateGroupBucket.Future,
            DateGroupingService.Classify(new DateTime(2026, 6, 18, 0, 1, 0), reference));
        Assert.AreEqual(DateGroupBucket.Today,
            DateGroupingService.Classify(new DateTime(2026, 6, 17, 9, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.Yesterday,
            DateGroupingService.Classify(new DateTime(2026, 6, 16, 23, 59, 0), reference));
        Assert.AreEqual(DateGroupBucket.EarlierThisWeek,
            DateGroupingService.Classify(new DateTime(2026, 6, 14, 8, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.LastWeek,
            DateGroupingService.Classify(new DateTime(2026, 6, 7, 12, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.EarlierThisMonth,
            DateGroupingService.Classify(new DateTime(2026, 6, 1, 10, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.LastMonth,
            DateGroupingService.Classify(new DateTime(2026, 5, 15, 10, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.EarlierThisYear,
            DateGroupingService.Classify(new DateTime(2026, 1, 20, 10, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.LongTimeAgo,
            DateGroupingService.Classify(new DateTime(2025, 12, 31, 23, 59, 0), reference));
        Assert.AreEqual(DateGroupBucket.Unspecified,
            DateGroupingService.Classify(default, reference));
        Assert.AreEqual(DateGroupBucket.Unspecified,
            DateGroupingService.Classify(DateTime.MinValue, reference));
    }

    [TestMethod]
    public void Classify_HandlesYearBoundaryWeekAndMonthCorrectly()
    {
        // Friday 2026-01-02: Sunday of this week is 2025-12-28 (EarlierThisWeek),
        // and 2025-12-10 is in LastMonth.
        var reference = new DateTime(2026, 1, 2, 12, 0, 0);

        Assert.AreEqual(DateGroupBucket.EarlierThisWeek,
            DateGroupingService.Classify(new DateTime(2025, 12, 30, 10, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.LastMonth,
            DateGroupingService.Classify(new DateTime(2025, 12, 10, 10, 0, 0), reference));
        Assert.AreEqual(DateGroupBucket.LongTimeAgo,
            DateGroupingService.Classify(new DateTime(2025, 11, 30, 10, 0, 0), reference));
    }

    [TestMethod]
    public void GetLabel_ReturnsKoreanLabelForEveryBucket()
    {
        foreach (var bucket in Enum.GetValues<DateGroupBucket>())
        {
            var label = DateGroupingService.GetLabel(bucket);
            Assert.IsFalse(string.IsNullOrWhiteSpace(label), $"Empty label for {bucket}");
        }
    }

    [TestMethod]
    public void WorkspaceSessionStore_RoundTripsGroupByDateAndDefaultsLegacyToFalse()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-dategroup-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "workspace.json");
        try
        {
            var store = new WorkspaceSessionStore(file);
            var session = new WorkspaceSession
            {
                Panes =
                [
                    new PaneSession
                    {
                        TabPaths = [ExplorerLocations.ThisPc],
                        TabStates =
                        [
                            new TabViewState
                            {
                                SortColumn = nameof(ExplorerEntry.ModifiedAt),
                                SortDescending = true,
                                GroupByDate = true
                            }
                        ]
                    }
                ]
            };

            store.Save(session);
            var loaded = store.Load();
            Assert.IsNotNull(loaded);
            Assert.IsTrue(loaded.Panes[0].TabStates[0].GroupByDate);

            File.WriteAllText(file, "{\"Version\":1,\"Layout\":\"TwoColumns\",\"ActivePaneNumber\":1}");
            var legacy = store.Load();
            Assert.IsNotNull(legacy);
            Assert.IsFalse(legacy.Panes[0].TabStates[0].GroupByDate);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
