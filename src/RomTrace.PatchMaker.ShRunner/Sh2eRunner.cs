namespace RomTrace.PatchMaker.ShRunner;

/// <summary>
/// Runs functions made for the SH-2E, the processor of the 32-bit ECUs.
/// </summary>
/// <remarks>
/// A function there has to leave R8 to R15 as they were, and R15 is the stack. It gives its answer
/// in R0.
/// </remarks>
public sealed class Sh2eRunner : IRomRunner
{
    // Where the function goes back to. There's nothing there: the run stops when it gets there.
    private const uint Caller = 0xB0000000;

    private const int FirstKeptRegister = 8;
    private const int StackRegister = 15;

    // GBR and VBR get a starting value like R0 to R14 do, with the next two numbers.
    private const int GbrNumber = 16;
    private const int VbrNumber = 17;

    public string Processor => "SH-2E";
    public uint RamStart => EcuMemory.RamStart;
    public int RamLength => EcuMemory.RamLength;

    public RomRun Run(byte[] rom, uint function, byte[] ram, int seed, int mostSteps)
    {
        byte[] ramOfThisRun = [.. ram];
        var memory = new EcuMemory(rom, ramOfThisRun);
        var cpu = new Sh2eCpu(memory);
        SetRegisters(cpu, seed);

        string? problem;
        try
        {
            cpu.Run(function, stopAt: Caller, mostSteps);
            problem = WhatWasntKept(cpu, seed);
        }
        catch (RunProblemException ex)
        {
            problem = ex.Message;
        }

        uint? answer = cpu.R[0] == ValueAtStart(0, seed) ? null : cpu.R[0];
        RomRegister[] otherRegisters = [new("GBR", cpu.GBR), new("VBR", cpu.VBR)];
        return new RomRun(problem, memory.UsedCallersStack, ramOfThisRun, answer, cpu.InterruptLevel, otherRegisters, memory.Writes);
    }

    private static void SetRegisters(Sh2eCpu cpu, int seed)
    {
        for (int register = 0; register < StackRegister; register++)
        {
            cpu.R[register] = ValueAtStart(register, seed);
        }
        cpu.R[StackRegister] = EcuMemory.StackTop;
        cpu.PR = Caller;
        cpu.GBR = ValueAtStart(GbrNumber, seed);
        cpu.VBR = ValueAtStart(VbrNumber, seed);
        // A level from 0 to 7. It isn't always 0, so a function that doesn't put it back shows, and
        // it's never high enough to count as interrupts held off.
        cpu.SetInterruptLevel(seed & 7);
    }

    // Another number for each register and each seed, to see if one changes. There's nothing at
    // these addresses, so a function that uses a register it wasn't given shows too.
    private static uint ValueAtStart(int register, int seed) => 0xC0000000 | ((uint)(seed & 0xFFFF) << 8) | (uint)register;

    private static string? WhatWasntKept(Sh2eCpu cpu, int seed)
    {
        if (cpu.R[StackRegister] != EcuMemory.StackTop)
        {
            return "It came back with the stack not as it was.";
        }
        for (int register = FirstKeptRegister; register < StackRegister; register++)
        {
            if (cpu.R[register] != ValueAtStart(register, seed))
            {
                return $"It came back with R{register} not as it was.";
            }
        }
        return null;
    }
}
