namespace RomTrace.Core;

/// <summary>
/// What a pretend ECU does with the blocks written to its memory. The ones that go wrong are for
/// trying out what happens then, without a car.
/// </summary>
public enum SimulatedWrites
{
    /// <summary>
    /// It takes every block.
    /// </summary>
    TakesAll,

    /// <summary>
    /// It doesn't take every fifth block: its memory keeps the old bytes, and it answers with those.
    /// </summary>
    RefusesEveryFifth,

    /// <summary>
    /// It answers nine blocks. The tenth gets no answer, and nor does anything after it.
    /// </summary>
    StopsAnsweringAtTheTenth,
}
