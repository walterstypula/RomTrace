using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// Bytes in the ECU's RAM, from an address as it's sent to the ECU.
/// </summary>
internal sealed record RamBytes(int Address, byte[] Bytes);

/// <summary>
/// The patch's part of the ECU's RAM.
/// </summary>
internal static class EcuRam
{
    /// <summary>
    /// An address as it's sent to the ECU: the low 3 bytes of the full one. The ECU takes the
    /// first as FF.
    /// </summary>
    public static int AddressToSend(uint fullAddress) => (int)(fullAddress & 0xFFFFFF);

    /// <summary>
    /// What's in the RAM of a car just flashed with this ROM, once the key is turned on: the
    /// marker, and a copy of each patched table, filled out with zeros.
    /// </summary>
    public static List<RamBytes> AtKeyOn(RomPatch patch, RomImage rom)
    {
        var ram = new List<RamBytes>
        {
            new(AddressToSend(patch.Ram.Start), PatchMarker.AtKeyOn(patch).ToBytes()),
        };
        foreach (PatchedTable table in patch.Tables)
        {
            var copy = new byte[table.LengthInRam];
            rom.ReadBytes((int)table.RomAddress, (int)table.Length).CopyTo(copy, 0);
            ram.Add(new RamBytes(AddressToSend(table.RamAddress), copy));
        }
        return ram;
    }
}
