using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class FolderComparisonTests
{
    [TestMethod]
    public void CompareDetectsMissingNewerOlderSizeAndTypeDifferencesWithTolerance()
    {
        var baseTime = new DateTime(2026, 12, 18, 10, 0, 0);
        ExplorerEntry[] left =
        [
            new(@"C:\", @"C:\", "", null, DateTime.MinValue, true, IsDrive: true),
            new(@"C:\A\same.txt", "same.txt", ".txt", 100, baseTime, false),
            new(@"C:\A\tolerance.txt", "tolerance.txt", ".txt", 100, baseTime.AddSeconds(1.5), false),
            new(@"C:\A\only-left.txt", "only-left.txt", ".txt", 50, baseTime, false),
            new(@"C:\A\updated.txt", "updated.txt", ".txt", 200, baseTime.AddMinutes(5), false),
            new(@"C:\A\outdated.txt", "outdated.txt", ".txt", 80, baseTime.AddMinutes(-5), false),
            new(@"C:\A\size-only.bin", "size-only.bin", ".bin", 1024, baseTime, false),
            new(@"C:\A\collision", "collision", "", null, baseTime, true),
            new(@"C:\A\shared-dir", "shared-dir", "", null, baseTime, true)
        ];

        ExplorerEntry[] right =
        [
            new(@"D:\", @"D:\", "", null, DateTime.MinValue, true, IsDrive: true),
            new(@"D:\B\same.txt", "SAME.TXT", ".txt", 100, baseTime, false),
            new(@"D:\B\tolerance.txt", "tolerance.txt", ".txt", 100, baseTime, false),
            new(@"D:\B\only-right.txt", "only-right.txt", ".txt", 25, baseTime, false),
            new(@"D:\B\updated.txt", "updated.txt", ".txt", 150, baseTime, false),
            new(@"D:\B\outdated.txt", "outdated.txt", ".txt", 80, baseTime, false),
            new(@"D:\B\size-only.bin", "size-only.bin", ".bin", 2048, baseTime, false),
            new(@"D:\B\collision", "collision", "", 10, baseTime, false),
            new(@"D:\B\shared-dir", "shared-dir", "", null, baseTime, true)
        ];

        var leftDiffs = FolderComparisonService.Compare(left, right);
        Assert.AreEqual(5, leftDiffs.Count);
        Assert.IsFalse(leftDiffs.ContainsKey(@"C:\"));
        Assert.IsFalse(leftDiffs.ContainsKey("same.txt"));
        Assert.IsFalse(leftDiffs.ContainsKey("tolerance.txt"));
        Assert.IsFalse(leftDiffs.ContainsKey("shared-dir"));
        Assert.AreEqual(CompareDifferenceKind.OnlyHere, leftDiffs["only-left.txt"].Kind);
        Assert.AreEqual(CompareDifferenceKind.Newer, leftDiffs["updated.txt"].Kind);
        Assert.AreEqual(CompareDifferenceKind.Older, leftDiffs["outdated.txt"].Kind);
        Assert.AreEqual(CompareDifferenceKind.SizeDifferent, leftDiffs["size-only.bin"].Kind);
        Assert.AreEqual(CompareDifferenceKind.TypeMismatch, leftDiffs["collision"].Kind);

        var rightDiffs = FolderComparisonService.Compare(right, left);
        Assert.AreEqual(5, rightDiffs.Count);
        Assert.AreEqual(CompareDifferenceKind.OnlyHere, rightDiffs["only-right.txt"].Kind);
        Assert.AreEqual(CompareDifferenceKind.Older, rightDiffs["updated.txt"].Kind);
        Assert.AreEqual(CompareDifferenceKind.Newer, rightDiffs["outdated.txt"].Kind);
    }

    [TestMethod]
    public void TargetAndComparePairResolutionHandlesAllLayouts()
    {
        Assert.AreEqual(2, FolderComparisonService.GetMirrorTargetPaneNumber(1, PaneLayout.Single));
        Assert.AreEqual(2, FolderComparisonService.GetMirrorTargetPaneNumber(1, PaneLayout.TwoColumns));
        Assert.AreEqual(1, FolderComparisonService.GetMirrorTargetPaneNumber(2, PaneLayout.TwoColumns));
        Assert.AreEqual(1, FolderComparisonService.GetMirrorTargetPaneNumber(3, PaneLayout.ThreeLeft));
        Assert.AreEqual(1, FolderComparisonService.GetMirrorTargetPaneNumber(3, PaneLayout.ThreeRows));
        Assert.AreEqual(4, FolderComparisonService.GetMirrorTargetPaneNumber(3, PaneLayout.FourGrid));
        Assert.AreEqual(4, FolderComparisonService.GetMirrorTargetPaneNumber(3, PaneLayout.FourRows));

        Assert.IsNull(FolderComparisonService.GetComparePanePair(1, PaneLayout.Single));
        Assert.AreEqual((1, 2), FolderComparisonService.GetComparePanePair(2, PaneLayout.TwoColumns));
        Assert.AreEqual((2, 3), FolderComparisonService.GetComparePanePair(2, PaneLayout.ThreeTop));
        Assert.AreEqual((2, 3), FolderComparisonService.GetComparePanePair(2, PaneLayout.ThreeRows));
        Assert.AreEqual((4, 1), FolderComparisonService.GetComparePanePair(4, PaneLayout.FourGrid));
        Assert.AreEqual((4, 1), FolderComparisonService.GetComparePanePair(4, PaneLayout.FourRows));

        Assert.IsNull(FolderComparisonService.GetExpandedLayoutForPane(1, PaneLayout.Single));
        Assert.AreEqual(PaneLayout.TwoColumns, FolderComparisonService.GetExpandedLayoutForPane(2, PaneLayout.Single));
        Assert.AreEqual(PaneLayout.ThreeLeft, FolderComparisonService.GetExpandedLayoutForPane(3, PaneLayout.TwoColumns));
        Assert.AreEqual(PaneLayout.FourGrid, FolderComparisonService.GetExpandedLayoutForPane(4, PaneLayout.ThreeTop));
        Assert.IsNull(FolderComparisonService.GetExpandedLayoutForPane(3, PaneLayout.ThreeLeft));
    }

    [TestMethod]
    public void CompareBadgeConverterRendersExpectedLabels()
    {
        var converter = new CompareBadgeConverter();
        var entries = new Dictionary<string, FolderCompareEntryStatus>(StringComparer.OrdinalIgnoreCase)
        {
            ["a.txt"] = new(CompareDifferenceKind.OnlyHere, "only"),
            ["b.txt"] = new(CompareDifferenceKind.Newer, "newer"),
            ["c.txt"] = new(CompareDifferenceKind.SizeDifferent, "size")
        };
        var snapshot = new FolderCompareSnapshot(entries, DifferencesOnly: false, CounterpartPaneNumber: 2);

        var badgeA = converter.Convert(["a.txt", false, snapshot], typeof(object), null!, CultureInfo.CurrentCulture) as CompareBadge;
        var badgeB = converter.Convert(["b.txt", false, snapshot], typeof(object), null!, CultureInfo.CurrentCulture) as CompareBadge;
        var badgeSame = converter.Convert(["same.txt", false, snapshot], typeof(object), null!, CultureInfo.CurrentCulture);
        var badgeDrive = converter.Convert(["a.txt", true, snapshot], typeof(object), null!, CultureInfo.CurrentCulture);

        Assert.AreEqual("유일", badgeA?.Label);
        Assert.AreEqual("최신", badgeB?.Label);
        Assert.IsNull(badgeSame);
        Assert.IsNull(badgeDrive);
    }

    [TestMethod]
    public void SyncCopyTargetsIncludeOnlyHereAndNewerExcludingOlderSizeAndDrives()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0);
        var entries = new[]
        {
            new ExplorerEntry(@"C:\Src\only.txt", "only.txt", ".txt", 10, now, false),
            new ExplorerEntry(@"C:\Src\newer.txt", "newer.txt", ".txt", 20, now, false),
            new ExplorerEntry(@"C:\Src\older.txt", "older.txt", ".txt", 20, now, false),
            new ExplorerEntry(@"C:\Src\size.txt", "size.txt", ".txt", 20, now, false),
            new ExplorerEntry(@"C:\Src\mismatch", "mismatch", "", 0, now, true),
            new ExplorerEntry(@"C:\", "C:\\", "", 0, now, true, IsDrive: true)
        };
        var diffs = new Dictionary<string, FolderCompareEntryStatus>(StringComparer.OrdinalIgnoreCase)
        {
            ["only.txt"] = new(CompareDifferenceKind.OnlyHere, "only"),
            ["newer.txt"] = new(CompareDifferenceKind.Newer, "newer"),
            ["older.txt"] = new(CompareDifferenceKind.Older, "older"),
            ["size.txt"] = new(CompareDifferenceKind.SizeDifferent, "size"),
            ["mismatch"] = new(CompareDifferenceKind.TypeMismatch, "type"),
            ["C:\\"] = new(CompareDifferenceKind.OnlyHere, "drive")
        };

        var targets = FolderComparisonService.GetSyncCopyTargets(entries, diffs);
        CollectionAssert.AreEqual(new[] { "only.txt", "newer.txt" }, targets.Select(t => t.Name).ToArray());
    }
}
