using System.Security.Cryptography;
using System.Text;

namespace RomTrace.AgentRom;

/// <summary>
/// Where the two ends of the link find each other.
/// </summary>
public static class AgentLinkName
{
    /// <summary>
    /// The longest path a socket can have, in bytes: macOS has room for 104 with a zero at the end,
    /// and Linux for 108.
    /// </summary>
    internal const int LongestSocketPath = 103;

    /// <summary>
    /// The link's name for the user whose settings are in this folder. On Windows it's a pipe's
    /// name, on other systems a socket file's full path.
    /// </summary>
    /// <param name="settingsFolder">the folder's full path; the same one at both ends</param>
    public static string For(string settingsFolder)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(settingsFolder));
        if (OperatingSystem.IsWindows())
        {
            // Everyone on the PC shares the pipes' names, and can list them. The hash gives each
            // user a name of their own without showing the folder's path. Windows ignores
            // capitals in a path, so they mustn't make another name.
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant()));
            return "RomTrace.Agent." + Convert.ToHexString(hash)[..32];
        }
        // A full path, as the folder for a plain name depends on the TMPDIR each program was given.
        return Path.Combine(folder, "agent.sock");
    }

    /// <summary>
    /// Whether the system has no room for this socket file's path.
    /// </summary>
    internal static bool IsTooLong(string socketPath) => Encoding.UTF8.GetByteCount(socketPath) > LongestSocketPath;
}
