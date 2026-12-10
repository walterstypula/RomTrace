using System.Security.AccessControl;
using System.Security.Principal;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Takes away the user's right to look inside a folder, until disposed, like a folder of
/// another user's on macOS or Linux.
/// </summary>
public sealed class LockedFolder : IDisposable
{
    private readonly Action _unlock;

    private LockedFolder(Action unlock)
    {
        _unlock = unlock;
    }

    public static LockedFolder Lock(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            return LockOnWindows(folder);
        }
        return LockOnUnix(folder);
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static LockedFolder LockOnUnix(string folder)
    {
        UnixFileMode before = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.None);
        return new LockedFolder(() => File.SetUnixFileMode(folder, before));
    }

    // The folder has to be unlocked again, or the test's temporary folder couldn't be deleted.
    public void Dispose() => _unlock();

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static LockedFolder LockOnWindows(string folder)
    {
        var directory = new DirectoryInfo(folder);
        SecurityIdentifier user = WindowsIdentity.GetCurrent().User!;
        var denyListing = new FileSystemAccessRule(user, FileSystemRights.ListDirectory, AccessControlType.Deny);

        DirectorySecurity security = directory.GetAccessControl();
        security.AddAccessRule(denyListing);
        directory.SetAccessControl(security);

        return new LockedFolder(() =>
        {
            DirectorySecurity locked = directory.GetAccessControl();
            locked.RemoveAccessRule(denyListing);
            directory.SetAccessControl(locked);
        });
    }
}
