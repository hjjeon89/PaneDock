using System.IO;
using System.Security;
using Microsoft.Win32;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

/// <summary>
/// Manages per-user Windows startup auto-run registration in
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.
/// </summary>
internal static class WindowsStartupRegistration
{
    public static string? GetCurrentExecutablePath() =>
        StartupRegistrationService.ResolveExecutablePath(
            Environment.ProcessPath,
            AppContext.BaseDirectory,
            File.Exists);

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistrationService.RunRegistrySubKey, writable: false);
            var registered = key?.GetValue(StartupRegistrationService.AppValueName) as string;
            return StartupRegistrationService.IsRegistered(registered, GetCurrentExecutablePath());
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static bool TrySetEnabled(bool enabled, out string? error)
    {
        error = null;
        try
        {
            if (enabled)
            {
                var exePath = GetCurrentExecutablePath();
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    error = "현재 PaneDock.exe 실행 경로를 확인할 수 없어 시작 프로그램에 등록할 수 없습니다.";
                    return false;
                }

                using var key = Registry.CurrentUser.CreateSubKey(StartupRegistrationService.RunRegistrySubKey, writable: true);
                if (key is null)
                {
                    error = "Windows 시작 프로그램 레지스트리 키를 열 수 없습니다.";
                    return false;
                }

                key.SetValue(
                    StartupRegistrationService.AppValueName,
                    StartupRegistrationService.BuildStartupCommand(exePath),
                    RegistryValueKind.String);
                return true;
            }

            using var existing = Registry.CurrentUser.OpenSubKey(StartupRegistrationService.RunRegistrySubKey, writable: true);
            existing?.DeleteValue(StartupRegistrationService.AppValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            error = ex.Message;
            return false;
        }
    }
}
