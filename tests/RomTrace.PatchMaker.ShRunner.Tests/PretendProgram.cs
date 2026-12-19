namespace RomTrace.PatchMaker.ShRunner.Tests;

/// <summary>
/// A few instructions in a made-up ROM, with all of the RAM 0 to start with.
/// </summary>
internal sealed class PretendProgram
{
    public const uint Start = 0x100;
    public const uint Ram = EcuMemory.RamStart;

    private readonly uint _end;

    /// <param name="instructions">as hex, one after the other from <see cref="Start"/></param>
    public PretendProgram(string instructions)
    {
        byte[] code = Convert.FromHexString(instructions.Replace(" ", ""));
        var rom = new byte[0x1000];
        code.CopyTo(rom, (int)Start);
        _end = Start + (uint)code.Length;
        Memory = new EcuMemory(rom, new byte[EcuMemory.RamLength]);
        Cpu = new Sh2eCpu(Memory);
        Cpu.R[15] = EcuMemory.StackTop;
    }

    public EcuMemory Memory { get; }

    public Sh2eCpu Cpu { get; }

    /// <summary>Runs until what comes straight after the last instruction.</summary>
    public PretendProgram Run(int mostSteps = 1000)
    {
        Cpu.Run(Start, _end, mostSteps);
        return this;
    }
}
