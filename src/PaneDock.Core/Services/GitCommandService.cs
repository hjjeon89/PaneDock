using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

/// <summary>
/// Detects installed Git tooling (TortoiseGit / Git CLI) and provides
/// environment-adaptive command arguments, parsing, and execution helpers.
/// </summary>
public static class GitCommandService
{
    private static readonly TimeSpan DefaultCliTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CloneCliTimeout = TimeSpan.FromMinutes(10);

    private static readonly IReadOnlyList<GitMenuActionItem> NonRepoMenuActions =
    [
        new(GitActionKind.Clone, "Clone (저장소 복제)", "원격 Git 저장소를 현재 폴더에 복제")
    ];

    private static readonly IReadOnlyList<GitMenuActionItem> MenuActions =
    [
        new(GitActionKind.Commit, "Commit (커밋)", "변경된 파일을 스테이징하고 커밋"),
        new(GitActionKind.Push, "Push (푸시)", "로컬 커밋을 원격 저장소에 푸시"),
        new(GitActionKind.Pull, "Pull (풀)", "원격 저장소 변경 사항 가져오기 및 병합"),
        new(GitActionKind.Fetch, "Fetch (패치)", "원격 저장소 최신 정보 가져오기"),
        new(GitActionKind.Revert, "Revert (변경 되돌리기)", "작업 중인 파일의 로컬 변경 사항 취소", IsDestructive: true, StartsGroup: true),
        new(GitActionKind.CleanUp, "Clean up (미추적 정리)", "추적되지 않은 파일·폴더 정리", IsDestructive: true),
        new(GitActionKind.SwitchBranch, "Switch / Checkout (브랜치 전환)", "다른 브랜치로 전환하거나 새 브랜치 생성", StartsGroup: true),
        new(GitActionKind.StashSave, "Stash Save (임시 저장)", "현재 변경 사항을 Stash에 임시 저장"),
        new(GitActionKind.StashPop, "Stash Pop (임시 저장 복원)", "저장된 Stash를 작업 트리에 복원"),
        new(GitActionKind.Log, "Show Log (커밋 로그)", "커밋 이력 보기", StartsGroup: true),
        new(GitActionKind.StatusDiff, "Diff / Status (변경 확인)", "수정된 파일 목록과 변경 내용 확인"),
        new(GitActionKind.Sync, "Sync (동기화)", "원격 저장소와 동기화 상태 확인·실행")
    ];

    public static IReadOnlyList<GitMenuActionItem> GetMenuActions() => MenuActions;

    public static IReadOnlyList<GitMenuActionItem> GetMenuActions(bool isGitRepository) =>
        isGitRepository ? MenuActions : NonRepoMenuActions;

