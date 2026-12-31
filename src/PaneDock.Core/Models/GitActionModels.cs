namespace PaneDock.Core.Models;

public enum GitToolBackend
{
    None,
    TortoiseGit,
    GitCli
}

public enum GitActionKind
{
    Clone,
    Commit,
    Push,
    Pull,
    Fetch,
    Revert,
    CleanUp,
    SwitchBranch,
    StashSave,
    StashPop,
    Log,
    StatusDiff,
    Sync
}

public sealed record GitEnvironmentInfo(
    GitToolBackend PreferredBackend,
    string? TortoiseGitProcPath,
    string? GitCliPath)
{
    public bool HasTortoiseGit => !string.IsNullOrWhiteSpace(TortoiseGitProcPath);
    public bool HasGitCli => !string.IsNullOrWhiteSpace(GitCliPath);
    public bool IsAvailable => PreferredBackend != GitToolBackend.None;

    public string BackendDisplayName => PreferredBackend switch
    {
        GitToolBackend.TortoiseGit => "TortoiseGit",
        GitToolBackend.GitCli => "Git CLI",
        _ => "Git 미설치"
    };
}

public sealed record GitMenuActionItem(
    GitActionKind Action,
    string Label,
    string Description,
    bool IsDestructive = false,
    bool StartsGroup = false);

public sealed record GitRevertCandidate(
    string RelativePath,
    string StatusCode,
    bool IsNewlyAdded);

public sealed record GitStashEntry(
    string Reference,
    string Summary);

public sealed record GitCliExecutionResult(
    bool Succeeded,
    int ExitCode,
    string CommandDisplay,
    string StandardOutput,
    string StandardError,
    bool TimedOut = false,
    bool Canceled = false)
{
    public string GetCombinedOutput()
    {
        var stdout = StandardOutput.TrimEnd();
        var stderr = StandardError.TrimEnd();
        if (stdout.Length > 0 && stderr.Length > 0)
            return stdout + Environment.NewLine + Environment.NewLine + stderr;
        if (stdout.Length > 0)
            return stdout;
        if (stderr.Length > 0)
            return stderr;
        if (Canceled)
            return "사용자가 작업을 중단했습니다.";
        if (TimedOut)
            return "작업 제한 시간이 초과되었습니다.";
        return Succeeded ? "(출력 없음 · 완료)" : $"(종료 코드: {ExitCode})";
    }
}
