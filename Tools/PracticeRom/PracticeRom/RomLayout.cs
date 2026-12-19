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
    // stand in for one: a function that just returns, and one that copies a few bytes.
    public const int StartUpPointerAt = 0x5000;
    public const int StartUpFunctionAt = 0x5010;
    public const int BlockWriteAt = 0x5102;
    public const string BlockWriteStart = "2FE62FD62FC6E500E601";

    /// <summary>
    /// What comes straight after the start of the block write function. RomTrace runs the function
    /// to check a patch, so it has to be whole: it copies 8 bytes from FFFF7000 to FFFF7100, outside
    /// the patch's RAM, and puts their sum after them. The start left 0 in R5 and 1 in R6.
    /// </summary>
    public const string BlockWriteRest =
        "D207" +  // mov.l @(512C),R2   where to copy from
        "D308" +  // mov.l @(5130),R3   where to
        "E408" +  // mov #8,R4          how many bytes
        "6124" +  // mov.b @R2+,R1      the loop
        "2310" +  // mov.b R1,@R3
        "336C" +  // add R6,R3          on by 1
        "351C" +  // add R1,R5          the sum
        "4410" +  // dt R4
        "8BF9" +  // bf the loop
        "2350" +  // mov.b R5,@R3
        "6CF6" +  // mov.l @R15+,R12    what the start put on the stack
        "6DF6" +  // mov.l @R15+,R13
        "6EF6" +  // mov.l @R15+,R14
        "000B" +  // rts
        "E000" +  // mov #0,R0          its answer; runs before the rts goes
        "0009" +  // nop                so the next is on a multiple of 4
        "FFFF7000" +
        "FFFF7100";

    // From here on the ROM is free, for a patch. The record is the first thing in it.
    public const int RecordAt = 0x8000;

    /// <summary>
    /// The patch's RAM, as a full 32-bit address.
    /// </summary>
    public const uint RamAt = 0xFFFF8000;
}
