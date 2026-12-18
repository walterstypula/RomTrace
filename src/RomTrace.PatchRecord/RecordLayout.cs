using System.Security.Cryptography;

namespace RomTrace.PatchRecord;

/// <summary>
/// Where everything is in a record, in bytes from its start. Every number is big-endian.
/// </summary>
/// <remarks>
/// The text, version, length and hash keep their places in every version, so a record from a
/// newer version can be told from a damaged one.
/// </remarks>
internal static class RecordLayout
{
    // A record starts on a multiple of this.
    public const int Step = 4;

    public const int VersionAt = 16;
    public const int TableCountAt = 18;
    public const int LengthAt = 20;
    public const int RomIdAt = 24;
    public const int PatchNumberAt = 32;
    public const int RamAt = 36;
    public const int RomSpaceAt = 44;
    public const int PointerCountAt = 52;
    public const int TablesAt = 56;

    public const int TableSize = 16;
    public const int PointerSize = 12;

    // The hash is the last thing in the record.
    public const int HashSize = 8;

    // The least a record of any version can have: the parts up to the length, and the hash.
    public const int SmallestLength = LengthAt + 4 + HashSize;

    /// <summary>
    /// What every record starts with: 14 letters and two zeros.
    /// </summary>
    public static ReadOnlySpan<byte> Text => "RomTrace patch\0\0"u8;

    /// <summary>
    /// How long a record with this many tables and pointers is.
    /// </summary>
    public static int LengthFor(int tables, int pointers) =>
        TablesAt + tables * TableSize + pointers * PointerSize + HashSize;

    /// <summary>
    /// The hash that belongs at the end of a record: the first 8 bytes of the SHA-256 of
    /// everything before it.
    /// </summary>
    public static byte[] HashOf(ReadOnlySpan<byte> everythingBefore) =>
        SHA256.HashData(everythingBefore)[..HashSize];
}
