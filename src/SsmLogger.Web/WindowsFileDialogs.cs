using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SsmLogger.RomEditor;

namespace SsmLogger.Web;

/// <summary>
/// The usual Windows Open and Save As windows.
/// </summary>
/// <remarks>
/// SsmLogger has no windows of its own (it's a web server), so it calls Windows' common
/// dialog functions in comdlg32.dll directly. Each window is shown on a thread of its own,
/// because these windows only work on an "STA" thread, which the threads that run commands aren't.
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
    private const int NoChangeDir = 0x8;          // don't change SsmLogger's current folder
    private const int HideReadOnly = 0x4;         // no "open as read-only" tick box
    private const int PathMustExist = 0x800;
    private const int FileMustExist = 0x1000;
    private const int Explorer = 0x80000;         // the modern look

    // Styles for the hidden owner window, from the Windows documentation for CreateWindowEx.
    private const int TopMost = 0x8;              // above every window that isn't topmost
    private const int ToolWindow = 0x80;          // no button on the taskbar
    private const uint Popup = 0x80000000;        // no border or title bar

    public string? PickRomToOpen(string? startFolder) =>
        ShowOnStaThread(() => Show(save: false, "Open a ROM", startFolder, fileName: "",
            Explorer | NoChangeDir | HideReadOnly | PathMustExist | FileMustExist));

    // No overwrite question: saving never overwrites a file, and says so if one is picked.
    public string? PickWhereToSave(string startFolder, string suggestedName) =>
        ShowOnStaThread(() => Show(save: true, "Save the ROM as", startFolder, suggestedName,
            Explorer | NoChangeDir | HideReadOnly | PathMustExist));

    private static string? Show(bool save, string title, string? startFolder, string fileName, int flags)
    {
        // The window needs an owner, or Windows opens it behind the browser (SsmLogger isn't the
        // program in front). The browser's own window would do, but Windows disables a window's
        // owner while it's open, and would leave the browser disabled if SsmLogger stopped
        // meanwhile. So the owner is a hidden window of SsmLogger's own. It's "topmost", which
        // makes the window that belongs to it open above every other window too.
        IntPtr owner = CreateWindowExW(TopMost | ToolWindow, "STATIC", null, Popup,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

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
        // A background thread, so a window left open doesn't stop SsmLogger from quitting.
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw failure;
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
