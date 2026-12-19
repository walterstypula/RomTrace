using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// Bytes in the ECU's memory, from an address as it's sent to the ECU.
/// </summary>
internal sealed record MemoryBytes(int Address, byte[] Bytes);

/// <summary>
/// The parts of the ECU's memory that live tuning uses.
/// </summary>
internal static class EcuMemory
{
    private const uint LastRomAddress = 0x00FFFFFF; // the last one that 3 bytes can say
    private const uint LowestRamAddress = 0xFF000000;

    /// <summary>
    /// Whether the ECU can be asked for the byte at this address. Only 3 bytes of it are sent, so
    /// one between the ROM's and the RAM's would come out as another address.
    /// </summary>
    public static bool CanBeSent(uint fullAddress) => fullAddress is <= LastRomAddress or >= LowestRamAddress;

    /// <summary>
    /// An address as it's sent to the ECU: the low 3 bytes of the full one. The ECU takes the
    /// first as FF for its RAM, and the ROM's own addresses need only 3.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">the ECU can't be asked for it</exception>
    public static int AddressToSend(uint fullAddress)
    {
        if (!CanBeSent(fullAddress))
        {
            throw new ArgumentOutOfRangeException(nameof(fullAddress), $"The ECU can't be asked for address {fullAddress:X8}.");
        }
        return (int)(fullAddress & 0xFFFFFF);
    }

    /// <summary>
    /// What's in the memory of a car just flashed with this ROM, once the key is turned on: the
    /// marker and a copy of each patched table, filled out with zeros, in RAM; and the tables'
    /// axes in flash.
    /// </summary>
    /// <param name="tables">the patched tables, for their axes</param>
    public static List<MemoryBytes> AtKeyOn(RomPatch patch, RomImage rom, IReadOnlyList<LiveTable> tables)
    {
        var memory = new List<MemoryBytes>
        {
            new(AddressToSend(patch.Ram.Start), PatchMarker.AtKeyOn(patch).ToBytes()),
        };
        foreach (PatchedTable table in patch.Tables)
        {
            var copy = new byte[table.LengthInRam];
            rom.ReadBytes((int)table.RomAddress, (int)table.Length).CopyTo(copy, 0);
            memory.Add(new MemoryBytes(AddressToSend(table.RamAddress), copy));
        }
        foreach (LiveTable table in tables)
        {
            foreach (ComparedBytes axis in table.Axes.All)
            {
                memory.Add(new MemoryBytes(AddressToSend(axis.Address), axis.InRom));
            }
        }
        return memory;
    }
}
