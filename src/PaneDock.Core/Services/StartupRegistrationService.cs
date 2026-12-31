namespace PaneDock.Core.Services;

/// <summary>
/// Pure helper logic for resolving PaneDock's executable path and formatting/parsing
/// the Windows per-user Run registry command (<c>HKCU\...\Run</c>).
/// </summary>
public static class StartupRegistrationService
{
    public const string RunRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string AppValueName = "PaneDock";

    public static string? ResolveExecutablePath(
        string? processPath,
        string? baseDirectory,
        Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);

        if (!string.IsNullOrWhiteSpace(processPath))
        {
            var full = Path.GetFullPath(processPath.Trim());
            var fileName = Path.GetFileName(full);
            if (full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                return full;
            }
        }

        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            var candidate = Path.GetFullPath(Path.Combine(baseDirectory.Trim(), "PaneDock.exe"));
            if (fileExists(candidate))
                return candidate;
        }

        return null;
    }

    public static string BuildStartupCommand(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("실행 파일 경로가 비어 있습니다.", nameof(executablePath));

        return $"\"{Path.GetFullPath(executablePath.Trim())}\"";
    }

    public static string? ExtractExecutablePath(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return null;

        var trimmed = commandLine.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
                return trimmed[1..endQuote];
            return null;
        }

        var exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex > 0)
            return trimmed[..(exeIndex + 4)];

        var firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? trimmed[..firstSpace] : trimmed;
    }

    public static bool IsRegistered(string? registeredCommand, string? expectedExecutablePath = null)
    {
        var extracted = ExtractExecutablePath(registeredCommand);
        if (string.IsNullOrWhiteSpace(extracted))
            return false;

        if (!string.IsNullOrWhiteSpace(expectedExecutablePath))
        {
            try
            {
                if (string.Equals(
                    Path.GetFullPath(extracted),
                    Path.GetFullPath(expectedExecutablePath),
                    StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch (ArgumentException)
            {
                // Fall back to executable file name match below.
            }
        }

        return string.Equals(
            Path.GetFileName(extracted),
            "PaneDock.exe",
            StringComparison.OrdinalIgnoreCase);
    }
}
