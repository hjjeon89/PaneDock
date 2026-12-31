using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using PaneDock.Core.Models;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace PaneDock.App;

internal static class ShellDragDropService
{
    private const int DragDropSDrop = 0x00040100;
    private const int DragDropSCancel = 0x00040101;
    private const uint DropEffectCopy = 1;
    private const uint DropEffectMove = 2;
    private const uint DropEffectLink = 4;
    internal const short CfHdrop = 15;
    internal const string ShellIdListFormat = "Shell IDList Array";
    private static readonly Guid FolderId = typeof(IShellFolder).GUID;
    private static readonly Guid DataObjectId = new("0000010e-0000-0000-C000-000000000046");

    internal readonly record struct DragResult(
        bool Supported, bool Dropped, bool Canceled, bool Moved, DragDropEffects Effect);

    internal sealed class ShellDataObjectScope : IDisposable
    {
        private readonly List<nint> _pidls;
        private object? _desktop;
        private object? _parent;
        private ComIDataObject? _dataObject;

        internal ShellDataObjectScope(
            ComIDataObject dataObject, object? desktop, object? parent, List<nint> pidls)
        {
            _dataObject = dataObject;
            _desktop = desktop;
            _parent = parent;
            _pidls = pidls;
        }

        internal ComIDataObject DataObject =>
            _dataObject ?? throw new ObjectDisposedException(nameof(ShellDataObjectScope));

        public void Dispose()
        {
            Release(ref _dataObject);
            Release(ref _parent);
            Release(ref _desktop);
            foreach (var pidl in _pidls)
                Marshal.FreeCoTaskMem(pidl);
            _pidls.Clear();
        }

        private static void Release<T>(ref T? value) where T : class
        {
            if (value is not null && Marshal.IsComObject(value))
                Marshal.ReleaseComObject(value);
            value = null;
        }
    }

    internal static bool TryCreateShellDataObject(
        nint ownerHwnd, string? folder, string[] paths, out ShellDataObjectScope? scope)
    {
        scope = null;
        if (paths.Length == 0)
            return false;

        var parentFolder = !string.IsNullOrWhiteSpace(folder) && !ExplorerLocations.IsThisPc(folder)
            ? folder
            : Path.GetDirectoryName(paths[0]);
        if (string.IsNullOrWhiteSpace(parentFolder))
            return false;

        var pidls = new List<nint>(paths.Length + 1);
        IShellFolder? desktop = null;
        IShellFolder? parent = null;
        ComIDataObject? dataObject = null;
        try
        {
            Marshal.ThrowExceptionForHR(SHParseDisplayName(parentFolder, 0, out var folderPidl, 0, out _));
            pidls.Add(folderPidl);
            Marshal.ThrowExceptionForHR(SHGetDesktopFolder(out desktop));
            Marshal.ThrowExceptionForHR(desktop.BindToObject(folderPidl, 0, in FolderId, out parent));

            var children = new nint[paths.Length];
            for (var i = 0; i < paths.Length; i++)
            {
                Marshal.ThrowExceptionForHR(SHParseDisplayName(paths[i], 0, out var itemPidl, 0, out _));
                pidls.Add(itemPidl);
                if (!ILIsParent(folderPidl, itemPidl, true))
                {
                    Cleanup();
                    return false;
                }
                children[i] = ILFindLastID(itemPidl);
            }

            Marshal.ThrowExceptionForHR(parent.GetUIObjectOf(
                ownerHwnd, (uint)children.Length, children, in DataObjectId, 0, out dataObject));

            scope = new ShellDataObjectScope(dataObject, desktop, parent, pidls);
            dataObject = null;
            parent = null;
            desktop = null;
            return true;
        }
        catch (Exception ex) when (ex is COMException or ExternalException or ArgumentException
                                   or InvalidOperationException or NotSupportedException)
        {
            Cleanup();
            return false;
        }

        void Cleanup()
        {
            if (dataObject is not null && Marshal.IsComObject(dataObject))
                Marshal.ReleaseComObject(dataObject);
            if (parent is not null && Marshal.IsComObject(parent))
                Marshal.ReleaseComObject(parent);
            if (desktop is not null && Marshal.IsComObject(desktop))
                Marshal.ReleaseComObject(desktop);
            foreach (var pidl in pidls)
                Marshal.FreeCoTaskMem(pidl);
        }
    }

