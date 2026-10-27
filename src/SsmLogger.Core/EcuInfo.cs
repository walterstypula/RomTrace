namespace SsmLogger.Core;

/// <summary>
/// What the ECU tells us about itself when we connect (its answer to the "ECU init" request).
/// </summary>
/// <param name="SsmId">3-byte SSM protocol ID, as hex.</param>
/// <param name="RomId">5-byte ROM ID, as hex, e.g. "2F12785206". Used to find extended parameters in logger.json.</param>
/// <param name="InitData">The whole response. Bits in here say which standard parameters the ECU supports.</param>
public sealed record EcuInfo(string SsmId, string RomId, byte[] InitData)
{
    public static EcuInfo FromInitResponse(byte[] data)
    {
        if (data.Length < 8)
        {
            throw new InvalidDataException("The ECU init response is too short.");
        }

        return new EcuInfo(
            SsmId: Convert.ToHexString(data, 0, 3),
            RomId: Convert.ToHexString(data, 3, 5),
            InitData: data);
    }

    /// <summary>
    /// True if the ECU supports a standard parameter. logger.json gives each one an
    /// "ecuByteIndex" and "ecuBit", and the ECU sets that bit if it can supply the value.
    /// </summary>
    public bool Supports(int byteIndex, int bit)
    {
        return byteIndex < InitData.Length && (InitData[byteIndex] & (1 << bit)) != 0;
    }
}
