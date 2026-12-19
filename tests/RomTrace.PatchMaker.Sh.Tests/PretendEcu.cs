using RomTrace.PatchMaker.ShRunner;

namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// A pretend processor with a made-up ROM, with the registers that a function must keep set to
/// numbers that show if a routine changes one. The memory and the registers can be looked at after
/// the run.
/// </summary>
internal sealed class PretendEcu
{
    public const uint RamStart = EcuMemory.RamStart;
    public const uint StackTop = EcuMemory.StackTop;

    /// <summary>Where a routine returns to. Nothing is there: the run stops before it.</summary>
    public const uint Caller = 0x0F00;

    private readonly EcuMemory _memory;

    /// <param name="ramFill">what every byte of the RAM holds</param>
    public PretendEcu(byte[] rom, byte ramFill)
    {
        Ram = new byte[EcuMemory.RamLength];
        Array.Fill(Ram, ramFill);
        _memory = new EcuMemory(rom, Ram);
        Cpu = new Sh2eCpu(_memory) { PR = Caller };
        for (int register = 8; register <= 14; register++)
        {
            Cpu.R[register] = Sentinel(register);
        }
        Cpu.R[15] = StackTop;
    }

    public Sh2eCpu Cpu { get; }

    /// <summary>All of the RAM, as it is now.</summary>
    public byte[] Ram { get; }

    /// <summary>What was written to the RAM, in order. The stack isn't in it.</summary>
    public List<RomWrite> Writes => _memory.Writes;

    /// <summary>Runs from an address until it goes back to the caller.</summary>
    public void Run(uint from, int mostSteps = 100_000) => Cpu.Run(from, Caller, mostSteps);

    public byte[] RamAt(uint address, int length) => Ram.AsSpan((int)(address - RamStart), length).ToArray();

    /// <summary>The 4 bytes at an address, which may be in the stack.</summary>
    public uint LongAt(uint address) => _memory.Read32(address);

    /// <summary>A number for each of R8 to R14, to see if one changes.</summary>
    public static uint Sentinel(int register) => 0xC0DE0000u + (uint)register;

    /// <summary>Checks that R8 to R15 are as they were.</summary>
    public void AssertRegistersKept()
    {
        for (int register = 8; register <= 14; register++)
        {
            Assert.Equal(Sentinel(register), Cpu.R[register]);
        }
        Assert.Equal(StackTop, Cpu.R[15]);
    }

    /// <summary>Checks that nothing was put on the stack from this address down.</summary>
    public void AssertStackUnusedBelow(uint address)
    {
        const uint unused = EcuMemory.StackFill * 0x01010101u;
        for (uint at = address - 4; at >= StackTop - 0x100; at -= 4)
        {
            Assert.Equal(unused, LongAt(at));
        }
    }

    public static void Put(byte[] rom, uint address, string hex) =>
        Convert.FromHexString(hex.Replace(" ", "")).CopyTo(rom, (int)address);

    public static void Put(byte[] rom, uint address, byte[] bytes) => bytes.CopyTo(rom, (int)address);
}
