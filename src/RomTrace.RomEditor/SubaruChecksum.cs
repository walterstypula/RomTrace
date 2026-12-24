using System.Buffers.Binary;

namespace RomTrace.RomEditor;

public enum ChecksumStatus
{
    Good,
    Off,
    Wrong,
    NoTable,
    NotForThisEcu,  // a 16-bit ECU: its checksum is left to the flashing tool
}

/// <summary>
/// What the checksums are like, and a sentence saying so for the user.
/// </summary>
public sealed record ChecksumReport(ChecksumStatus Status, string Text);

/// <summary>
/// The checksums in Subaru ROMs, which the ECU checks before it uses the ROM.
/// </summary>
/// <remarks>
/// The "Checksum Fix" table is a list of 12-byte entries. Each has three big-endian 32-bit
/// numbers: where a range of the ROM starts, where it ends (just past its last byte), and a
/// stored number. The ROM's 32-bit words in the range (big endian) are added up, letting the
/// total wrap round past 32 bits. The range is right when that total plus the stored number
/// comes to 0x5AA5A55A.
///
/// An entry whose start and end are both 0 covers nothing, so its stored number is just
/// 0x5AA5A55A. If the first entry is like that, the checksums have been turned off.
/// </remarks>
public static class SubaruChecksum
{
    internal const uint Total = 0x5AA5A55A;

    internal const int EntrySize = 12;

    public static ChecksumReport Check(byte[] bytes, IReadOnlyList<TableDefinition> checksumTables)
    {
        // A table too small for even one entry has no checksum in it to check.
        List<TableDefinition> usableTables = checksumTables.Where(table => table.SwitchSize >= EntrySize).ToList();
        if (usableTables.Count == 0)
        {
            return new ChecksumReport(ChecksumStatus.NoTable, "This ROM's definition has no checksum table, so RomTrace didn't check or fix its checksums. Your flashing tool must fix them.");
        }

        bool anyOn = false;
        foreach (TableDefinition table in usableTables)
        {
            if (IsTurnedOff(bytes, table.SwitchAddress))
            {
                continue;
            }

            anyOn = true;
            int entries = table.SwitchSize / EntrySize;
            for (int i = 0; i < entries; i++)
            {
                if (!IsRight(bytes, table.SwitchAddress + i * EntrySize))
                {
                    return new ChecksumReport(ChecksumStatus.Wrong, $"Checksum {i + 1} in \"{table.Name}\" is wrong.");
                }
            }
        }

        return anyOn
            ? new ChecksumReport(ChecksumStatus.Good, "Checksums are good.")
            : new ChecksumReport(ChecksumStatus.Off, "Checksums are turned off in this ROM, so RomTrace leaves them as they are and doesn't fix them.");
    }

    /// <summary>
    /// Works out each entry's stored number again, so they're all right for the bytes now.
    /// A table whose checksums are turned off is left as it is, as <see cref="Check"/> skips it too.
    /// </summary>
    public static void Fix(byte[] bytes, TableDefinition checksumTable)
    {
        int entries = checksumTable.SwitchSize / EntrySize;
        if (entries > 0 && IsTurnedOff(bytes, checksumTable.SwitchAddress))
        {
            return;
        }

        for (int i = 0; i < entries; i++)
        {
            int entry = checksumTable.SwitchAddress + i * EntrySize;
            uint start = ReadWord(bytes, entry);
            uint end = ReadWord(bytes, entry + 4);
            if (!IsInside(bytes, start, end))
            {
                throw new InvalidDataException(
                    $"Checksum {i + 1} in \"{checksumTable.Name}\" covers {start:X} to {end:X}, which isn't inside the ROM, so the ROM wasn't saved.");
            }

            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(entry + 8), Total - Sum(bytes, start, end));
        }
    }

    private static bool IsTurnedOff(byte[] bytes, int firstEntry) =>
        ReadWord(bytes, firstEntry) == 0 && ReadWord(bytes, firstEntry + 4) == 0 && ReadWord(bytes, firstEntry + 8) == Total;

    internal static bool IsRight(byte[] bytes, int entry)
    {
        uint start = ReadWord(bytes, entry);
        uint end = ReadWord(bytes, entry + 4);
        uint stored = ReadWord(bytes, entry + 8);
        return IsInside(bytes, start, end) && unchecked(Sum(bytes, start, end) + stored) == Total;
    }

    // A range inside the ROM. (0 to 0 is the empty range.) Words are read from the start for as
    // long as they start before the end, so the last word can reach a little past the end,
    // but it mustn't reach past the end of the ROM.
    internal static bool IsInside(byte[] bytes, uint start, uint end)
    {
        if (start > end)
        {
            return false;
        }

        ulong endOfWordsRead = start + ((ulong)end - start + 3) / 4 * 4;
        return endOfWordsRead <= (ulong)bytes.Length;
    }

    private static uint Sum(byte[] bytes, uint start, uint end)
    {
        uint sum = 0;
        for (uint address = start; address < end; address += 4)
        {
            sum = unchecked(sum + ReadWord(bytes, (int)address));
        }
        return sum;
    }

    internal static uint ReadWord(byte[] bytes, int address) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(address, 4));
}
