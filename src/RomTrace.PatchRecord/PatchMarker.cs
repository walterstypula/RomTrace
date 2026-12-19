using System.Buffers.Binary;

namespace RomTrace.PatchRecord;

public enum MarkerMatch
{
    Matches,
    NoMarker,           // the bytes aren't a marker, like when the ROM in the car isn't patched
    DifferentVersion,
    DifferentRomId,
    DifferentPatch,     // the same ROM, but patched another time
}

/// <summary>
/// How a marker read from the car compares with the open ROM's patch.
/// </summary>
/// <param name="Marker">the marker, or null if there's none</param>
/// <param name="Problem">the part that doesn't match, as a sentence, or "" if it all does</param>
public sealed record MarkerCheck(MarkerMatch Match, PatchMarker? Marker, string Problem);

/// <summary>
/// The 16 bytes at the start of the patch's RAM, which say which patch the car is running.
/// </summary>
/// <param name="RomId">the 5-byte ROM ID, as hex</param>
/// <param name="SessionNumber">zero since the key was turned on, until another number is written</param>
public sealed record PatchMarker(ushort Version, string RomId, uint PatchNumber, uint SessionNumber)
{
    /// <summary>
    /// How many bytes a marker takes.
    /// </summary>
    public const int Size = 16;

    private const int RomIdAt = 2;
    private const int ZeroAt = 7;
    private const int PatchNumberAt = 8;

    /// <summary>
    /// Where the session number starts: the only part that is ever written to the car.
    /// </summary>
    public const int SessionNumberAt = 12;

    /// <summary>
    /// The marker this patch's start-up routine leaves in RAM when the key is turned on.
    /// </summary>
    public static PatchMarker AtKeyOn(RomPatch patch) =>
        new(RomPatch.Version, patch.RomId, patch.PatchNumber, SessionNumber: 0);

    /// <summary>
    /// The marker's 16 bytes.
    /// </summary>
    /// <exception cref="ArgumentException">the ROM ID isn't 5 bytes of hex</exception>
    public byte[] ToBytes()
    {
        var bytes = new byte[Size];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, Version);
        RomPatch.RomIdBytes(RomId).CopyTo(bytes, RomIdAt);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(PatchNumberAt), PatchNumber);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(SessionNumberAt), SessionNumber);
        return bytes;
    }

    /// <summary>
    /// The marker in these 16 bytes, or null if they aren't one. In a version this code doesn't
    /// know, only <see cref="Version"/> can be relied on.
    /// </summary>
    /// <exception cref="ArgumentException">there aren't 16 bytes</exception>
    public static PatchMarker? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != Size)
        {
            throw new ArgumentException($"A marker is {Size} bytes, not {bytes.Length}.", nameof(bytes));
        }

        ushort version = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        // The ECU clears its RAM when it starts, so zeros mean nothing was written there.
        if (version == 0)
        {
            return null;
        }
        if (version == RomPatch.Version && bytes[ZeroAt] != 0)
        {
            return null;
        }

        return new PatchMarker(
            version,
            Convert.ToHexString(bytes.Slice(RomIdAt, 5)),
            BinaryPrimitives.ReadUInt32BigEndian(bytes[PatchNumberAt..]),
            BinaryPrimitives.ReadUInt32BigEndian(bytes[SessionNumberAt..]));
    }

    /// <summary>
    /// Whether these 16 bytes from the car are the marker of this patch, and if not, which part
    /// is different. The session number isn't compared, as the ROM knows nothing of it.
    /// </summary>
    /// <exception cref="ArgumentException">there aren't 16 bytes</exception>
    public static MarkerCheck Check(ReadOnlySpan<byte> bytes, RomPatch patch)
    {
        PatchMarker? marker = Read(bytes);
        if (marker is null)
        {
            return new MarkerCheck(MarkerMatch.NoMarker, null,
                "The car has no RomTrace patch marker, so the ROM in it isn't patched, or isn't this one.");
        }
        if (marker.Version != RomPatch.Version)
        {
            return new MarkerCheck(MarkerMatch.DifferentVersion, marker,
                $"The car has no patch marker this RomTrace knows (version {marker.Version}): the ROM in it isn't patched, or was patched by another version.");
        }
        if (!string.Equals(marker.RomId, patch.RomId, StringComparison.OrdinalIgnoreCase))
        {
            return new MarkerCheck(MarkerMatch.DifferentRomId, marker,
                $"The car's patch is for ROM ID {marker.RomId}, but the open ROM's is for {patch.RomId}.");
        }
        if (marker.PatchNumber != patch.PatchNumber)
        {
            return new MarkerCheck(MarkerMatch.DifferentPatch, marker,
                $"The car has another patch of this ROM (number {marker.PatchNumber:X8}; the open ROM's is {patch.PatchNumber:X8}).");
        }
        return new MarkerCheck(MarkerMatch.Matches, marker, "");
    }
}
