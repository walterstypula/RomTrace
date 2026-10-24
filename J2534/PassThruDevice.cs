using Microsoft.Win32;

namespace J2534;

/// <summary>
/// A J2534 cable driver installed on this PC.
/// </summary>
/// <param name="Name">e.g. "OpenPort 2.0"</param>
/// <param name="Vendor">e.g. "Tactrix Inc."</param>
/// <param name="LibraryPath">The driver DLL to pass to <see cref="PassThruApi"/>.</param>
/// <param name="Protocols">The protocols the driver says it supports, as named in the registry, e.g. "ISO9141", "CAN".</param>
public sealed record PassThruDevice(string Name, string Vendor, string LibraryPath, IReadOnlyList<string> Protocols)
{
    private static readonly string[] ProtocolNames =
        ["J1850VPW", "J1850PWM", "ISO9141", "ISO14230", "CAN", "ISO15765", "SCI_A_ENGINE", "SCI_A_TRANS", "SCI_B_ENGINE", "SCI_B_TRANS"];

    /// <summary>
    /// Finds the J2534 drivers this program can use.
    /// </summary>
    /// <remarks>
    /// Each driver's installer adds a registry key under PassThruSupport.04.04. Windows keeps
    /// separate lists for 32-bit and 64-bit programs, and shows each program its own list,
    /// so this only finds drivers whose DLL can load into this program.
    /// </remarks>
    public static List<PassThruDevice> FindInstalled()
    {
        var devices = new List<PassThruDevice>();
        if (!OperatingSystem.IsWindows())
        {
            return devices;
        }

        using RegistryKey? root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\PassThruSupport.04.04");
        if (root is null)
        {
            return devices;
        }

        foreach (string keyName in root.GetSubKeyNames())
        {
            using RegistryKey? key = root.OpenSubKey(keyName);
            if (key?.GetValue("FunctionLibrary") is not string libraryPath)
            {
                continue;
            }

            // Each protocol has a value set to 1 if the driver supports it.
            var protocols = new List<string>();
            foreach (string protocol in ProtocolNames)
            {
                if (key.GetValue(protocol) is int supported && supported == 1)
                {
                    protocols.Add(protocol);
                }
            }

            string name = key.GetValue("Name") as string ?? keyName;
            string vendor = key.GetValue("Vendor") as string ?? "";
            devices.Add(new PassThruDevice(name, vendor, libraryPath, protocols));
        }

        return devices;
    }
}
