using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using PaneDock.Core.Services;

namespace PaneDock.App;

public partial class UpdatePromptWindow : Window
{
    private readonly Version _currentVersion;
    private readonly ReleaseNoteInfo _release;
    private readonly Func<string, string, IProgress<UpdateDownloadProgress>, CancellationToken, Task<string>> _downloadInstallerAsync;
    private readonly Action? _beforeLaunchInstaller;
    private readonly Action<string>? _launchInstaller;
    private readonly bool _hasDirectInstaller;
    private CancellationTokenSource? _downloadCancellation;
    private bool _isDownloading;
    private bool _updateLaunched;

    public bool SkipThisVersion => SkipVersionCheckBox.IsChecked == true && !_updateLaunched;
    public bool UpdateLaunched => _updateLaunched;

    public UpdatePromptWindow(
        Version currentVersion,
        ReleaseNoteInfo release,
        Func<string, string, IProgress<UpdateDownloadProgress>, CancellationToken, Task<string>> downloadInstallerAsync,
        Action? beforeLaunchInstaller = null,
        Action<string>? launchInstaller = null,
        bool autoStartDownload = false)
    {
        InitializeComponent();
        _currentVersion = UpdateCheckService.NormalizeVersion(currentVersion);
        _release = release ?? throw new ArgumentNullException(nameof(release));
        _downloadInstallerAsync = downloadInstallerAsync ?? throw new ArgumentNullException(nameof(downloadInstallerAsync));
        _beforeLaunchInstaller = beforeLaunchInstaller;
        _launchInstaller = launchInstaller;

        HeadlineText.Text = $"새 버전 V{_release.Version}이 출시되었습니다.";
        SubheadlineText.Text =
            $"현재 버전 V{_currentVersion} → 최신 버전 V{_release.Version} · 지금 업데이트하시겠습니까?";
        ReleaseNotesBox.Text = string.IsNullOrWhiteSpace(_release.Notes)
            ? "GitHub 릴리스 페이지에서 새 버전 설치 파일을 내려받아 업데이트할 수 있습니다."
            : _release.Notes;

        _hasDirectInstaller = UpdateCheckService.IsTrustedInstallerDownloadUrl(_release.InstallerDownloadUrl);
        if (!_hasDirectInstaller)
            UpdateNowButton.Content = "릴리스 페이지 열기";

        if (autoStartDownload && _hasDirectInstaller)
        {
            Loaded += async (_, _) => await StartDownloadAndInstallAsync();
        }

        Closed += (_, _) =>
        {
            _downloadCancellation?.Cancel();
            _downloadCancellation?.Dispose();
            _downloadCancellation = null;
        };
    }

    private async void UpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (!_hasDirectInstaller)
        {
            OpenReleasePage();
            Close();
            return;
        }

        await StartDownloadAndInstallAsync();
    }

    private async Task StartDownloadAndInstallAsync()
    {
        if (_isDownloading || _updateLaunched || !_hasDirectInstaller)
            return;

        _isDownloading = true;
        UpdateNowButton.IsEnabled = false;
        SkipVersionCheckBox.IsEnabled = false;
        LaterButton.Content = "다운로드 취소";
        DownloadProgressPanel.Visibility = Visibility.Visible;
        DownloadProgressBar.IsIndeterminate = true;
        DownloadProgressBar.Value = 0;
        DownloadStatusText.Text = $"V{_release.Version} 설치 파일 다운로드 준비 중…";

        _downloadCancellation?.Cancel();
        _downloadCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _downloadCancellation = cts;

        try
        {
            var destinationPath = UpdateCheckService.BuildInstallerCachePath(_release.Version);
            var progress = new Progress<UpdateDownloadProgress>(update =>
            {
                if (update.Fraction is { } fraction)
                {
                    DownloadProgressBar.IsIndeterminate = false;
                    DownloadProgressBar.Value = fraction * 100.0;
                    DownloadStatusText.Text =
                        $"설치 파일 다운로드 중… {FormatBytes(update.BytesReceived)} / {FormatBytes(update.TotalBytes!.Value)} ({fraction * 100.0:0}%)";
                }
                else
                {
                    DownloadProgressBar.IsIndeterminate = true;
                    DownloadStatusText.Text = $"설치 파일 다운로드 중… {FormatBytes(update.BytesReceived)}";
                }
            });

            var downloadedPath = await _downloadInstallerAsync(
                _release.InstallerDownloadUrl!,
                destinationPath,
                progress,
                cts.Token);

            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 100;
            DownloadStatusText.Text =
                "설치 파일을 실행하는 중… 잠시 후 자동으로 업데이트되고 다시 시작됩니다.";

            _beforeLaunchInstaller?.Invoke();
            (_launchInstaller ?? LaunchInstallerDefault)(downloadedPath);
            _updateLaunched = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 0;
            DownloadStatusText.Text = "다운로드를 취소했습니다.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                                   or InvalidOperationException or UnauthorizedAccessException or Win32Exception)
        {
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 0;
            DownloadStatusText.Text =
                $"자동 업데이트에 실패했습니다: {ex.Message}\n'릴리스 페이지' 버튼으로 직접 설치 파일을 내려받을 수 있습니다.";
        }
        finally
        {
            if (ReferenceEquals(_downloadCancellation, cts))
            {
                _downloadCancellation.Dispose();
                _downloadCancellation = null;
            }
            _isDownloading = false;
            UpdateNowButton.IsEnabled = true;
            SkipVersionCheckBox.IsEnabled = true;
            LaterButton.Content = "나중에";
        }
    }

    private static void LaunchInstallerDefault(string installerPath)
    {
        Process.Start(new ProcessStartInfo(installerPath)
        {
            Arguments = "modify",
            UseShellExecute = true
        });
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e) => OpenReleasePage();

    private void OpenReleasePage()
    {
        var targetUrl = Uri.TryCreate(_release.ReleaseUrl, UriKind.Absolute, out var candidate)
                        && candidate.Scheme == Uri.UriSchemeHttps
            ? candidate.AbsoluteUri
            : UpdateCheckService.ReleasesPageUrl;

        try
        {
            Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "브라우저 열기 실패",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Later_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloading)
        {
            _downloadCancellation?.Cancel();
            return;
        }
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_isDownloading)
                _downloadCancellation?.Cancel();
            else
                Close();
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L)
            return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        if (bytes >= 1024L)
            return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }
}
