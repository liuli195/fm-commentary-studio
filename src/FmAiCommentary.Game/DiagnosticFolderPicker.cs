using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class DiagnosticFolderPicker
{
    private static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");
    private static readonly Guid FileOpenDialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");

    internal static string DefaultDirectory()
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (OperatingSystem.IsWindows() && SHGetKnownFolderPath(DownloadsFolder, 0, IntPtr.Zero, out var path) >= 0)
        {
            try { downloads = Marshal.PtrToStringUni(path) ?? downloads; }
            finally { Marshal.FreeCoTaskMem(path); }
        }
        return Path.Combine(downloads, "足球经理解说诊断");
    }

    internal static Task<string> ChooseAsync(string initialDirectory)
    {
        if (!OperatingSystem.IsWindows())
            return Task.FromException<string>(new PlatformNotSupportedException());

        return ChooseOnWindowsAsync(initialDirectory);
    }

    [SupportedOSPlatform("windows")]
    private static Task<string> ChooseOnWindowsAsync(string initialDirectory)
    {
        using var game = System.Diagnostics.Process.GetCurrentProcess();
        var owner = game.MainWindowHandle;
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { result.SetResult(ChooseWindows(initialDirectory, owner)); }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    [SupportedOSPlatform("windows")]
    private static string ChooseWindows(string initialDirectory, IntPtr owner)
    {
        const int canceled = unchecked((int)0x800704C7);
        const uint pickFolders = 0x20, forceFileSystem = 0x40, pathMustExist = 0x800;
        const uint fileSystemPath = 0x80058000;
        var dialog = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOpenDialog, throwOnError: true));
        IShellItem folder = null, selection = null;
        try
        {
            dialog.GetOptions(out var options);
            dialog.SetOptions(options | pickFolders | forceFileSystem | pathMustExist);
            dialog.SetTitle("选择保存诊断日志的文件夹");
            var start = Directory.Exists(initialDirectory) ? initialDirectory : Path.GetDirectoryName(initialDirectory);
            if (!string.IsNullOrEmpty(start) && Directory.Exists(start) &&
                SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out folder) >= 0)
                dialog.SetFolder(folder);
            var shown = dialog.Show(owner);
            if (shown == canceled)
                return null;
            Marshal.ThrowExceptionForHR(shown);
            dialog.GetResult(out selection);
            selection.GetDisplayName(fileSystemPath, out var path);
            try { return Marshal.PtrToStringUni(path); }
            finally { Marshal.FreeCoTaskMem(path); }
        }
        finally
        {
            if (selection != null) Marshal.ReleaseComObject(selection);
            if (folder != null) Marshal.ReleaseComObject(folder);
            Marshal.ReleaseComObject(dialog);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, in Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count, IntPtr filters);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        void GetFolder(out IShellItem item);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName(out IntPtr name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr context, in Guid handler, in Guid riid, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint kind, out IntPtr name);
    }
}
