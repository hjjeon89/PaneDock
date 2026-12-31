using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Windows;
using PaneDock.App;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class RightDragDropTests
{
    [TestMethod]
    public void MovePolicyRejectsSameParentFolderAndAllowsSibling()
    {
        var root = CreateTestRoot();
        try
        {
            var sourceFolder = Directory.CreateDirectory(Path.Combine(root, "From"));
            var siblingFolder = Directory.CreateDirectory(Path.Combine(root, "To"));
            var childFolder = Directory.CreateDirectory(Path.Combine(sourceFolder.FullName, "Sub"));
            var file = Path.Combine(sourceFolder.FullName, "note.txt");
            File.WriteAllText(file, "keep");

            Assert.IsNotNull(FileDropCopyPolicy.GetMoveRejectionReason([file], sourceFolder.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetMoveRejectionReason([sourceFolder.FullName], sourceFolder.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetMoveRejectionReason([sourceFolder.FullName], childFolder.FullName));
            Assert.IsNull(FileDropCopyPolicy.GetMoveRejectionReason([file], siblingFolder.FullName));
            Assert.IsNull(FileDropCopyPolicy.GetMoveRejectionReason([sourceFolder.FullName], siblingFolder.FullName));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void ShortcutPolicyAllowsSameFolderAndRejectsInvalidTargets()
    {
        var root = CreateTestRoot();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Folder"));
            var child = Directory.CreateDirectory(Path.Combine(folder.FullName, "Child"));
            var file = Path.Combine(folder.FullName, "doc.txt");
            File.WriteAllText(file, "content");

            // Creating a shortcut in the same folder or inside a folder is valid in Windows.
            Assert.IsNull(FileDropCopyPolicy.GetShortcutRejectionReason([file], folder.FullName));
            Assert.IsNull(FileDropCopyPolicy.GetShortcutRejectionReason([folder.FullName], folder.FullName));
            Assert.IsNull(FileDropCopyPolicy.GetShortcutRejectionReason([folder.FullName], child.FullName));

            Assert.IsNotNull(FileDropCopyPolicy.GetShortcutRejectionReason([], folder.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetShortcutRejectionReason([file], ExplorerLocations.ThisPc));
            Assert.IsNotNull(FileDropCopyPolicy.GetShortcutRejectionReason(["relative.txt"], folder.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetShortcutRejectionReason(
                [Path.Combine(root, "missing.txt")], folder.FullName));
            Assert.IsNotNull(FileDropCopyPolicy.GetShortcutRejectionReason(
                [file], Path.Combine(root, "missing-dest")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void BuildUniqueShortcutPathHandlesExtensionsDotfilesDirectoriesAndCollisions()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var fileShortcut = FileDropCopyPolicy.BuildUniqueShortcutPath(
            @"C:\Work\report.pdf", @"C:\Dest", isDirectory: false, existing.Contains);
        Assert.AreEqual(@"C:\Dest\report - 바로 가기.lnk", fileShortcut);
        existing.Add(fileShortcut);

        var secondFileShortcut = FileDropCopyPolicy.BuildUniqueShortcutPath(
            @"C:\Work\report.pdf", @"C:\Dest", isDirectory: false, existing.Contains);
        Assert.AreEqual(@"C:\Dest\report - 바로 가기 (2).lnk", secondFileShortcut);
        existing.Add(secondFileShortcut);

        var thirdFileShortcut = FileDropCopyPolicy.BuildUniqueShortcutPath(
            @"C:\Work\report.pdf", @"C:\Dest", isDirectory: false, existing.Contains);
        Assert.AreEqual(@"C:\Dest\report - 바로 가기 (3).lnk", thirdFileShortcut);

        var dotfileShortcut = FileDropCopyPolicy.BuildUniqueShortcutPath(
            @"C:\Work\.gitignore", @"C:\Dest", isDirectory: false, _ => false);
        Assert.AreEqual(@"C:\Dest\.gitignore - 바로 가기.lnk", dotfileShortcut);

        var dirShortcut = FileDropCopyPolicy.BuildUniqueShortcutPath(
            @"C:\Work\folder.v2\", @"C:\Dest", isDirectory: true, _ => false);
        Assert.AreEqual(@"C:\Dest\folder.v2 - 바로 가기.lnk", dirShortcut);
    }

    [TestMethod]
    public async Task CreateShortcutsAsyncCreatesValidLnkFilesWithoutModifyingSources()
    {
        var root = CreateTestRoot();
        try
        {
            var sourceDir = Directory.CreateDirectory(Path.Combine(root, "Source"));
            var targetDir = Directory.CreateDirectory(Path.Combine(root, "Target"));
            var sourceFile = Path.Combine(sourceDir.FullName, "sample.txt");
            var subFolder = Directory.CreateDirectory(Path.Combine(sourceDir.FullName, "Sub.Folder"));
            File.WriteAllText(sourceFile, "keep intact");

            var first = await ShellShortcutService.CreateShortcutsAsync(
                targetDir.FullName, [sourceFile, subFolder.FullName]);
            Assert.IsTrue(first.Succeeded, first.Error ?? "Shortcut creation failed.");
            Assert.AreEqual(2, first.CompletedItems);
            Assert.AreEqual(2, first.CreatedPaths.Count);

            var expectedFileLink = Path.Combine(targetDir.FullName, "sample - 바로 가기.lnk");
            var expectedFolderLink = Path.Combine(targetDir.FullName, "Sub.Folder - 바로 가기.lnk");
            Assert.IsTrue(File.Exists(expectedFileLink));
            Assert.IsTrue(File.Exists(expectedFolderLink));

            Assert.IsTrue(ShellShortcutService.TryReadShortcut(
                expectedFileLink, out var fileTarget, out var fileWorkDir));
            Assert.AreEqual(sourceFile, fileTarget, ignoreCase: true);
            Assert.AreEqual(sourceDir.FullName, fileWorkDir, ignoreCase: true);

            Assert.IsTrue(ShellShortcutService.TryReadShortcut(
                expectedFolderLink, out var folderTarget, out var folderWorkDir));
            Assert.AreEqual(subFolder.FullName, folderTarget, ignoreCase: true);
            Assert.AreEqual(subFolder.FullName, folderWorkDir, ignoreCase: true);

            // Second creation should auto-increment without overwriting.
            var second = await ShellShortcutService.CreateShortcutsAsync(
                targetDir.FullName, [sourceFile]);
            Assert.IsTrue(second.Succeeded, second.Error ?? "Second shortcut creation failed.");
            Assert.IsTrue(File.Exists(Path.Combine(targetDir.FullName, "sample - 바로 가기 (2).lnk")));

            Assert.AreEqual("keep intact", File.ReadAllText(sourceFile));
            Assert.IsTrue(Directory.Exists(subFolder.FullName));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void DidPerformedDropEffectMoveDetectsExplorerMoveOutcomes()
    {
        var moveData = new DataObject();
        using var moveStream = new MemoryStream(BitConverter.GetBytes(ShellFileOperation.DropEffectMove));
        moveData.SetData(ShellFileOperation.PerformedDropEffectFormat, moveStream, autoConvert: false);
        Assert.IsTrue(ShellFileOperation.DidPerformedDropEffectMove(moveData));

        var logicalMoveData = new DataObject();
        using var logicalStream = new MemoryStream(BitConverter.GetBytes(ShellFileOperation.DropEffectMove));
        logicalMoveData.SetData(ShellFileOperation.LogicalPerformedDropEffectFormat, logicalStream, autoConvert: false);
        Assert.IsTrue(ShellFileOperation.DidPerformedDropEffectMove(logicalMoveData));

        var copyData = new DataObject();
        using var copyStream = new MemoryStream(BitConverter.GetBytes(ShellFileOperation.DropEffectCopy));
        copyData.SetData(ShellFileOperation.PerformedDropEffectFormat, copyStream, autoConvert: false);
        Assert.IsFalse(ShellFileOperation.DidPerformedDropEffectMove(copyData));

        Assert.IsFalse(ShellFileOperation.DidPerformedDropEffectMove(new DataObject()));
        Assert.IsFalse(ShellFileOperation.DidPerformedDropEffectMove(null));
    }

    [TestMethod]
    public void ShellDataObjectProvidesShellIdListAndHdropForFilesAndFolders()
    {
        var root = CreateTestRoot();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Source"));
            var file = Path.Combine(folder.FullName, "item.txt");
            var subfolder = Directory.CreateDirectory(Path.Combine(folder.FullName, "Sub"));
            File.WriteAllText(file, "payload");

            Exception? threadEx = null;
            bool created = false;
            bool hasHdrop = false;
            bool hasShellIdList = false;
            bool movedInitially = true;

            var thread = new Thread(() =>
            {
                try
                {
                    created = ShellDragDropService.TryCreateShellDataObject(
                        0, folder.FullName, [file, subfolder.FullName], out var scope);
                    if (created && scope is not null)
                    {
                        using (scope)
                        {
                            hasHdrop = ShellDragDropService.HasFormat(
                                scope.DataObject, ShellDragDropService.CfHdrop);
                            hasShellIdList = ShellDragDropService.HasFormat(
                                scope.DataObject, ShellDragDropService.ShellIdListFormat);
                            movedInitially = ShellDragDropService.DidPerformedDropEffectMove(
                                scope.DataObject);
                        }
                    }
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadEx is not null)
                throw threadEx;

            Assert.IsTrue(created, "Shell GetUIObjectOf should create an IDataObject for files in the same folder.");
            Assert.IsTrue(hasHdrop, "Shell IDataObject must expose CF_HDROP.");
            Assert.IsTrue(hasShellIdList, "Shell IDataObject must expose Shell IDList Array (CFSTR_SHELLIDLIST) so Explorer offers 'Create shortcuts here'.");
            Assert.IsFalse(movedInitially);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string CreateTestRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-RightDragTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
