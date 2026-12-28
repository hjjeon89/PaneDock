using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class PinnedFolderTests
{
    [TestMethod]
    public void ToggleAddsAppendsAndRemovesWithoutBreakingSlotOrder()
    {
        IReadOnlyList<string> pinned = [];
        pinned = PinnedFolderService.Toggle(pinned, @"C:\Work\Alpha\", out var addedFirst);
        pinned = PinnedFolderService.Toggle(pinned, @"D:\Projects\Beta", out var addedSecond);
        Assert.IsTrue(addedFirst);
        Assert.IsTrue(addedSecond);
        CollectionAssert.AreEqual(
            new[] { @"C:\Work\Alpha", @"D:\Projects\Beta" },
            pinned.ToArray());

        // Case-insensitive match and trailing separator should toggle off.
        pinned = PinnedFolderService.Toggle(pinned, @"c:\work\alpha", out var addedDuplicate);
        Assert.IsFalse(addedDuplicate);
        CollectionAssert.AreEqual(new[] { @"D:\Projects\Beta" }, pinned.ToArray());

        // Virtual This PC and invalid paths cannot be pinned.
        pinned = PinnedFolderService.Toggle(pinned, ExplorerLocations.ThisPc, out var addedThisPc);
        Assert.IsFalse(addedThisPc);
        Assert.AreEqual(1, pinned.Count);
    }

    [TestMethod]
    public void PinnedFoldersCapAtNineQuickSlots()
    {
        Assert.AreEqual(9, PinnedFolderService.MaxPinnedFolders);
        IReadOnlyList<string> pinned = [];
        for (var i = 1; i <= 9; i++)
        {
            pinned = PinnedFolderService.Toggle(pinned, $@"C:\Folder{i}", out var added);
            Assert.IsTrue(added);
        }

        Assert.AreEqual(9, pinned.Count);
        pinned = PinnedFolderService.Toggle(pinned, @"C:\Folder10", out var addedTenth);
        Assert.IsFalse(addedTenth);
        Assert.AreEqual(9, pinned.Count);

        var normalized = PinnedFolderService.NormalizeList(
            Enumerable.Range(1, 12).Select(i => $@"D:\Item{i}"));
        Assert.AreEqual(9, normalized.Count);
        Assert.AreEqual(@"D:\Item9", normalized[^1]);
    }

    [TestMethod]
    public void MoveReordersAndPreservesNormalizedPaths()
    {
        IReadOnlyList<string> pinned = [@"C:\", @"C:\Work\One", @"D:\Two"];
        var moved = PinnedFolderService.Move(pinned, 2, 0);
        CollectionAssert.AreEqual(new[] { @"D:\Two", @"C:\", @"C:\Work\One" }, moved.ToArray());

        // Out-of-bounds moves are ignored safely.
        CollectionAssert.AreEqual(moved.ToArray(), PinnedFolderService.Move(moved, -1, 1).ToArray());
        CollectionAssert.AreEqual(moved.ToArray(), PinnedFolderService.Move(moved, 0, 99).ToArray());

        Assert.AreEqual(@"C:\", PinnedFolderService.GetDisplayName(@"C:\"));
        Assert.AreEqual("One", PinnedFolderService.GetDisplayName(@"C:\Work\One"));
        Assert.AreEqual(@"\\server\share", PinnedFolderService.GetDisplayName(@"\\server\share\"));
        Assert.AreEqual("sub", PinnedFolderService.GetDisplayName(@"\\server\share\sub"));

        Assert.AreEqual(@"D:\Two", PinnedFolderService.TryGetSlotPath(moved, 1));
        Assert.AreEqual(@"C:\Work\One", PinnedFolderService.TryGetSlotPath(moved, 3));
        Assert.IsNull(PinnedFolderService.TryGetSlotPath(moved, 4));
        Assert.IsNull(PinnedFolderService.TryGetSlotPath(moved, 0));
    }

    [TestMethod]
    public void SessionStoreNormalizesAndPersistsPinnedFolders()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "PaneDock-PinnedTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new WorkspaceSessionStore(Path.Combine(tempDir, "workspace.json"));
            store.Save(new WorkspaceSession
            {
                PinnedFolders =
                [
                    @"C:\Work\Repo\",
                    @"c:\work\repo",
                    ExplorerLocations.ThisPc,
                    "relative/folder",
                    @"D:\"
                ]
            });

            var loaded = store.Load();
            Assert.IsNotNull(loaded);
            CollectionAssert.AreEqual(
                new[] { @"C:\Work\Repo", @"D:\" },
                loaded.PinnedFolders.ToArray());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestMethod]
    public void IsPinnedMatchesNormalizedPathsForTabStarIndicator()
    {
        IReadOnlyList<string> pinned = [@"C:\Work\PaneDock", @"D:\"];

        Assert.IsTrue(PinnedFolderService.IsPinned(pinned, @"c:\work\panedock\"));
        Assert.IsTrue(PinnedFolderService.IsPinned(pinned, @"d:\"));
        Assert.IsFalse(PinnedFolderService.IsPinned(pinned, @"C:\Work\Other"));
        Assert.IsFalse(PinnedFolderService.IsPinned(pinned, ExplorerLocations.ThisPc));
        Assert.IsFalse(PinnedFolderService.IsPinned(pinned, null));
    }
}
