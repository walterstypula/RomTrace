namespace RomTrace.RomEditor;

/// <summary>
/// An open ROM from a 16-bit ECU. Its checksums are never checked or fixed.
/// </summary>
/// <remarks>
/// A 16-bit ECU doesn't use the 32-bit Subaru checksum, so running it there would write numbers
/// where the ECU doesn't want them. Its checksum is left to the flashing tool. If its definition
/// has a checksum table, the table stays in the list, read only, but isn't used.
/// </remarks>
public sealed class SixteenBitRom : RomImage
{
    private static readonly ChecksumReport NotForThisEcu = new(ChecksumStatus.NotForThisEcu,
        "Like RomRaider, RomTrace doesn't check or fix a 16-bit ECU's checksum. Your flashing tool must.");

    public SixteenBitRom(string fileName, byte[] bytes, IReadOnlyList<TableDefinition> tables)
        : base(fileName, bytes, tables, EcuKind.SixteenBit)
    {
    }

    protected override RomImage MakeCopy(byte[] bytes) => new SixteenBitRom(FileName, bytes, Tables);

    // They aren't fixed on saving either, so saying they are would be wrong.
    public override string WhyChecksumsArentEdited(string theyArent) =>
        "The checksum table isn't used on a 16-bit ECU. Your flashing tool must fix the checksum.";

    /// <remarks>
    /// The user is told first that the definition's checksum table isn't used, if it has one,
    /// then that the flashing tool must fix the checksums.
    /// </remarks>
    public override ChecksumSentences SayOnOpening(ChecksumReport checksums) =>
        new(First: UnusedChecksumTable() + " " + checksums.Text, Last: "");

    /// <summary>
    /// A sentence saying the definition's checksum table isn't used, or "" if it has none. The
    /// table is still listed, so the user should know it's never fixed.
    /// </summary>
    private string UnusedChecksumTable()
    {
        foreach (TableDefinition table in Tables)
        {
            if (table.IsChecksum)
            {
                return $" Its definition has \"{table.Name}\", but it isn't used on a 16-bit ECU.";
            }
        }
        return "";
    }

    protected override ChecksumReport CheckChecksumsOf(byte[] bytes, bool justFixed) => NotForThisEcu;

    protected override void FixChecksumsIn(byte[] bytes)
    {
        // Nothing is fixed, so the ROM is saved with only the user's own changes.
    }
}
