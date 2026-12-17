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
    private CancellationTokenSource? _checkCancellation;
    private UpdateCheckResult? _latestResult;

    public UpdateNotesWindow(
        Version currentVersion,
        UpdateCheckResult? cachedResult,
        Func<CancellationToken, Task<UpdateCheckResult>> checkAsync)
    {
        InitializeComponent();
        _currentVersion = UpdateCheckService.NormalizeVersion(currentVersion);
        _latestResult = cachedResult;
        _checkAsync = checkAsync;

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
        }
        else if (!result.Succeeded)
        {
            StatusText.Text = "오프라인이거나 GitHub 조회에 실패해 내장된 최근 변경 내용을 표시합니다.";
            OpenReleaseButton.Content = "GitHub 릴리스 열기";
        }
        else if (result.IsUpdateAvailable && result.LatestRelease is { } latest)
        {
            StatusText.Text = $"새 버전 V{latest.Version} 출시! GitHub 릴리스 페이지에서 설치 파일을 내려받아 업데이트할 수 있습니다.";
            OpenReleaseButton.Content = $"V{latest.Version} 릴리스 열기";
        }
        else if (result.LatestRelease is { } currentOrOlder)
        {
            StatusText.Text = $"현재 최신 버전을 사용 중입니다. (GitHub 공개 최신: V{currentOrOlder.Version})";
            OpenReleaseButton.Content = "GitHub 릴리스 열기";
        }
        else
        {
            StatusText.Text = "공개된 GitHub 릴리스를 찾지 못해 내장된 최근 변경 내용을 표시합니다.";
            OpenReleaseButton.Content = "GitHub 릴리스 열기";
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

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        if (!Uri.TryCreate(UpdateCheckService.ReleasesPageUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
            return;

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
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
