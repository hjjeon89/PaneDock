using System.Windows;
using System.Windows.Threading;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

public partial class ExplorerPane
{
    private static readonly GitStatusService GitStatuses = new();
    private readonly DispatcherTimer _gitStatusTimer = new()
    {
        Interval = TimeSpan.FromSeconds(5)
    };
    private int _gitRequestVersion;

    public string? GitRepositoryRoot { get; private set; }
    public event EventHandler? GitStatusChanged;
    public event Action<ExplorerPane, UIElement>? GitMenuRequested;

    public static readonly DependencyProperty GitSnapshotProperty =
        DependencyProperty.Register(nameof(GitSnapshot), typeof(GitRepositorySnapshot),
            typeof(ExplorerPane));

    public GitRepositorySnapshot? GitSnapshot
    {
        get => (GitRepositorySnapshot?)GetValue(GitSnapshotProperty);
        private set => SetValue(GitSnapshotProperty, value);
    }

    public void RefreshGitStatusNow(bool refreshFiles = false)
    {
        if (_disposed)
            return;
        if (refreshFiles && SelectedTab is { Path.Length: > 0 } tab && !ExplorerLocations.IsThisPc(tab.Path))
        {
            tab.RefreshTreeAfterSnapshot = true;
            RequestSnapshotRefresh(tab);
        }
        _ = RefreshGitStatusAsync(force: true);
    }

    private async Task RefreshGitStatusAsync(bool force = false)
    {
        var current = SelectedTab;
        var path = current?.Path;
        var version = ++_gitRequestVersion;
        if (_disposed || current is null || string.IsNullOrWhiteSpace(path)
            || ExplorerLocations.IsThisPc(path))
        {
            DisplayGitStatus(null, null);
            return;
        }

        // Repository lookup + Git CLI queries run outside the UI thread.
        // Detect repository root independently so TortoiseGit-only environments
        // still enable the Git menu even when git.exe is not on PATH.
        var repoRoot = await Task.Run(() => GitStatusService.FindRepositoryRoot(path));
        if (_disposed || version != _gitRequestVersion
            || !ReferenceEquals(SelectedTab, current)
            || !SamePath(path, current.Path))
            return;

        if (repoRoot is null)
        {
            DisplayGitStatus(null, null);
            return;
        }

        var snapshot = await GitStatuses.GetSnapshotAsync(path, force);
        if (_disposed || version != _gitRequestVersion
            || !ReferenceEquals(SelectedTab, current)
            || !SamePath(path, current.Path))
            return; // The user navigated to another folder or tab.

        DisplayGitStatus(snapshot, repoRoot);
    }

    private void DisplayGitStatus(GitRepositorySnapshot? snapshot, string? repoRoot)
    {
        if (!ReferenceEquals(GitSnapshot, snapshot))
            GitSnapshot = snapshot;
        GitRepositoryRoot = snapshot?.Root ?? repoRoot;

        var inRepo = GitRepositoryRoot is not null;
        GitBranchBadge.Visibility = inRepo ? Visibility.Visible : Visibility.Collapsed;
        GitBranchText.Text = !inRepo
            ? ""
            : snapshot is not null
                ? "⑂ " + snapshot.Branch
                : "⑂ Git";
        GitBranchBadge.ToolTip = !inRepo
            ? null
            : $"Git 저장소: {GitRepositoryRoot}"
              + (snapshot is not null ? $"\n브랜치: {snapshot.Branch}" : "")
              + "\n클릭하여 Git 메뉴 열기"
              + (snapshot is not null
                  ? "\n\n✓ 변경 없음 · ● 수정 중 · + 스테이징\n? 미추적 · ! 병합 충돌"
                  : "");
        GitStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void GitBranchBadge_Click(object sender, RoutedEventArgs e)
    {
        if (!IsActivePane)
            Activated?.Invoke(this, EventArgs.Empty);
        GitMenuRequested?.Invoke(this, GitBranchBadge);
    }
}
