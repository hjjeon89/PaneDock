using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class FileNameQueryMatcherTests
{
    [TestMethod]
    public void WildcardMatcherUsesExplorerWholeFilenameSemantics()
    {
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("dev.exe", "dev*.exe"));
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("devenv.exe", "dev*.exe"));
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("DEV_TOOL.EXE", "dev*.exe"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("mydev.exe", "dev*.exe"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("devenv.exe.bak", "dev*.exe"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("app.exe", "*.exe"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("app.exe.config", "*.exe"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("mydev.exe", "*dev*.exe"));
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("devenv.exe", "*dev*.exe"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("dev", "dev*"));
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("devenv.exe", "dev*"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("mydev.exe", "dev*"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("mydev", "*dev"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("mydev.exe", "*dev"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("dev1.exe", "dev?.exe"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("dev.exe", "dev?.exe"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("dev12.exe", "dev?.exe"));
    }

    [TestMethod]
    public void MatcherSupportsPlainSubstringsAndOperators()
    {
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("my_devenv_tool.exe", "devenv"));
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("devenv_tool.exe", "dev tool"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("devenv.exe", "dev tool"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("dev.exe", "dev*.exe | *.txt"));
        Assert.IsTrue(FileNameQueryMatcher.IsMatch("notes.txt", "dev*.exe | *.txt"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("notes.md", "dev*.exe | *.txt"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("dev.exe", "*.exe !*test*"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("dev_test.exe", "*.exe !*test*"));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("my dev tool.exe", "\"my dev*.exe\""));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("other dev tool.exe", "\"my dev*.exe\""));

        Assert.IsTrue(FileNameQueryMatcher.IsMatch("anything.txt", "   "));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("anything.txt", "|"));
        Assert.IsFalse(FileNameQueryMatcher.IsMatch("anything.txt", "!"));
    }

    [TestMethod]
    public async Task DirectDiskSearchSupportsWildcards()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-wildcard-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var names = new[]
            {
                "dev.exe", "devenv.exe", "dev_tool.exe", "mydev.exe",
                "devenv.exe.bak", "dev1.exe", "dev12.exe", "notes.txt"
            };
            foreach (var name in names)
                File.WriteAllText(Path.Combine(root, name), "");

            var service = new FileSearchService();

            var devExe = await service.SearchAsync(root, "dev*.exe", false, null, CancellationToken.None);
            CollectionAssert.AreEquivalent(
                new[] { "dev.exe", "devenv.exe", "dev_tool.exe", "dev1.exe", "dev12.exe" },
                devExe.Results.Select(r => r.Name).ToArray());

            var anyDevExe = await service.SearchAsync(root, "*dev*.exe", false, null, CancellationToken.None);
            CollectionAssert.AreEquivalent(
                new[] { "dev.exe", "devenv.exe", "dev_tool.exe", "mydev.exe", "dev1.exe", "dev12.exe" },
                anyDevExe.Results.Select(r => r.Name).ToArray());

            var singleChar = await service.SearchAsync(root, "dev?.exe", false, null, CancellationToken.None);
            CollectionAssert.AreEquivalent(
                new[] { "dev1.exe" },
                singleChar.Results.Select(r => r.Name).ToArray());

            var allExe = await service.SearchAsync(root, "*.exe", false, null, CancellationToken.None);
            CollectionAssert.AreEquivalent(
                new[] { "dev.exe", "devenv.exe", "dev_tool.exe", "mydev.exe", "dev1.exe", "dev12.exe" },
                allExe.Results.Select(r => r.Name).ToArray());

            var orQuery = await service.SearchAsync(root, "dev?.exe | *.txt", false, null, CancellationToken.None);
            CollectionAssert.AreEquivalent(
                new[] { "dev1.exe", "notes.txt" },
                orQuery.Results.Select(r => r.Name).ToArray());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void ExplorerItemFilterSupportsWildcardsAndPreservesDrives()
    {
        var devExe = new ExplorerEntry(@"C:\Tools\devenv.exe", "devenv.exe", ".exe", 10, DateTime.UtcNow, false);
        var myDevExe = new ExplorerEntry(@"C:\Tools\mydev.exe", "mydev.exe", ".exe", 10, DateTime.UtcNow, false);
        var drive = new ExplorerEntry("C:\\", "C:\\", "", 0, DateTime.UtcNow, true, IsDrive: true);

        Assert.IsTrue(ExplorerItemFilter.IsVisible(devExe, "dev*.exe", showHidden: false));
        Assert.IsFalse(ExplorerItemFilter.IsVisible(myDevExe, "dev*.exe", showHidden: false));
        Assert.IsTrue(ExplorerItemFilter.IsVisible(myDevExe, "*.exe", showHidden: false));
        Assert.IsTrue(ExplorerItemFilter.IsVisible(myDevExe, "mydev", showHidden: false));
        Assert.IsTrue(ExplorerItemFilter.IsVisible(drive, "dev*.exe", showHidden: false));
    }
}
