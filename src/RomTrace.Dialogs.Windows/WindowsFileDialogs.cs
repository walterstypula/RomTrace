using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using RomTrace.RomEditor;
using RomTrace.Settings;

namespace RomTrace.Dialogs.Windows;

/// <summary>
/// The usual Windows Open, Save As and folder windows.
/// </summary>
/// <remarks>
/// RomTrace has no windows of its own (it's a web server), so it calls Windows' common
/// dialog functions in comdlg32.dll directly. The older functions there can't pick a folder, so
/// that window uses Windows' newer COM interface for it. Each window is shown on a thread of its
/// own, because these windows only work on an "STA" thread, which the threads that run commands aren't.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsFileDialogs : IFileDialogs
{
    // Shown in the "Files of type" list: a name, then the patterns it matches, each ended by
    // \0, and the whole list ended by another \0.
    private const string Filter = "ROM files (*.bin, *.hex)\0*.bin;*.hex\0All files\0*.*\0\0";

    // The longest path the user can pick, in characters.
    private const int MaxPath = 32768;

    // Flags from the Windows documentation for OPENFILENAME.
    private const int NoChangeDir = 0x8;          // don't change RomTrace's current folder
    private const int HideReadOnly = 0x4;         // no "open as read-only" tick box
    private const int PathMustExist = 0x800;
    private const int FileMustExist = 0x1000;
    private const int Explorer = 0x80000;         // the modern look

    // Styles for the hidden owner window, from the Windows documentation for CreateWindowEx.
    private const int TopMost = 0x8;              // above every window that isn't topmost
    private const int ToolWindow = 0x80;          // no button on the taskbar
    private const uint Popup = 0x80000000;        // no border or title bar

    // Options from the Windows documentation for IFileDialog.
    private const uint PickFolders = 0x20;
    private const uint ForceFileSystem = 0x40;    // real folders only, not places like "Control Panel"
    private const uint KeepCurrentFolder = 0x8;   // don't change RomTrace's current folder

    private const int UserCancelled = unchecked((int)0x800704C7);   // what Show gives for Cancel
    private const uint FileSystemPath = 0x80058000;                 // asks a shell item for its full path

    public string? PickRomToOpen(string? startFolder) =>
        ShowOnStaThread(() => Show(save: false, "Open a ROM", startFolder, fileName: "",
            Explorer | NoChangeDir | HideReadOnly | PathMustExist | FileMustExist));

    // No overwrite question: saving never overwrites a file, and says so if one is picked.
    public string? PickWhereToSave(string startFolder, string suggestedName) =>
        ShowOnStaThread(() => Show(save: true, "Save the ROM as", startFolder, suggestedName,
            Explorer | NoChangeDir | HideReadOnly | PathMustExist));

    public string? PickFolder(string? startFolder) => ShowOnStaThread(() => ShowFolderWindow(startFolder));

    private static string? ShowFolderWindow(string? startFolder)
    {
        // The objects Windows gives us are handed back as soon as they're done with, on this
        // thread, because it's the thread they belong to and it ends when the window closes.
        var dialog = (IFileDialog)new FileOpenDialog();
        IntPtr owner = CreateOwnerWindow();
        try
        {
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | PickFolders | ForceFileSystem | KeepCurrentFolder);
            dialog.SetTitle("Pick a folder");
            IShellItem? start = ShellItemFor(startFolder);
            if (start is not null)
            {
                dialog.SetFolder(start);
                Marshal.ReleaseComObject(start); // the window keeps its own hold on it
            }

            int result = dialog.Show(owner);
            if (result == UserCancelled)
            {
                return null;
            }
            Marshal.ThrowExceptionForHR(result);

            dialog.GetResult(out IShellItem picked);
            picked.GetDisplayName(FileSystemPath, out string path);
            Marshal.ReleaseComObject(picked);
            return path;
        }
        finally
        {
            DestroyWindow(owner);
            Marshal.ReleaseComObject(dialog);
        }
    }

    // A folder that has gone, or was typed wrongly, gives null: the window starts in the usual place.
    private static IShellItem? ShellItemFor(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }
        int result = SHCreateItemFromParsingName(AppSettings.ExpandPath(folder), IntPtr.Zero, typeof(IShellItem).GUID, out IShellItem? item);
        return result == 0 ? item : null;
    }

    // The window needs an owner, or Windows opens it behind the browser (RomTrace isn't the
    // program in front). The browser's own window would do, but Windows disables a window's
    // owner while it's open, and would leave the browser disabled if RomTrace stopped
    // meanwhile. So the owner is a hidden window of RomTrace's own. It's "topmost", which
    // makes the window that belongs to it open above every other window too.
    private static IntPtr CreateOwnerWindow() =>
        CreateWindowExW(TopMost | ToolWindow, "STATIC", null, Popup,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

    private static string? Show(bool save, string title, string? startFolder, string fileName, int flags)
    {
        IntPtr owner = CreateOwnerWindow();

        // Windows writes the picked path into this buffer, so it's memory we hand it, starting
        // with the name to suggest.
        IntPtr buffer = Marshal.AllocHGlobal(MaxPath * sizeof(char));
        try
        {
            char[] start = (fileName + '\0').ToCharArray();
            Marshal.Copy(start, 0, buffer, start.Length);

            var dialog = new OpenFileName
            {
                StructSize = Marshal.SizeOf<OpenFileName>(),
                Owner = owner,
                Filter = Filter,
                FilterIndex = 1,
                File = buffer,
                MaxFile = MaxPath,
                InitialDir = startFolder,
                Title = title,
                Flags = flags,
                DefaultExtension = "bin", // added when the user types a name without one
            };

            bool picked = save ? GetSaveFileNameW(ref dialog) : GetOpenFileNameW(ref dialog);
            if (!picked)
            {
                // 0 means the user cancelled. Anything else is something going wrong.
                int error = CommDlgExtendedError();
                if (error != 0)
                {
                    throw new Win32Exception($"Windows couldn't show the {(save ? "Save As" : "Open")} window (error {error:X}).");
                }
                return null;
            }

            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            DestroyWindow(owner);
        }
    }

    private static string? ShowOnStaThread(Func<string?> show)
    {
        string? result = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = show();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        // A background thread, so a window left open doesn't stop RomTrace from quitting.
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            // Thrown again here, on the caller's thread, keeping where it went wrong on the
            // window's thread, for the log.
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
        return result;
    }

    // OPENFILENAMEW from the Windows documentation, field for field, in the same order.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int StructSize;
        public IntPtr Owner;
        public IntPtr Instance;
        public string Filter;
        public IntPtr CustomFilter;
        public int MaxCustomFilter;
        public int FilterIndex;
        public IntPtr File;
        public int MaxFile;
        public IntPtr FileTitle;
        public int MaxFileTitle;
        public string? InitialDir;
        public string Title;
        public int Flags;
        public short FileOffset;
        public short FileExtension;
        public string DefaultExtension;
        public IntPtr CustomData;
        public IntPtr Hook;
        public IntPtr TemplateName;
        public IntPtr Reserved;
        public int ReservedNumber;
        public int FlagsEx;
    }

    // Windows' FileOpenDialog object.
    [ComImport]
    [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog;

    // IFileDialog from the Windows documentation. A COM interface is found by position, so every
    // method up to the last one used has to be here, in the same order, used or not.
    [ComImport]
    [Guid("42F85136-DB7E-439C-85F1-E4075D135FC8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileDialog
    {
        [PreserveSig]
        int Show(IntPtr owner);
        void SetFileTypes(uint count, IntPtr types);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }

    // IShellItem from the Windows documentation: Windows' name for a file or folder.
    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid interfaceId, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext,
        [MarshalAs(UnmanagedType.LPStruct)] Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetOpenFileNameW(ref OpenFileName dialog);

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetSaveFileNameW(ref OpenFileName dialog);

    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int exStyle, string className, string? windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
}