    public static GitEnvironmentInfo DetectEnvironment(Func<string?>? readTortoiseRegistryPath = null) =>
        DetectEnvironment(
            File.Exists,
            readTortoiseRegistryPath,
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));

    public static GitEnvironmentInfo DetectEnvironment(
        Func<string, bool> fileExists,
        Func<string?>? readTortoiseRegistryPath,
        string? pathEnv,
        string? programFiles,
        string? programFilesX86)
    {
        ArgumentNullException.ThrowIfNull(fileExists);

        var tortoisePath = FindTortoiseGitProc(fileExists, readTortoiseRegistryPath, pathEnv, programFiles, programFilesX86);
        var gitCliPath = FindGitCli(fileExists, pathEnv, programFiles, programFilesX86);

        var backend = tortoisePath is not null
            ? GitToolBackend.TortoiseGit
            : gitCliPath is not null
                ? GitToolBackend.GitCli
                : GitToolBackend.None;

        return new GitEnvironmentInfo(backend, tortoisePath, gitCliPath);
    }

    private static string? FindTortoiseGitProc(
        Func<string, bool> fileExists,
        Func<string?>? readTortoiseRegistryPath,
        string? pathEnv,
        string? programFiles,
        string? programFilesX86)
    {
        var candidates = new List<string>();
        var registryPath = readTortoiseRegistryPath?.Invoke();
        if (!string.IsNullOrWhiteSpace(registryPath))
            candidates.Add(registryPath.Trim().Trim('"'));

        if (!string.IsNullOrWhiteSpace(programFiles))
            candidates.Add(Path.Combine(programFiles, "TortoiseGit", "bin", "TortoiseGitProc.exe"));
        if (!string.IsNullOrWhiteSpace(programFilesX86))
            candidates.Add(Path.Combine(programFilesX86, "TortoiseGit", "bin", "TortoiseGitProc.exe"));

        foreach (var candidate in candidates)
        {
            if (fileExists(candidate))
                return candidate;
        }

        return FindInPath(fileExists, pathEnv, "TortoiseGitProc.exe");
    }

    private static string? FindGitCli(
        Func<string, bool> fileExists,
        string? pathEnv,
        string? programFiles,
        string? programFilesX86)
    {
        var fromPath = FindInPath(fileExists, pathEnv, "git.exe");
        if (fromPath is not null)
            return fromPath;

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            candidates.Add(Path.Combine(programFiles, "Git", "cmd", "git.exe"));
            candidates.Add(Path.Combine(programFiles, "Git", "bin", "git.exe"));
        }
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            candidates.Add(Path.Combine(programFilesX86, "Git", "cmd", "git.exe"));
            candidates.Add(Path.Combine(programFilesX86, "Git", "bin", "git.exe"));
        }

        foreach (var candidate in candidates)
        {
            if (fileExists(candidate))
                return candidate;
        }

        return null;
    }

    private static string? FindInPath(Func<string, bool> fileExists, string? pathEnv, string executableName)
    {
        if (string.IsNullOrWhiteSpace(pathEnv))
            return null;

        foreach (var rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = rawDir.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
                continue;
            try
            {
                var candidate = Path.Combine(dir, executableName);
                if (fileExists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // Ignore malformed PATH entries.
            }
        }
        return null;
    }

    public static string GetTortoiseGitCommandName(GitActionKind action) => action switch
    {
        GitActionKind.Clone => "clone",
        GitActionKind.Commit => "commit",
        GitActionKind.Push => "push",
        GitActionKind.Pull => "pull",
        GitActionKind.Fetch => "fetch",
        GitActionKind.Revert => "revert",
        GitActionKind.CleanUp => "cleanup",
        GitActionKind.SwitchBranch => "switch",
        GitActionKind.StashSave => "stashsave",
        GitActionKind.StashPop => "stashpop",
        GitActionKind.Log => "log",
        GitActionKind.StatusDiff => "repostatus",
        GitActionKind.Sync => "sync",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
    };

    public static string ResolveTargetPath(GitActionKind action, string currentDirectory, string repositoryRoot)
    {
        if (action == GitActionKind.Clone)
        {
            return !string.IsNullOrWhiteSpace(currentDirectory) && !ExplorerLocations.IsThisPc(currentDirectory)
                ? NormalizeDirectoryPath(currentDirectory)
                : "";
        }

        var normalizedRoot = NormalizeDirectoryPath(repositoryRoot);
        if (action is GitActionKind.Push or GitActionKind.Pull or GitActionKind.Fetch
            or GitActionKind.Sync or GitActionKind.SwitchBranch or GitActionKind.StashSave or GitActionKind.StashPop)
            return normalizedRoot;

        if (string.IsNullOrWhiteSpace(currentDirectory) || ExplorerLocations.IsThisPc(currentDirectory))
            return normalizedRoot;

        var normalizedCurrent = NormalizeDirectoryPath(currentDirectory);
        if (IsSameOrSubdirectory(normalizedCurrent, normalizedRoot))
            return normalizedCurrent;

        return normalizedRoot;
    }

    public static IReadOnlyList<string> BuildTortoiseGitArguments(GitActionKind action, string targetPath)
    {
        var cmd = GetTortoiseGitCommandName(action);
        var normalized = NormalizeDirectoryPath(targetPath);
        return [$"/command:{cmd}", $"/path:{normalized}"];
    }

    public static bool TryStartTortoiseGit(
        string tortoiseGitProcPath,
        GitActionKind action,
        string targetPath,
        out Process? process,
        out string? error)
    {
        process = null;
        error = null;
        if (string.IsNullOrWhiteSpace(tortoiseGitProcPath))
        {
            error = "TortoiseGit 실행 파일 경로가 비어 있습니다.";
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = tortoiseGitProcPath,
            UseShellExecute = false
        };
        foreach (var arg in BuildTortoiseGitArguments(action, targetPath))
            startInfo.ArgumentList.Add(arg);

        try
        {
            process = Process.Start(startInfo);
            if (process is null)
            {
                error = "TortoiseGit 프로세스를 시작하지 못했습니다.";
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException
                                   or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    public static IReadOnlyList<GitRevertCandidate> ParseRevertCandidates(string porcelainZ)
    {
        if (string.IsNullOrEmpty(porcelainZ))
            return [];

        var results = new List<GitRevertCandidate>();
        var records = porcelainZ.Split('\0');
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            if (record.StartsWith("## ", StringComparison.Ordinal))
                continue;
            if (record.Length < 4 || record[2] != ' ')
                continue;

            var x = record[0];
            var y = record[1];
            if (x == '?' && y == '?')
                continue; // Untracked files are handled by Clean up, not Revert.

            var path = record[3..];
            var isNewlyAdded = x == 'A' || (x == 'R' && y == ' ');
            results.Add(new GitRevertCandidate(path, $"{x}{y}", isNewlyAdded));

            if (x is 'R' or 'C' || y is 'R' or 'C')
                i++; // Skip the secondary old-path NUL record.
        }
        return results;
    }

    public static IReadOnlyList<string> ParseCleanDryRunOutput(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return [];

        const string prefix = "Would remove ";
        var items = new List<string>();
        foreach (var rawLine in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var item = line[prefix.Length..].Trim();
                if (item.Length > 0)
                    items.Add(item);
            }
        }
        return items;
    }

    public static IReadOnlyList<string> ParseBranchNames(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return [];

        var branches = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var name = rawLine.Trim();
            if (name.Length > 0 && seen.Add(name))
                branches.Add(name);
        }
        return branches;
    }

    public static IReadOnlyList<GitStashEntry> ParseStashList(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return [];

        var entries = new List<GitStashEntry>();
        foreach (var rawLine in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;

            var reference = line[..colon].Trim();
            var summary = line[(colon + 1)..].Trim();
            if (reference.Length > 0)
                entries.Add(new GitStashEntry(reference, summary));
        }
        return entries;
    }

    public static IReadOnlyList<string> GetSimpleCliArguments(GitActionKind action) => action switch
    {
        GitActionKind.Push => ["push"],
        GitActionKind.Pull => ["pull"],
        GitActionKind.Fetch => ["fetch", "--all", "--prune"],
        GitActionKind.Log => ["log", "-n", "50", "--oneline", "--decorate", "--graph"],
        GitActionKind.StatusDiff => ["status", "--short", "--branch"],
        GitActionKind.Sync => ["fetch", "--all", "--prune"],
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "No simple CLI mapping for action.")
    };

    public static async Task<GitCliExecutionResult> RunGitCliAsync(
        string gitCliPath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        var normalizedDir = NormalizeDirectoryPath(workingDirectory);
        var commandDisplay = "git " + string.Join(' ', arguments.Select(FormatArgForDisplay));

        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = gitCliPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        process.StartInfo.ArgumentList.Add("-c");
        process.StartInfo.ArgumentList.Add("core.quotepath=false");
        process.StartInfo.ArgumentList.Add("-C");
        process.StartInfo.ArgumentList.Add(normalizedDir);
        foreach (var arg in arguments)
            process.StartInfo.ArgumentList.Add(arg);

        try
        {
            if (!process.Start())
                return new GitCliExecutionResult(false, -1, commandDisplay, "", "Git 프로세스를 시작하지 못했습니다.");

            using var timeoutCts = new CancellationTokenSource(timeout ?? DefaultCliTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            try
            {
                var stdoutTask = process.StandardOutput.ReadToEndAsync(linked.Token);
                var stderrTask = process.StandardError.ReadToEndAsync(linked.Token);
                await process.WaitForExitAsync(linked.Token);
                var stdout = await stdoutTask;
                var stderr = await stderrTask;
                return new GitCliExecutionResult(
                    process.ExitCode == 0,
                    process.ExitCode,
                    commandDisplay,
                    stdout,
                    stderr);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);

                var isTimeout = timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
                return new GitCliExecutionResult(
                    false,
                    -1,
                    commandDisplay,
                    "",
                    isTimeout ? "작업 제한 시간이 초과되었습니다." : "사용자가 작업을 중단했습니다.",
                    TimedOut: isTimeout,
                    Canceled: !isTimeout);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException
                                   or IOException or UnauthorizedAccessException)
        {
            return new GitCliExecutionResult(false, -1, commandDisplay, "", ex.Message);
        }
    }

    public static async Task<IReadOnlyList<GitRevertCandidate>> GetChangedEntriesForRevertAsync(
        string gitCliPath,
        string repositoryRoot,
        string? scopeDirectory,
        CancellationToken cancellationToken)
    {
        var normalizedRoot = NormalizeDirectoryPath(repositoryRoot);
        var args = new List<string> { "status", "--porcelain=v1", "-z" };
        if (!string.IsNullOrWhiteSpace(scopeDirectory))
        {
            var normalizedScope = NormalizeDirectoryPath(scopeDirectory);
            if (!string.Equals(normalizedScope, normalizedRoot, StringComparison.OrdinalIgnoreCase)
                && IsSameOrSubdirectory(normalizedScope, normalizedRoot))
            {
                var rel = Path.GetRelativePath(normalizedRoot, normalizedScope);
                if (!string.IsNullOrWhiteSpace(rel) && rel != ".")
                {
                    args.Add("--");
                    args.Add(rel);
                }
            }
        }

        var result = await RunGitCliAsync(gitCliPath, normalizedRoot, args, cancellationToken);
        return result.Succeeded ? ParseRevertCandidates(result.StandardOutput) : [];
    }

    public static async Task<GitCliExecutionResult> RevertPathsAsync(
        string gitCliPath,
        string repositoryRoot,
        IReadOnlyList<GitRevertCandidate> selected,
        CancellationToken cancellationToken)
    {
        if (selected.Count == 0)
            return new GitCliExecutionResult(false, -1, "git restore", "", "되돌릴 항목이 선택되지 않았습니다.");

        var normalizedRoot = NormalizeDirectoryPath(repositoryRoot);
        var newlyAdded = selected.Where(item => item.IsNewlyAdded).Select(item => item.RelativePath).ToArray();
        var tracked = selected.Where(item => !item.IsNewlyAdded).Select(item => item.RelativePath).ToArray();

        var outputs = new List<string>();
        var errors = new List<string>();
        var commands = new List<string>();
        var overallSuccess = true;
        var lastExitCode = 0;

        if (newlyAdded.Length > 0)
        {
            var resetArgs = new List<string> { "reset", "HEAD", "--" };
            resetArgs.AddRange(newlyAdded);
            var resetResult = await RunGitCliAsync(gitCliPath, normalizedRoot, resetArgs, cancellationToken);
            commands.Add(resetResult.CommandDisplay);
            if (!string.IsNullOrWhiteSpace(resetResult.StandardOutput))
                outputs.Add(resetResult.StandardOutput.TrimEnd());
            if (!string.IsNullOrWhiteSpace(resetResult.StandardError))
                errors.Add(resetResult.StandardError.TrimEnd());
            if (!resetResult.Succeeded)
            {
                overallSuccess = false;
                lastExitCode = resetResult.ExitCode;
                if (resetResult.Canceled || resetResult.TimedOut)
                    return resetResult;
            }
        }

        if (tracked.Length > 0)
        {
            var restoreArgs = new List<string> { "restore", "--staged", "--worktree", "--" };
            restoreArgs.AddRange(tracked);
            var restoreResult = await RunGitCliAsync(gitCliPath, normalizedRoot, restoreArgs, cancellationToken);
            commands.Add(restoreResult.CommandDisplay);
            if (!string.IsNullOrWhiteSpace(restoreResult.StandardOutput))
                outputs.Add(restoreResult.StandardOutput.TrimEnd());
            if (!string.IsNullOrWhiteSpace(restoreResult.StandardError))
                errors.Add(restoreResult.StandardError.TrimEnd());
            if (!restoreResult.Succeeded)
            {
                overallSuccess = false;
                lastExitCode = restoreResult.ExitCode;
            }
        }

        return new GitCliExecutionResult(
            overallSuccess,
            lastExitCode,
            string.Join(" && ", commands),
            string.Join(Environment.NewLine, outputs),
            string.Join(Environment.NewLine, errors));
    }

    public static async Task<IReadOnlyList<string>> GetCleanUpPreviewAsync(
        string gitCliPath,
        string repositoryRoot,
        string? scopeDirectory,
        bool includeIgnored,
        CancellationToken cancellationToken)
    {
        var workDir = ResolveCleanUpDirectory(repositoryRoot, scopeDirectory);
        var flag = includeIgnored ? "-ndx" : "-nd";
        var result = await RunGitCliAsync(gitCliPath, workDir, ["clean", flag], cancellationToken);
        return result.Succeeded ? ParseCleanDryRunOutput(result.StandardOutput) : [];
    }

    public static Task<GitCliExecutionResult> ExecuteCleanUpAsync(
        string gitCliPath,
        string repositoryRoot,
        string? scopeDirectory,
        bool includeIgnored,
        CancellationToken cancellationToken)
    {
        var workDir = ResolveCleanUpDirectory(repositoryRoot, scopeDirectory);
        var flag = includeIgnored ? "-fdx" : "-fd";
        return RunGitCliAsync(gitCliPath, workDir, ["clean", flag], cancellationToken);
    }

    public static async Task<GitCliExecutionResult> CommitAsync(
        string gitCliPath,
        string repositoryRoot,
        string message,
        bool stageAll,
        CancellationToken cancellationToken)
    {
        var trimmedMessage = message?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(trimmedMessage))
            return new GitCliExecutionResult(false, -1, "git commit", "", "커밋 메시지를 입력하세요.");

        var normalizedRoot = NormalizeDirectoryPath(repositoryRoot);
        var outputs = new List<string>();
        var errors = new List<string>();
        var commands = new List<string>();

        if (stageAll)
        {
            var addResult = await RunGitCliAsync(gitCliPath, normalizedRoot, ["add", "-A"], cancellationToken);
            commands.Add(addResult.CommandDisplay);
            if (!string.IsNullOrWhiteSpace(addResult.StandardOutput))
                outputs.Add(addResult.StandardOutput.TrimEnd());
            if (!string.IsNullOrWhiteSpace(addResult.StandardError))
                errors.Add(addResult.StandardError.TrimEnd());
            if (!addResult.Succeeded)
                return addResult;
        }

        var commitResult = await RunGitCliAsync(
            gitCliPath,
            normalizedRoot,
            ["commit", "-m", trimmedMessage],
            cancellationToken);
        commands.Add(commitResult.CommandDisplay);
        if (!string.IsNullOrWhiteSpace(commitResult.StandardOutput))
            outputs.Add(commitResult.StandardOutput.TrimEnd());
        if (!string.IsNullOrWhiteSpace(commitResult.StandardError))
            errors.Add(commitResult.StandardError.TrimEnd());

        return new GitCliExecutionResult(
            commitResult.Succeeded,
            commitResult.ExitCode,
            string.Join(" && ", commands),
            string.Join(Environment.NewLine, outputs),
            string.Join(Environment.NewLine, errors),
            commitResult.TimedOut,
            commitResult.Canceled);
    }

    public static async Task<IReadOnlyList<string>> GetLocalBranchesAsync(
        string gitCliPath,
        string repositoryRoot,
        CancellationToken cancellationToken)
    {
        var result = await RunGitCliAsync(
            gitCliPath,
            NormalizeDirectoryPath(repositoryRoot),
            ["branch", "--format=%(refname:short)"],
            cancellationToken);
        return result.Succeeded ? ParseBranchNames(result.StandardOutput) : [];
    }

    public static Task<GitCliExecutionResult> SwitchBranchAsync(
        string gitCliPath,
        string repositoryRoot,
        string branchName,
        bool createNew,
        CancellationToken cancellationToken)
    {
        var trimmed = branchName?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(trimmed))
            return Task.FromResult(new GitCliExecutionResult(false, -1, "git switch", "", "브랜치 이름을 입력하세요."));

        IReadOnlyList<string> args = createNew
            ? ["switch", "-c", trimmed]
            : ["switch", trimmed];
        return RunGitCliAsync(gitCliPath, NormalizeDirectoryPath(repositoryRoot), args, cancellationToken);
    }

    public static Task<GitCliExecutionResult> StashSaveAsync(
        string gitCliPath,
        string repositoryRoot,
        string? message,
        bool includeUntracked,
        CancellationToken cancellationToken)
    {
        var args = new List<string> { "stash", "push" };
        if (includeUntracked)
            args.Add("-u");
        var trimmed = message?.Trim();
        if (!string.IsNullOrWhiteSpace(trimmed))
        {
            args.Add("-m");
            args.Add(trimmed);
        }
        return RunGitCliAsync(gitCliPath, NormalizeDirectoryPath(repositoryRoot), args, cancellationToken);
    }

    public static async Task<IReadOnlyList<GitStashEntry>> GetStashListAsync(
        string gitCliPath,
        string repositoryRoot,
        CancellationToken cancellationToken)
    {
        var result = await RunGitCliAsync(
            gitCliPath,
            NormalizeDirectoryPath(repositoryRoot),
            ["stash", "list"],
            cancellationToken);
        return result.Succeeded ? ParseStashList(result.StandardOutput) : [];
    }

    public static Task<GitCliExecutionResult> StashPopAsync(
        string gitCliPath,
        string repositoryRoot,
        string? stashReference,
        CancellationToken cancellationToken)
    {
        var args = new List<string> { "stash", "pop" };
        if (!string.IsNullOrWhiteSpace(stashReference))
            args.Add(stashReference.Trim());
        return RunGitCliAsync(gitCliPath, NormalizeDirectoryPath(repositoryRoot), args, cancellationToken);
    }

    public static string SuggestCloneDirectoryName(string? repositoryUrl)
    {
        var trimmed = repositoryUrl?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return "";

        var withoutTrailing = trimmed.TrimEnd('/', '\\');
        if (withoutTrailing.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            withoutTrailing = withoutTrailing[..^4];

        var lastSlash = withoutTrailing.LastIndexOfAny(['/', '\\', ':']);
        var candidate = lastSlash >= 0 ? withoutTrailing[(lastSlash + 1)..] : withoutTrailing;
        candidate = candidate.Trim();

        if (candidate.Length == 0 || candidate is "." or ".." || candidate.StartsWith('-'))
            return "";

        var invalidChars = Path.GetInvalidFileNameChars();
        return candidate.IndexOfAny(invalidChars) >= 0 ? "" : candidate;
    }

    public static string? ValidateCloneInputs(string? repositoryUrl, string? targetFolderName)
    {
        var trimmedUrl = repositoryUrl?.Trim() ?? "";
        if (trimmedUrl.Length == 0)
            return "원격 저장소 URL을 입력하세요.";
        if (trimmedUrl.StartsWith('-'))
            return "저장소 URL은 '-'로 시작할 수 없습니다.";

        var trimmedFolder = targetFolderName?.Trim() ?? "";
        if (trimmedFolder.Length > 0)
        {
            if (trimmedFolder is "." or "..")
                return "대상 폴더 이름으로 '.' 또는 '..'을 사용할 수 없습니다.";
            if (trimmedFolder.StartsWith('-'))
                return "대상 폴더 이름은 '-'로 시작할 수 없습니다.";
            if (trimmedFolder.Contains('/') || trimmedFolder.Contains('\\')
                || trimmedFolder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "대상 폴더 이름에 사용할 수 없는 문자가 포함되어 있습니다.";
        }

        return null;
    }

    public static Task<GitCliExecutionResult> CloneAsync(
        string gitCliPath,
        string parentDirectory,
        string repositoryUrl,
        string? targetFolderName,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateCloneInputs(repositoryUrl, targetFolderName);
        if (validationError is not null)
            return Task.FromResult(new GitCliExecutionResult(false, -1, "git clone", "", validationError));

        var trimmedUrl = repositoryUrl.Trim();
        var trimmedFolder = targetFolderName?.Trim();
        var args = new List<string> { "clone", "--progress", "--", trimmedUrl };
        if (!string.IsNullOrWhiteSpace(trimmedFolder))
            args.Add(trimmedFolder);

        return RunGitCliAsync(
            gitCliPath,
            NormalizeDirectoryPath(parentDirectory),
            args,
            cancellationToken,
            timeout: CloneCliTimeout);
    }

    private static string ResolveCleanUpDirectory(string repositoryRoot, string? scopeDirectory)
    {
        var normalizedRoot = NormalizeDirectoryPath(repositoryRoot);
        if (string.IsNullOrWhiteSpace(scopeDirectory) || ExplorerLocations.IsThisPc(scopeDirectory))
            return normalizedRoot;

        var normalizedScope = NormalizeDirectoryPath(scopeDirectory);
        return IsSameOrSubdirectory(normalizedScope, normalizedRoot) ? normalizedScope : normalizedRoot;
    }

    private static string NormalizeDirectoryPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root)
            && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            return full;
        return Path.TrimEndingDirectorySeparator(full);
    }

    private static bool IsSameOrSubdirectory(string candidate, string root)
    {
        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
            return true;
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatArgForDisplay(string arg) =>
        arg.Contains(' ') || arg.Contains('\t') ? $"\"{arg}\"" : arg;
}
