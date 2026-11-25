namespace RomTrace.RomEditor;

/// <summary>
/// Which family of processor the ECU has, as far as its definition says. The two families
/// count the IAM differently, and only the 32-bit one has the Subaru checksums.
/// </summary>
public enum EcuKind
{
    Unknown,        // the definition doesn't say, or says something not known here
    SixteenBit,
    ThirtyTwoBit,
}

public static class EcuKinds
{
    /// <summary>
    /// The kind of ECU a definition's memModel names, like "68HC16Y5" or "SH7058". Anything
    /// else, an empty one, or none at all is <see cref="EcuKind.Unknown"/>.
    /// </summary>
    public static EcuKind FromMemModel(string? memModel)
    {
        if (memModel is null)
        {
            return EcuKind.Unknown;
        }

        // Definitions are typed by hand, so spaces and capitals vary.
        string name = memModel.Trim();
        if (name.StartsWith("68HC16", StringComparison.OrdinalIgnoreCase))
        {
            return EcuKind.SixteenBit;
        }
        if (name.StartsWith("SH", StringComparison.OrdinalIgnoreCase))
        {
            return EcuKind.ThirtyTwoBit;
        }
        return EcuKind.Unknown;
    }

    /// <summary>
    /// "16-bit" or "32-bit", as the page shows it, or null when it isn't known.
    /// </summary>
    public static string? Name(EcuKind kind) => kind switch
    {
        EcuKind.SixteenBit => "16-bit",
        EcuKind.ThirtyTwoBit => "32-bit",
        _ => null,
    };

    /// <summary>
    /// The IAM's top value on this kind of ECU: all of the advance. A 16-bit ECU counts it from
    /// 0 to 16, a 32-bit one from 0 to 1. When the kind isn't known, it's shown as a share, 0 to 1.
    /// </summary>
    /// <remarks>
    /// Both are powers of two, so turning a share into an amount and back never changes it.
    /// </remarks>
    public static double IamTop(EcuKind kind) => kind == EcuKind.SixteenBit ? 16 : 1;
}
