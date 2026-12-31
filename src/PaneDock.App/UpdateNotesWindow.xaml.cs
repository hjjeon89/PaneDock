using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using PaneDock.App.Controls;
using PaneDock.Core.Services;

namespace PaneDock.App;

public partial class UpdateNotesWindow : Window
{
    private readonly Version _currentVersion;
    private readonly Func<CancellationToken, Task<UpdateCheckResult>> _checkAsync;
    private readonly Action<ReleaseNoteInfo>? _startUpdate;
    private CancellationTokenSource? _checkCancellation;
    private UpdateCheckResult? _latestResult;

    public UpdateNotesWindow(
        Version currentVersion,
        UpdateCheckResult? cachedResult,
        Func<CancellationToken, Task<UpdateCheckResult>> checkAsync,
        Action<ReleaseNoteInfo>? startUpdate = null)
    {
        InitializeComponent();
        _currentVersion = UpdateCheckService.NormalizeVersion(currentVersion);
        _latestResult = cachedResult;
        _checkAsync = checkAsync;
        _startUpdate = startUpdate;

        CurrentVersionText.Text = $"현재 버전: V{_currentVersion}";
        RenderResult(cachedResult);

        Loaded += async (_, _) =>
        {
            if (cachedResult is null || !cachedResult.Succeeded)
                await RunCheckAsync();
        };
        Closed += (_, _) =>
        {
            _checkCancellation?.Cancel();
            _checkCancellation?.Dispose();
        };
    }

    private void RenderResult(UpdateCheckResult? result)
    {
        _latestResult = result;
        NotesBox.Text = UpdateHistoryCatalog.BuildSummaryText(_currentVersion, result);

        if (result is null)
        {
            StatusText.Text = "GitHub 최신 릴리스 정보를 확인하는 중…";
            OpenReleaseButton.Content = "GitHub 릴리스 열기";
            UpdateNowButton.Visibility = Visibility.Collapsed;
        }
        else if (!result.Succeeded)
        {
            StatusText.Text = "오프라인이거나 GitHub 조회에 실패해 내장된 최근 변경 내용을 표시합니다.";
            OpenReleaseButton.Content = "GitHub 릴리스 열기";
            UpdateNowButton.Visibility = Visibility.Collapsed;
        }
        else if (result.IsUpdateAvailable && result.LatestRelease is { } latest)
        {
            StatusText.Text = $"새 버전 V{latest.Version} 출시! 지금 업데이트하거나 GitHub 릴리스 페이지에서 내려받을 수 있습니다.";
            OpenReleaseButton.Content = $"V{latest.Version} 릴리스 열기";
            if (_startUpdate is not null && UpdateCheckService.IsTrustedInstallerDownloadUrl(latest.InstallerDownloadUrl))
            {
                UpdateNowButton.Content = $"V{latest.Version} 업데이트";
                UpdateNowButton.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateNowButton.Visibility = Visibility.Collapsed;
            }
        }
        else if (result.LatestRelease is { } currentOrOlder)
        {
            StatusText.Text = $"현재 최신 버전을 사용 중입니다. (GitHub 공개 최신: V{currentOrOlder.Version})";
            OpenReleaseButton.Content = "GitHub 릴리스 열기";
            UpdateNowButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            StatusText.Text = "공개된 GitHub 릴리스를 찾지 못해 내장된 최근 변경 내용을 표시합니다.";
            OpenReleaseButton.Content = "GitHub 릴리스 열기";
            UpdateNowButton.Visibility = Visibility.Collapsed;
        }
    }

    private async Task RunCheckAsync()
    {
        _checkCancellation?.Cancel();
        _checkCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _checkCancellation = cts;

        RefreshButton.IsEnabled = false;
        StatusText.Text = "GitHub 최신 릴리스 정보를 확인하는 중…";
        try
        {
            var result = await _checkAsync(cts.Token);
            if (!cts.IsCancellationRequested)
                RenderResult(result);
        }
        finally
        {
            if (ReferenceEquals(_checkCancellation, cts))
                RefreshButton.IsEnabled = true;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await RunCheckAsync();

    private void UpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (_latestResult is { Succeeded: true, IsUpdateAvailable: true, LatestRelease: { } latest })
            _startUpdate?.Invoke(latest);
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        var targetUrl = _latestResult?.LatestRelease?.ReleaseUrl;
        var resolvedUrl = Uri.TryCreate(targetUrl, UriKind.Absolute, out var candidate)
                          && candidate.Scheme == Uri.UriSchemeHttps
            ? candidate.AbsoluteUri
            : UpdateCheckService.ReleasesPageUrl;

        try
        {
            Process.Start(new ProcessStartInfo(resolvedUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "브라우저 열기 실패",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