    internal static DragResult RunRightClickDrag(nint ownerHwnd, string? folder, string[] paths)
    {
        if (!TryCreateShellDataObject(ownerHwnd, folder, paths, out var scope) || scope is null)
            return new DragResult(false, false, false, false, DragDropEffects.None);

        using (scope)
        {
            var hr = SHDoDragDrop(
                0, scope.DataObject, 0, DropEffectCopy | DropEffectMove | DropEffectLink, out var effect);
            if (hr < 0)
                Marshal.ThrowExceptionForHR(hr);

            var dropped = hr == DragDropSDrop;
            var canceled = hr == DragDropSCancel;
            var moved = ((effect & DropEffectMove) != 0) || DidPerformedDropEffectMove(scope.DataObject);
            return new DragResult(true, dropped, canceled, moved, (DragDropEffects)effect);
        }
    }

    internal static bool HasFormat(ComIDataObject dataObject, short formatId)
    {
        var format = new FORMATETC
        {
            cfFormat = formatId,
            ptd = 0,
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            tymed = TYMED.TYMED_HGLOBAL
        };
        return dataObject.QueryGetData(ref format) == 0;
    }

    internal static bool HasFormat(ComIDataObject dataObject, string formatName)
    {
        var registered = RegisterClipboardFormat(formatName);
        return registered != 0 && HasFormat(dataObject, unchecked((short)registered));
    }

    internal static bool DidPerformedDropEffectMove(ComIDataObject dataObject)
    {
        foreach (var formatName in new[]
        {
            ShellFileOperation.LogicalPerformedDropEffectFormat,
            ShellFileOperation.PerformedDropEffectFormat
        })
        {
            var registered = RegisterClipboardFormat(formatName);
            if (registered == 0)
                continue;

            var format = new FORMATETC
            {
                cfFormat = unchecked((short)registered),
                ptd = 0,
                dwAspect = DVASPECT.DVASPECT_CONTENT,
                lindex = -1,
                tymed = TYMED.TYMED_HGLOBAL
            };

            try
            {
                if (dataObject.QueryGetData(ref format) != 0)
                    continue;

                dataObject.GetData(ref format, out var medium);
                try
                {
                    if (medium.tymed != TYMED.TYMED_HGLOBAL || medium.unionmember == 0)
                        continue;
                    var locked = GlobalLock(medium.unionmember);
                    if (locked == 0)
                        continue;
                    try
                    {
                        var value = unchecked((uint)Marshal.ReadInt32(locked));
                        if ((value & DropEffectMove) != 0)
                            return true;
                    }
                    finally
                    {
                        GlobalUnlock(medium.unionmember);
                    }
                }
                finally
                {
                    ReleaseStgMedium(ref medium);
                }
            }
            catch (COMException)
            {
                // Ignore transient OLE data read errors.
            }
        }

        return false;
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName();
        [PreserveSig] int EnumObjects();
        [PreserveSig] int BindToObject(nint pidl, nint bindContext, in Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IShellFolder folder);
        [PreserveSig] int BindToStorage();
        [PreserveSig] int CompareIDs();
        [PreserveSig] int CreateViewObject();
        [PreserveSig] int GetAttributesOf();
        [PreserveSig] int GetUIObjectOf(nint owner, uint count,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] nint[] items,
            in Guid iid, nint reserved, [MarshalAs(UnmanagedType.Interface)] out ComIDataObject dataObject);
        [PreserveSig] int GetDisplayNameOf();
        [PreserveSig] int SetNameOf();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, nint context, out nint pidl,
        uint attributes, out uint actualAttributes);

    [DllImport("shell32.dll")]
    private static extern int SHGetDesktopFolder([MarshalAs(UnmanagedType.Interface)] out IShellFolder folder);

    [DllImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ILIsParent(nint parent, nint child, [MarshalAs(UnmanagedType.Bool)] bool immediate);

    [DllImport("shell32.dll")]
    private static extern nint ILFindLastID(nint pidl);

    [DllImport("shell32.dll")]
    private static extern int SHDoDragDrop(
        nint hwnd,
        [MarshalAs(UnmanagedType.Interface)] ComIDataObject pdata,
        nint pdsrc,
        uint dwEffect,
        out uint pdwEffect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalLock(nint hMem);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint hMem);

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM pmedium);
}
