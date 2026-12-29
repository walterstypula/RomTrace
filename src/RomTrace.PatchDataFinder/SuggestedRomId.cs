namespace RomTrace.PatchDataFinder;

/// <summary>
/// The ROM ID to fill in for the user, from the car and the ROM's definition.
/// </summary>
/// <param name="RomId">"" if the user has to type it</param>
/// <param name="Text">where it's from, or why there's none, in sentences for the user</param>
internal sealed record SuggestedRomId(string RomId, string Text)
{
    private const int Digits = 10;

    /// <param name="fromCar">what the connected car gave, or null</param>
    /// <param name="fromDefinition">what the ROM's own definition says, or null</param>
    public static SuggestedRomId Choose(string? fromCar, string? fromDefinition)
    {
        string? car = Read(fromCar);
        string? definition = Read(fromDefinition);
        if (car is null && definition is null)
        {
            return new SuggestedRomId("", "Type the ROM ID the car's ECU gives on connecting: 10 hex digits.");
        }
        if (definition is null)
        {
            return new SuggestedRomId(car!, "From the connected car. Make sure it's the car this ROM is from.");
        }
        if (car is null)
        {
            return new SuggestedRomId(definition, "From the ROM's definition.");
        }
        if (car == definition)
        {
            return new SuggestedRomId(car, "From the connected car. The ROM's definition has the same one.");
        }

        // A wrong one means live tuning won't work with the car, so it isn't guessed which is right.
        return new SuggestedRomId("", $"The connected car gives {car}, but the ROM's definition says {definition}. The car may not be the one this ROM is from. Type the right one.");
    }

    /// <summary>
    /// The ROM ID in this text, in capitals, or null if it isn't one.
    /// </summary>
    public static string? Read(string? text)
    {
        string romId = (text ?? "").Trim().ToUpperInvariant();
        return romId.Length == Digits && romId.All(char.IsAsciiHexDigit) ? romId : null;
    }
}
