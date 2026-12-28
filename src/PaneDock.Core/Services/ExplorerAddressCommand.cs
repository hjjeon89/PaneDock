using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

public enum AddressShellCommand
{
    None,
    Cmd,
    PowerShell,
    PowerShellCore,
    WindowsTerminal
}

public sealed record AddressShellLaunch(
    AddressShellCommand Kind,
    string FileName,
    string DisplayName,
    IReadOnlyList<string> Arguments);

/// <summary>Commands accepted by the path entry box, separate from folder paths.</summary>
public static class ExplorerAddressCommand
{
    public static AddressShellCommand ParseShellCommand(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return AddressShellCommand.None;

        if (string.Equals(trimmed, "cmd", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "cmd.exe", StringComparison.OrdinalIgnoreCase))
            return AddressShellCommand.Cmd;

        if (string.Equals(trimmed, "powershell", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "powershell.exe", StringComparison.OrdinalIgnoreCase))
            return AddressShellCommand.PowerShell;

        if (string.Equals(trimmed, "pwsh", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "pwsh.exe", StringComparison.OrdinalIgnoreCase))
            return AddressShellCommand.PowerShellCore;

        if (string.Equals(trimmed, "wt", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "wt.exe", StringComparison.OrdinalIgnoreCase))
            return AddressShellCommand.WindowsTerminal;

        return AddressShellCommand.None;
    }

    public static bool IsCommandPrompt(string? value) =>
        ParseShellCommand(value) == AddressShellCommand.Cmd;

    public static bool TryBuildShellLaunch(
        string? value,
        string workingDirectory,
        out AddressShellLaunch? launch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        var kind = ParseShellCommand(value);
        launch = kind switch
        {
            AddressShellCommand.Cmd =>
                new AddressShellLaunch(kind, "cmd.exe", "명령 프롬프트", []),
            AddressShellCommand.PowerShell =>
                new AddressShellLaunch(kind, "powershell.exe", "Windows PowerShell", []),
            AddressShellCommand.PowerShellCore =>
                new AddressShellLaunch(kind, "pwsh.exe", "PowerShell", []),
            AddressShellCommand.WindowsTerminal =>
                new AddressShellLaunch(kind, "wt.exe", "Windows Terminal", ["-d", workingDirectory]),
            _ => null
        };
        return launch is not null;
    }

    public static string GetWorkingDirectory(string? currentPath, string userProfile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userProfile);
        return string.IsNullOrWhiteSpace(currentPath) || ExplorerLocations.IsThisPc(currentPath)
            ? userProfile : currentPath;
    }
}
