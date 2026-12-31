using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PaneDock.Core.Services;

namespace PaneDock.App;

internal sealed record ShortcutCreationResult(
    int RequestedItems, int CompletedItems, int FailedItems,
    IReadOnlyList<string> CreatedPaths, string? Error = null)
{
    public bool Succeeded => Error is null && FailedItems == 0 && CompletedItems == RequestedItems;

    public string Describe()
    {
        if (Succeeded)
            return $"{CompletedItems:N0}개 바로 가기 생성 완료";

        var remaining = Math.Max(0, RequestedItems - CompletedItems);
        return $"{RequestedItems:N0}개 중 {CompletedItems:N0}개 바로 가기 생성 완료"
            + $" · {remaining:N0}개 미완료 (오류 발생)";
    }
}

internal static class ShellShortcutService
{
    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");

    public static Task<ShortcutCreationResult> CreateShortcutsAsync(
        string targetFolder, string[] sourcePaths)
    {
        var completion = new TaskCompletionSource<ShortcutCreationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                completion.SetResult(CreateShortcutsCore(targetFolder, sourcePaths));
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }

    private static ShortcutCreationResult CreateShortcutsCore(
        string targetFolder, string[] sourcePaths)
    {
        var requested = sourcePaths.Length;
        if (requested == 0)
            return new ShortcutCreationResult(0, 0, 0, [], "바로 가기를 만들 항목이 없습니다.");

        string fullTargetFolder;
        try
        {
            fullTargetFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetFolder));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new ShortcutCreationResult(requested, 0, requested, [], "대상 폴더 경로가 올바르지 않습니다.");
        }

        if (!Directory.Exists(fullTargetFolder))
            return new ShortcutCreationResult(requested, 0, requested, [], "대상 폴더가 없거나 접근할 수 없습니다.");

        var createdPaths = new List<string>(requested);
        var completed = 0;
        var failed = 0;
        string? firstError = null;

        var shellLinkType = Type.GetTypeFromCLSID(ClsidShellLink, throwOnError: true)!;

        foreach (var rawSource in sourcePaths)
        {
            object? comObj = null;
            try
            {
                var fullSource = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawSource));
                var isDirectory = Directory.Exists(fullSource);
                if (!isDirectory && !File.Exists(fullSource))
                    throw new FileNotFoundException("원본 파일 또는 폴더를 찾을 수 없습니다.", fullSource);

                var linkPath = FileDropCopyPolicy.BuildUniqueShortcutPath(
                    fullSource, fullTargetFolder, isDirectory,
                    p => File.Exists(p) || Directory.Exists(p));

                comObj = Activator.CreateInstance(shellLinkType)
                    ?? throw new InvalidOperationException("ShellLink COM 개체를 생성할 수 없습니다.");
                var link = (IShellLinkW)comObj;
                Marshal.ThrowExceptionForHR(link.SetPath(fullSource));

                var workingDir = isDirectory ? fullSource : Path.GetDirectoryName(fullSource);
                if (!string.IsNullOrEmpty(workingDir))
                    Marshal.ThrowExceptionForHR(link.SetWorkingDirectory(workingDir));

                var persist = (IPersistFile)comObj;
                Marshal.ThrowExceptionForHR(persist.Save(linkPath, true));

                createdPaths.Add(linkPath);
                completed++;
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                failed++;
                firstError ??= ex.Message;
            }
            finally
            {
                if (comObj is not null && Marshal.IsComObject(comObj))
                    Marshal.ReleaseComObject(comObj);
            }
        }

        return new ShortcutCreationResult(requested, completed, failed, createdPaths, firstError);
    }

    internal static bool TryReadShortcut(
        string linkPath, out string targetPath, out string workingDirectory)
    {
        targetPath = string.Empty;
        workingDirectory = string.Empty;
        if (!File.Exists(linkPath))
            return false;

        object? comObj = null;
        try
        {
            var shellLinkType = Type.GetTypeFromCLSID(ClsidShellLink, throwOnError: true)!;
            comObj = Activator.CreateInstance(shellLinkType);
            if (comObj is null)
                return false;

            var persist = (IPersistFile)comObj;
            Marshal.ThrowExceptionForHR(persist.Load(linkPath, 0));

            var link = (IShellLinkW)comObj;
            var pathBuf = new StringBuilder(260);
            Marshal.ThrowExceptionForHR(link.GetPath(pathBuf, pathBuf.Capacity, 0, 0));
            targetPath = pathBuf.ToString();

            var dirBuf = new StringBuilder(260);
            Marshal.ThrowExceptionForHR(link.GetWorkingDirectory(dirBuf, dirBuf.Capacity));
            workingDirectory = dirBuf.ToString();
            return true;
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            if (comObj is not null && Marshal.IsComObject(comObj))
                Marshal.ReleaseComObject(comObj);
        }
    }

    // Exact Windows SDK IShellLinkW vtable order (methods 1..18 after IUnknown).
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, nint pfd, uint fFlags);
        [PreserveSig] int GetIDList(out nint ppidl);
        [PreserveSig] int SetIDList(nint pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig] int GetHotkey(out short pwHotkey);
        [PreserveSig] int SetHotkey(short wHotkey);
        [PreserveSig] int GetShowCmd(out int piShowCmd);
        [PreserveSig] int SetShowCmd(int iShowCmd);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        [PreserveSig] int Resolve(nint hwnd, uint fFlags);
        [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    // Exact IPersist + IPersistFile vtable order.
    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        [PreserveSig] int Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        [PreserveSig] int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        [PreserveSig] int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
