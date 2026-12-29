using System.Runtime.InteropServices;

namespace PaneDock.Core.Services;

/// <summary>
/// Resolves Windows known folder paths such as the user's Downloads directory,
/// respecting user-relocated locations via <c>SHGetKnownFolderPath</c>.
/// </summary>
public static class KnownFolderResolver
{
    private static readonly Guid FolderIdDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>Returns the current user's Downloads folder path.</summary>
    public static string GetDownloadsPath() =>
        ResolveDownloadsPath(
            TryGetKnownFolderDownloadsPath,
            () => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// Resolves the Downloads folder path using a primary known-folder lookup
    /// and a user-profile fallback when the lookup returns null or whitespace.
    /// </summary>
    public static string ResolveDownloadsPath(
        Func<string?> knownFolderLookup,
        Func<string?> userProfileLookup)
    {
        ArgumentNullException.ThrowIfNull(knownFolderLookup);
        ArgumentNullException.ThrowIfNull(userProfileLookup);

        var known = knownFolderLookup();
        if (!string.IsNullOrWhiteSpace(known))
            return known.Trim();

        var profile = userProfileLookup();
        if (!string.IsNullOrWhiteSpace(profile))
            return Path.Combine(profile.Trim(), "Downloads");

        return string.Empty;
    }

    private static string? TryGetKnownFolderDownloadsPath()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        nint ptr = 0;
        try
        {
            var hr = SHGetKnownFolderPath(FolderIdDownloads, 0, 0, out ptr);
            if (hr == 0 && ptr != 0)
                return Marshal.PtrToStringUni(ptr);
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                   or EntryPointNotFoundException
                                   or COMException)
        {
            return null;
        }
        finally
        {
            if (ptr != 0)
                Marshal.FreeCoTaskMem(ptr);
        }

        return null;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(
        in Guid rfid, uint dwFlags, nint hToken, out nint ppszPath);
}
