using System.ComponentModel;
using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class GitCommandTests
{
    [TestMethod]
    public void DetectEnvironmentPrioritizesTortoiseGitThenGitCliThenNone()
    {
        const string tortoiseReg = @"C:\Custom\TortoiseGit\bin\TortoiseGitProc.exe";
        const string gitPath = @"C:\Tools\Git\git.exe";
        const string pathEnv = @"C:\Windows\System32;C:\Tools\Git";

        var both = GitCommandService.DetectEnvironment(
            p => p.Equals(tortoiseReg, StringComparison.OrdinalIgnoreCase)
                 || p.Equals(gitPath, StringComparison.OrdinalIgnoreCase),
            () => tortoiseReg,
            pathEnv,
            @"C:\Program Files",
            @"C:\Program Files (x86)");
        Assert.AreEqual(GitToolBackend.TortoiseGit, both.PreferredBackend);
        Assert.AreEqual(tortoiseReg, both.TortoiseGitProcPath);
        Assert.AreEqual(gitPath, both.GitCliPath);
        Assert.IsTrue(both.IsAvailable);
        Assert.AreEqual("TortoiseGit", both.BackendDisplayName);

        var cliOnly = GitCommandService.DetectEnvironment(
            p => p.Equals(gitPath, StringComparison.OrdinalIgnoreCase),
            () => null,
            pathEnv,
            @"C:\Program Files",
            @"C:\Program Files (x86)");
        Assert.AreEqual(GitToolBackend.GitCli, cliOnly.PreferredBackend);
        Assert.IsNull(cliOnly.TortoiseGitProcPath);
        Assert.AreEqual(gitPath, cliOnly.GitCliPath);
        Assert.IsTrue(cliOnly.IsAvailable);
        Assert.AreEqual("Git CLI", cliOnly.BackendDisplayName);

        var neither = GitCommandService.DetectEnvironment(
            _ => false,
            () => null,
            pathEnv,
            @"C:\Program Files",
            @"C:\Program Files (x86)");
        Assert.AreEqual(GitToolBackend.None, neither.PreferredBackend);
        Assert.IsFalse(neither.IsAvailable);
        Assert.AreEqual("Git 미설치", neither.BackendDisplayName);
    }

    [TestMethod]
    public void MenuActionsAndTortoiseGitArgumentsAreConsistent()
    {
        var actions = GitCommandService.GetMenuActions();
        var kinds = actions.Select(a => a.Action).ToArray();
        Assert.AreEqual(12, kinds.Length);
        CollectionAssert.Contains(kinds, GitActionKind.Commit);
        CollectionAssert.Contains(kinds, GitActionKind.Push);
        CollectionAssert.Contains(kinds, GitActionKind.Pull);
        CollectionAssert.Contains(kinds, GitActionKind.Fetch);
        CollectionAssert.Contains(kinds, GitActionKind.Revert);
        CollectionAssert.Contains(kinds, GitActionKind.CleanUp);
        CollectionAssert.Contains(kinds, GitActionKind.SwitchBranch);
        CollectionAssert.Contains(kinds, GitActionKind.StashSave);
        CollectionAssert.Contains(kinds, GitActionKind.StashPop);
        CollectionAssert.Contains(kinds, GitActionKind.Log);
        CollectionAssert.Contains(kinds, GitActionKind.StatusDiff);
        CollectionAssert.Contains(kinds, GitActionKind.Sync);

        Assert.AreEqual("commit", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Commit));
        Assert.AreEqual("push", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Push));
        Assert.AreEqual("pull", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Pull));
        Assert.AreEqual("fetch", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Fetch));
        Assert.AreEqual("revert", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Revert));
        Assert.AreEqual("cleanup", GitCommandService.GetTortoiseGitCommandName(GitActionKind.CleanUp));
        Assert.AreEqual("switch", GitCommandService.GetTortoiseGitCommandName(GitActionKind.SwitchBranch));
        Assert.AreEqual("stashsave", GitCommandService.GetTortoiseGitCommandName(GitActionKind.StashSave));
        Assert.AreEqual("stashpop", GitCommandService.GetTortoiseGitCommandName(GitActionKind.StashPop));
        Assert.AreEqual("log", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Log));
        Assert.AreEqual("repostatus", GitCommandService.GetTortoiseGitCommandName(GitActionKind.StatusDiff));
        Assert.AreEqual("sync", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Sync));

        var repoRoot = @"C:\Work\PaneDock";
        var subDir = @"C:\Work\PaneDock\src\PaneDock.App";
        Assert.AreEqual(repoRoot, GitCommandService.ResolveTargetPath(GitActionKind.Push, subDir, repoRoot));
        Assert.AreEqual(repoRoot, GitCommandService.ResolveTargetPath(GitActionKind.Pull, subDir, repoRoot));
        Assert.AreEqual(subDir, GitCommandService.ResolveTargetPath(GitActionKind.Commit, subDir, repoRoot));
        Assert.AreEqual(subDir, GitCommandService.ResolveTargetPath(GitActionKind.CleanUp, subDir, repoRoot));
        Assert.AreEqual(repoRoot, GitCommandService.ResolveTargetPath(GitActionKind.Commit, @"D:\Other", repoRoot));

        var args = GitCommandService.BuildTortoiseGitArguments(GitActionKind.Commit, @"C:\Work\PaneDock\");
        CollectionAssert.AreEqual(new[] { "/command:commit", @"/path:C:\Work\PaneDock" }, args.ToArray());

        var nonRepoActions = GitCommandService.GetMenuActions(isGitRepository: false);
        Assert.AreEqual(1, nonRepoActions.Count);
        Assert.AreEqual(GitActionKind.Clone, nonRepoActions[0].Action);
        Assert.AreEqual("clone", GitCommandService.GetTortoiseGitCommandName(GitActionKind.Clone));
        Assert.AreEqual(@"D:\Repos", GitCommandService.ResolveTargetPath(GitActionKind.Clone, @"D:\Repos\", ""));
        CollectionAssert.AreEqual(
            new[] { "/command:clone", @"/path:D:\Repos" },
            GitCommandService.BuildTortoiseGitArguments(GitActionKind.Clone, @"D:\Repos\").ToArray());
    }

    [TestMethod]
    public void CloneHelpersSuggestNamesAndValidateInputs()
    {
        Assert.AreEqual("PaneDock", GitCommandService.SuggestCloneDirectoryName("https://github.com/hjjeon89/PaneDock.git"));
        Assert.AreEqual("PaneDock", GitCommandService.SuggestCloneDirectoryName("https://github.com/hjjeon89/PaneDock/"));
        Assert.AreEqual("my-repo", GitCommandService.SuggestCloneDirectoryName("git@github.com:org/my-repo.git"));
        Assert.AreEqual("", GitCommandService.SuggestCloneDirectoryName(""));
        Assert.AreEqual("", GitCommandService.SuggestCloneDirectoryName("-bad"));

        Assert.IsNull(GitCommandService.ValidateCloneInputs("https://github.com/hjjeon89/PaneDock.git", null));
        Assert.IsNull(GitCommandService.ValidateCloneInputs("https://github.com/hjjeon89/PaneDock.git", "custom_dir"));
        Assert.IsNotNull(GitCommandService.ValidateCloneInputs("", null));
        Assert.IsNotNull(GitCommandService.ValidateCloneInputs("--upload-pack=evil", null));
        Assert.IsNotNull(GitCommandService.ValidateCloneInputs("https://example.com/a.git", ".."));
        Assert.IsNotNull(GitCommandService.ValidateCloneInputs("https://example.com/a.git", "a/b"));
        Assert.IsNotNull(GitCommandService.ValidateCloneInputs("https://example.com/a.git", "-bad"));
    }

    [TestMethod]
    public async Task RealGitCliCloneClonesLocalRepository()
    {
        var env = GitCommandService.DetectEnvironment();
        if (!env.HasGitCli || env.GitCliPath is null)
            return;

        var root = Path.Combine(Path.GetTempPath(), "PaneDock-git-clone-" + Guid.NewGuid().ToString("N"));
        try
        {
            var sourceRepo = Path.Combine(root, "source-repo");
            var destParent = Path.Combine(root, "dest");
            Directory.CreateDirectory(sourceRepo);
            Directory.CreateDirectory(destParent);

            await GitCommandService.RunGitCliAsync(env.GitCliPath, sourceRepo, ["init", "-q"], CancellationToken.None);
            await GitCommandService.RunGitCliAsync(env.GitCliPath, sourceRepo, ["config", "user.name", "PaneDock Test"], CancellationToken.None);
            await GitCommandService.RunGitCliAsync(env.GitCliPath, sourceRepo, ["config", "user.email", "panedock@example.invalid"], CancellationToken.None);
            File.WriteAllText(Path.Combine(sourceRepo, "hello.txt"), "hello clone");
            var commit = await GitCommandService.CommitAsync(env.GitCliPath, sourceRepo, "init", stageAll: true, CancellationToken.None);
            Assert.IsTrue(commit.Succeeded, commit.GetCombinedOutput());

            var cloneResult = await GitCommandService.CloneAsync(
                env.GitCliPath, destParent, sourceRepo, "cloned-copy", CancellationToken.None);
            Assert.IsTrue(cloneResult.Succeeded, cloneResult.GetCombinedOutput());
            Assert.IsTrue(File.Exists(Path.Combine(destParent, "cloned-copy", "hello.txt")));
            Assert.AreEqual("hello clone", File.ReadAllText(Path.Combine(destParent, "cloned-copy", "hello.txt")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions
                         {
                             RecurseSubdirectories = true,
                             AttributesToSkip = 0
                         }))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestMethod]
    public void ParsesRevertCandidatesAndCleanDryRunOutput()
    {
        var porcelain = "## main...origin/main\0"
            + " M src/edited.cs\0"
            + "A  src/new_staged.cs\0"
            + "R  src/renamed.cs\0src/old_name.cs\0"
            + "?? untracked.txt\0";

        var candidates = GitCommandService.ParseRevertCandidates(porcelain);
        Assert.AreEqual(3, candidates.Count);
        Assert.AreEqual("src/edited.cs", candidates[0].RelativePath);
        Assert.IsFalse(candidates[0].IsNewlyAdded);
        Assert.AreEqual("src/new_staged.cs", candidates[1].RelativePath);
        Assert.IsTrue(candidates[1].IsNewlyAdded);
        Assert.AreEqual("src/renamed.cs", candidates[2].RelativePath);
        Assert.IsTrue(candidates[2].IsNewlyAdded);

        const string cleanStdout = """
            Would remove temp.log
            Would remove build/output/
            """;
        var cleanItems = GitCommandService.ParseCleanDryRunOutput(cleanStdout);
        CollectionAssert.AreEqual(new[] { "temp.log", "build/output/" }, cleanItems.ToArray());

        var branches = GitCommandService.ParseBranchNames("main\nfeature/v1.4\nmain\n");
        CollectionAssert.AreEqual(new[] { "main", "feature/v1.4" }, branches.ToArray());

        var stashes = GitCommandService.ParseStashList(
            "stash@{0}: WIP on main: abc1234 work\nstash@{1}: On dev: def5678 test\n");
        Assert.AreEqual(2, stashes.Count);
        Assert.AreEqual("stash@{0}", stashes[0].Reference);
        Assert.AreEqual("WIP on main: abc1234 work", stashes[0].Summary);
    }

    [TestMethod]
    public async Task RealGitCliCommitRevertAndCleanUpWorkSafely()
    {
        var env = GitCommandService.DetectEnvironment();
        if (!env.HasGitCli || env.GitCliPath is null)
            return;

        var root = Path.Combine(Path.GetTempPath(), "PaneDock-git-cmd-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            await GitCommandService.RunGitCliAsync(env.GitCliPath, root, ["init", "-q"], CancellationToken.None);
            await GitCommandService.RunGitCliAsync(env.GitCliPath, root, ["config", "user.name", "PaneDock Test"], CancellationToken.None);
            await GitCommandService.RunGitCliAsync(env.GitCliPath, root, ["config", "user.email", "panedock@example.invalid"], CancellationToken.None);

            var trackedFile = Path.Combine(root, "readme.txt");
            File.WriteAllText(trackedFile, "v1");
            var commitResult = await GitCommandService.CommitAsync(
                env.GitCliPath, root, "initial commit", stageAll: true, CancellationToken.None);
            Assert.IsTrue(commitResult.Succeeded, commitResult.GetCombinedOutput());

            // Modify tracked file and create an untracked file.
            File.WriteAllText(trackedFile, "v2-modified");
            var untrackedFile = Path.Combine(root, "scratch.tmp");
            File.WriteAllText(untrackedFile, "untracked");

            // Revert candidates should exclude untracked files.
            var candidates = await GitCommandService.GetChangedEntriesForRevertAsync(
                env.GitCliPath, root, null, CancellationToken.None);
            Assert.AreEqual(1, candidates.Count);
            Assert.AreEqual("readme.txt", candidates[0].RelativePath);

            // Revert tracked file back to v1; untracked file remains untouched.
            var revertResult = await GitCommandService.RevertPathsAsync(
                env.GitCliPath, root, candidates, CancellationToken.None);
            Assert.IsTrue(revertResult.Succeeded, revertResult.GetCombinedOutput());
            Assert.AreEqual("v1", File.ReadAllText(trackedFile));
            Assert.IsTrue(File.Exists(untrackedFile));

            // Clean up dry-run and execution should remove the untracked file.
            var preview = await GitCommandService.GetCleanUpPreviewAsync(
                env.GitCliPath, root, null, includeIgnored: false, CancellationToken.None);
            CollectionAssert.AreEqual(new[] { "scratch.tmp" }, preview.ToArray());

            var cleanResult = await GitCommandService.ExecuteCleanUpAsync(
                env.GitCliPath, root, null, includeIgnored: false, CancellationToken.None);
            Assert.IsTrue(cleanResult.Succeeded, cleanResult.GetCombinedOutput());
            Assert.IsFalse(File.Exists(untrackedFile));

            // Switch -c to a new branch, stash a change, list stashes, and pop it back.
            var switchResult = await GitCommandService.SwitchBranchAsync(
                env.GitCliPath, root, "feature/test-branch", createNew: true, CancellationToken.None);
            Assert.IsTrue(switchResult.Succeeded, switchResult.GetCombinedOutput());
            var localBranches = await GitCommandService.GetLocalBranchesAsync(
                env.GitCliPath, root, CancellationToken.None);
            CollectionAssert.Contains(localBranches.ToArray(), "feature/test-branch");

            File.WriteAllText(trackedFile, "v3-stashed");
            var stashSave = await GitCommandService.StashSaveAsync(
                env.GitCliPath, root, "save-msg", includeUntracked: false, CancellationToken.None);
            Assert.IsTrue(stashSave.Succeeded, stashSave.GetCombinedOutput());
            Assert.AreEqual("v1", File.ReadAllText(trackedFile));

            var stashList = await GitCommandService.GetStashListAsync(
                env.GitCliPath, root, CancellationToken.None);
            Assert.AreEqual(1, stashList.Count);
            StringAssert.Contains(stashList[0].Summary, "save-msg");

            var stashPop = await GitCommandService.StashPopAsync(
                env.GitCliPath, root, stashList[0].Reference, CancellationToken.None);
            Assert.IsTrue(stashPop.Succeeded, stashPop.GetCombinedOutput());
            Assert.AreEqual("v3-stashed", File.ReadAllText(trackedFile));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions
                         {
                             RecurseSubdirectories = true,
                             AttributesToSkip = 0
                         }))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
