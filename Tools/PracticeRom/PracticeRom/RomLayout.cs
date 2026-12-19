namespace PracticeRom;

/// <summary>
/// Where everything is in the practice ROM. All of it is made up.
/// </summary>
internal static class RomLayout
{
    public const int RomSize = 64 * 1024;

    /// <summary>
    /// The ROM ID the simulator gives on connecting, so the practice ROM is the one "in the car".
    /// </summary>
    public const string RomId = "2F12785206";

    // The ROM ID again, as text: how its definition recognises the ROM.
    public const int IdTextAt = 0x2000;

    // Practice Timing: 5 loads by 3 engine speeds, one byte each.
    public const int TimingLoadsAt = 0x3000;
    public const int TimingSpeedsAt = 0x3020;
    public const int TimingAt = 0x3040;

    // Practice Fuel: 4 loads by 3 engine speeds, two bytes each.
    public const int FuelLoadsAt = 0x3100;
    public const int FuelSpeedsAt = 0x3120;
    public const int FuelAt = 0x3140;

    // Practice Boost: 4 engine speeds by 2 throttles, floats.
    public const int BoostSpeedsAt = 0x3200;
    public const int BoostThrottlesAt = 0x3220;
    public const int BoostAt = 0x3240;

    // Practice Idle: 4 temperatures, one byte each. The patch leaves it out.
    public const int IdleTemperaturesAt = 0x3300;
    public const int IdleAt = 0x3320;

    // A pointer to the description of each table, one after another: Timing, Fuel, Boost, Idle.
    public const int PointersAt = 0x4000;

    // How an ECU describes a table to its own program: its size, its axes and its cells.
    public const int TimingDescriptionAt = 0x4100;
    public const int FuelDescriptionAt = 0x4120;
    public const int BoostDescriptionAt = 0x4140;
    public const int IdleDescriptionAt = 0x4160;

    // The places in a program that a patch changes. There is no program here, only enough to
    // stand in for one: a function that just returns, and the first instructions of another.
    public const int StartUpPointerAt = 0x5000;
    public const int StartUpFunctionAt = 0x5010;
    public const int BlockWriteAt = 0x5102;
    public const string BlockWriteStart = "2FE62FD62FC6E500E601";

    // From here on the ROM is free, for a patch. The record is the first thing in it.
    public const int RecordAt = 0x8000;

    /// <summary>
    /// The patch's RAM, as a full 32-bit address.
    /// </summary>
    public const uint RamAt = 0xFFFF8000;
}
