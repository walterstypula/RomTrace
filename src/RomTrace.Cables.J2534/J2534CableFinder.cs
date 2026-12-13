using J2534;
using Microsoft.Extensions.Logging;
using RomTrace.Core;

namespace RomTrace.Cables.J2534;

/// <summary>
/// Finds the installed J2534 cables that can talk SSM. J2534 drivers are Windows-only, so
/// on other systems there are none.
/// </summary>
public sealed class J2534CableFinder : ICableFinder
{
    public IReadOnlyList<Cable> FindCables()
    {
        var cables = new List<Cable>();
        foreach (PassThruDevice device in PassThruDevice.FindInstalled())
        {
            // SSM needs the ISO 9141 protocol, which not every cable has.
            if (device.Protocols.Contains("ISO9141"))
            {
                cables.Add(new Cable(
                    $"J2534: {device.Name}",
                    packetLogs => new J2534EcuConnection(device.LibraryPath, packetLogs?.CreateLogger<J2534EcuConnection>())));
            }
        }

        return cables;
    }
}
