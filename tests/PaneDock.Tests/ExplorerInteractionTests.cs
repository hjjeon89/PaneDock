using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Specialized;
using System.Windows;
using PaneDock.App;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class ExplorerInteractionTests
{
    [TestMethod]
    public void AddressBarCmdRecognizesOnlyKnownCommands()
    {
        Assert.IsTrue(ExplorerAddressCommand.IsCommandPrompt("cmd"));
        Assert.IsTrue(ExplorerAddressCommand.IsCommandPrompt(" CMD.EXE "));
        Assert.IsFalse(ExplorerAddressCommand.IsCommandPrompt("cmd /c del *"));
        Assert.IsFalse(ExplorerAddressCommand.IsCommandPrompt("cmdlet"));
        Assert.IsFalse(ExplorerAddressCommand.IsCommandPrompt(null));
        Assert.AreEqual(@"D:\Work", ExplorerAddressCommand.GetWorkingDirectory(@"D:\Work", @"C:\Users\Test"));
        Assert.AreEqual(@"C:\Users\Test",
            ExplorerAddressCommand.GetWorkingDirectory(ExplorerLocations.ThisPc, @"C:\Users\Test"));

        Assert.AreEqual(AddressShellCommand.PowerShell,
            ExplorerAddressCommand.ParseShellCommand("powershell"));
        Assert.AreEqual(AddressShellCommand.PowerShellCore,
            ExplorerAddressCommand.ParseShellCommand(" PWSH.EXE "));
        Assert.AreEqual(AddressShellCommand.WindowsTerminal,
            ExplorerAddressCommand.ParseShellCommand("wt"));
        Assert.AreEqual(AddressShellCommand.None,
            ExplorerAddressCommand.ParseShellCommand("wt -d C:\\Temp"));

        Assert.IsTrue(ExplorerAddressCommand.TryBuildShellLaunch("wt", @"D:\Work", out var wtLaunch));
        Assert.IsNotNull(wtLaunch);
        Assert.AreEqual("wt.exe", wtLaunch.FileName);
        CollectionAssert.AreEqual(new[] { "-d", @"D:\Work" }, wtLaunch.Arguments.ToArray());

        var history = new ClosedTabHistory(maxEntries: 2);
        Assert.IsFalse(history.TryPop(out _));
        history.Push(@"C:\First", new TabViewState { FilterText = "a" }, 0);
        history.Push(@"C:\Second", new TabViewState { FilterText = "b" }, 1);
        history.Push(@"C:\Third", new TabViewState { FilterText = "c" }, 2);
        Assert.AreEqual(2, history.Count);
        Assert.IsTrue(history.TryPop(out var third) && third?.Path == @"C:\Third" && third.OriginalIndex == 2);
        Assert.IsTrue(history.TryPop(out var second) && second?.Path == @"C:\Second" && second.State.FilterText == "b");
        Assert.IsFalse(history.TryPop(out _));
    }

    [TestMethod]
    public void DragCopyRejectsNestedFolderAndInvalidTargetsWithoutDeletingSource()
    {
        var root = CreateTestRoot();
        try
        {
            var sourceFolder = Directory.CreateDirectory(Path.Combine(root, "folder.with.dot"));
            var child = Directory.CreateDirectory(Path.Combine(sourceFolder.FullName, "child"));
            var sibling = Directory.CreateDirectory(Path.Combine(root, "folder.with.dot.sibling"));
            var file = Path.Combine(root, "file-without-extension");
            File.WriteAllText(file, "preserved");

            Assert.IsNull(FileDropCopyPolicy.GetRejectionReason([file], sibling.FullName));
            Assert.IsNull(FileDropCopyPolicy.GetRejectionReason(
                [sourceFolder.FullName], sibling.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason(
                [sourceFolder.FullName], sourceFolder.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason(
                [sourceFolder.FullName], child.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason(
                [sourceFolder.FullName], child.FullName, verifyExists: false),
                "DragOver must reject nesting without slow disk existence checks.");
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason(
                [sourceFolder.FullName], sourceFolder.FullName, verifyExists: false),
                "A folder dropped onto itself must never show a Copy cursor.");
            Assert.IsNull(FileDropCopyPolicy.GetRejectionReason(
                [sourceFolder.FullName], sibling.FullName, verifyExists: false),
                "Matching name prefixes without a directory boundary are allowed.");
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason(
                [file], ExplorerLocations.ThisPc));
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason(
                [file], Path.Combine(root, "missing-destination")));
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason(
                [Path.Combine(root, "missing-file")], sibling.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetRejectionReason([], sibling.FullName));
            Assert.AreEqual("preserved", File.ReadAllText(file));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public async Task GlobalSearchWithMultipleRootsSearchesBothAndHonorsOneResultLimit()
    {
        var root = CreateTestRoot();
        try
        {
            var c = Directory.CreateDirectory(Path.Combine(root, "drive-c"));
            var d = Directory.CreateDirectory(Path.Combine(root, "drive-d"));
            File.WriteAllText(Path.Combine(c.FullName, "PaneDock-one.txt"), "c");
            File.WriteAllText(Path.Combine(d.FullName, "panedock-two.txt"), "d");
            var search = new FileSearchService();

            var all = await search.SearchAsync([c.FullName, d.FullName], "PANEDOCK",
                recursive: true, null, CancellationToken.None);
            Assert.AreEqual(2, all.Matched);
            Assert.AreEqual(2, all.Results.Count);
            CollectionAssert.AreEquivalent(
                new[] { c.FullName, d.FullName },
                all.Results.Select(item => item.FolderPath).ToArray());

            var capped = await search.SearchAsync([c.FullName, d.FullName], "panedock",
                recursive: true, null, CancellationToken.None, maxResults: 1);
            Assert.AreEqual(1, capped.Matched);
            Assert.IsTrue(capped.LimitReached);

            var ready = FileSearchService.GetReadyDriveRoots();
            Assert.IsTrue(ready.Count > 0, "현재 PC의 사용 가능한 드라이브를 찾아야 함");
            Assert.IsTrue(ready.All(path => Path.IsPathFullyQualified(path) && Directory.Exists(path)));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public async Task FileDropCopyUsesShellCopyAndPreservesSource()
    {
        var root = CreateTestRoot();
        try
        {
            var sourceDirectory = Directory.CreateDirectory(Path.Combine(root, "From"));
            var targetDirectory = Directory.CreateDirectory(Path.Combine(root, "To"));
            var source = Path.Combine(sourceDirectory.FullName, "original.txt");
            var second = Path.Combine(sourceDirectory.FullName, "another.log");
            var third = Path.Combine(sourceDirectory.FullName, "third.bin");
            File.WriteAllText(source, "copy only");
            File.WriteAllText(second, "more");
            File.WriteAllText(third, "third item");
            var paths = new[] { source, second, third };

            Assert.IsNull(FileDropCopyPolicy.GetRejectionReason(paths, targetDirectory.FullName));
            var completed = await ShellFileOperation.RunAsync(0, FileCommand.Copy,
                targetDirectory.FullName, paths);

            Assert.IsTrue(completed, "Drop must issue the Shell Copy operation, not Move.");
            Assert.IsTrue(File.Exists(source), "Source file must remain after drag Copy.");
            Assert.IsTrue(File.Exists(second), "Every selected source must remain.");
            Assert.IsTrue(File.Exists(third), "Third selected source must remain.");
            Assert.AreEqual("copy only", File.ReadAllText(Path.Combine(targetDirectory.FullName, "original.txt")));
            Assert.AreEqual("more", File.ReadAllText(Path.Combine(targetDirectory.FullName, "another.log")));
            Assert.AreEqual("third item", File.ReadAllText(Path.Combine(targetDirectory.FullName, "third.bin")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void DragFromSelectedRowKeepsAllFilesEvenAfterGridCollapsesSelection()
    {
        var first = new ExplorerEntry(@"C:\Temp\one.txt", "one.txt", ".txt", 3, DateTime.Now, false);
        var second = new ExplorerEntry(@"C:\Temp\two.txt", "two.txt", ".txt", 3, DateTime.Now, false);
        var third = new ExplorerEntry(@"C:\Temp\three.txt", "three.txt", ".txt", 5, DateTime.Now, false);
        var atMouseDown = new[] { first, second, third };

        // WPF can collapse the selection to the clicked row on MouseDown.
        var currentGridSelection = new[] { second };
        Assert.AreEqual(1, FileDropCopyPolicy.GetDraggedPaths(currentGridSelection, second).Length);

        var capturedPaths = FileDropCopyPolicy.GetDraggedPaths(atMouseDown, second);
        CollectionAssert.AreEquivalent(
            atMouseDown.Select(item => item.FullPath).ToArray(), capturedPaths);

        var outside = third with { FullPath = @"C:\Temp\other.txt" };
        CollectionAssert.AreEqual(new[] { outside.FullPath },
            FileDropCopyPolicy.GetDraggedPaths(atMouseDown, outside));
    }

    [TestMethod]
    public void WpfFileDropPayloadRoundTripsMultipleFilesAndCopyPreference()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var paths = new[] { @"C:\Temp\alpha.txt", @"C:\Temp\beta.log" };
                var files = new StringCollection();
                files.AddRange(paths);
                var data = new DataObject();
                data.SetFileDropList(files);
                using var effect = new MemoryStream(BitConverter.GetBytes(1));
                data.SetData("Preferred DropEffect", effect, autoConvert: false);

                CollectionAssert.AreEqual(paths,
                    data.GetData(DataFormats.FileDrop) as string[]);
                Assert.IsTrue(data.GetDataPresent("Preferred DropEffect", autoConvert: false));
                var preferred = data.GetData("Preferred DropEffect", autoConvert: false)
                    as MemoryStream;
                Assert.IsNotNull(preferred);
                Assert.AreEqual(1, BitConverter.ToInt32(preferred.ToArray(), 0),
                    "Internal drag payload must request Copy, never Move.");
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)),
            "STA file drag payload validation timed out.");
        if (error is not null)
            throw new AssertFailedException("WPF FileDrop payload check failed.", error);
    }

    [TestMethod]
    public void ClipboardPasteAcceptsWindowsExplorerCopyAndMoveBitmasks()
    {
        Assert.IsTrue(ShellFileOperation.TryResolveDropEffect(1, out var moveCopy) && !moveCopy);
        Assert.IsTrue(ShellFileOperation.TryResolveDropEffect(5, out var moveExplorerCopy) && !moveExplorerCopy);
        Assert.IsTrue(ShellFileOperation.TryResolveDropEffect(2, out var moveCut) && moveCut);
        Assert.IsTrue(ShellFileOperation.TryResolveDropEffect(6, out var moveExplorerCut) && moveExplorerCut);
        Assert.IsFalse(ShellFileOperation.TryResolveDropEffect(0, out _));
        Assert.IsFalse(ShellFileOperation.TryResolveDropEffect(4, out _));

        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var expectedPaths = new[] { @"C:\Temp\alpha.txt", @"C:\Temp\beta.log" };

                DataObject BuildPayload(object? preferredEffect)
                {
                    var files = new StringCollection();
                    files.AddRange(expectedPaths);
                    var data = new DataObject();
                    data.SetFileDropList(files);
                    if (preferredEffect is not null)
                        data.SetData(ShellFileOperation.PreferredDropEffectFormat, preferredEffect, autoConvert: false);
                    return data;
                }

                // 1. Explorer Ctrl+C (5 = COPY | LINK) with stream positioned at end.
                using (var explorerCopyStream = new MemoryStream(BitConverter.GetBytes(5)))
                {
                    explorerCopyStream.Position = explorerCopyStream.Length;
                    var copyData = BuildPayload(explorerCopyStream);
                    Assert.IsTrue(ShellFileOperation.TryReadClipboardFileTransfer(
                        copyData, out var paths, out var isMove, out var err));
                    Assert.IsNull(err);
                    Assert.IsFalse(isMove);
                    CollectionAssert.AreEqual(expectedPaths, paths);
                }

                // 2. Cut (2 = MOVE) as MemoryStream.
                using (var cutStream = new MemoryStream(BitConverter.GetBytes(2)))
                {
                    var cutData = BuildPayload(cutStream);
                    Assert.IsTrue(ShellFileOperation.TryReadClipboardFileTransfer(
                        cutData, out var paths, out var isMove, out var err));
                    Assert.IsNull(err);
                    Assert.IsTrue(isMove);
                    CollectionAssert.AreEqual(expectedPaths, paths);
                }

                // 3. Move+Link (6) as byte[].
                var cutBytesData = BuildPayload(BitConverter.GetBytes(6));
                Assert.IsTrue(ShellFileOperation.TryReadClipboardFileTransfer(
                    cutBytesData, out var cutBytePaths, out var isCutBytesMove, out var cutBytesErr));
                Assert.IsNull(cutBytesErr);
                Assert.IsTrue(isCutBytesMove);
                CollectionAssert.AreEqual(expectedPaths, cutBytePaths);

                // 4. Missing Preferred DropEffect defaults to Copy.
                var defaultData = BuildPayload(null);
                Assert.IsTrue(ShellFileOperation.TryReadClipboardFileTransfer(
                    defaultData, out var defaultPaths, out var defaultMove, out var defaultErr));
                Assert.IsNull(defaultErr);
                Assert.IsFalse(defaultMove);
                CollectionAssert.AreEqual(expectedPaths, defaultPaths);

                // Real paths win; only files without a path go to Windows.
                Assert.IsFalse(ShellFileOperation.HasOnlyVirtualFiles(null));
                Assert.IsFalse(ShellFileOperation.HasOnlyVirtualFiles(new DataObject("text")));
                Assert.IsFalse(ShellFileOperation.HasOnlyVirtualFiles(defaultData));
                var virtualData = new DataObject();
                virtualData.SetData(ShellFileOperation.FileGroupDescriptorFormat,
                    new MemoryStream(new byte[4]), autoConvert: false);
                Assert.IsTrue(ShellFileOperation.HasOnlyVirtualFiles(virtualData));
                defaultData.SetData(ShellFileOperation.FileGroupDescriptorFormat,
                    new MemoryStream(new byte[4]), autoConvert: false);
                Assert.IsFalse(ShellFileOperation.HasOnlyVirtualFiles(defaultData));

                // 5. Link-only (4) must be rejected cleanly.
                using (var linkOnlyStream = new MemoryStream(BitConverter.GetBytes(4)))
                {
                    var linkData = BuildPayload(linkOnlyStream);
                    Assert.IsFalse(ShellFileOperation.TryReadClipboardFileTransfer(
                        linkData, out var rejectedPaths, out _, out var rejectedErr));
                    Assert.AreEqual(0, rejectedPaths.Length);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(rejectedErr));
                }
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)),
            "STA clipboard paste validation timed out.");
        if (error is not null)
            throw new AssertFailedException("Clipboard paste bitmask check failed.", error);
    }

    private static string CreateTestRoot()
    {
        var folder = Path.Combine(Path.GetTempPath(), "PaneDock-explorer-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
