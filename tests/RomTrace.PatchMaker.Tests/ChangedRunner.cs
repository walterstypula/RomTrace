using RomTrace.PatchMaker.ShRunner;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// The real pretend processor, with something changed in what it says.
/// </summary>
internal sealed class ChangedRunner : IRomRunner
{
    private readonly Sh2eRunner _real = new();
    private readonly Func<byte[], uint, int, RomRun, RomRun> _change;

    /// <param name="change">gives the result to use, from the ROM, the function, the seed and the real result</param>
    public ChangedRunner(Func<byte[], uint, int, RomRun, RomRun> change)
    {
        _change = change;
    }

    public string Processor => _real.Processor;
    public uint RamStart => _real.RamStart;
    public int RamLength => _real.RamLength;

    public RomRun Run(byte[] rom, uint function, byte[] ram, int seed, int mostSteps) =>
        _change(rom, function, seed, _real.Run(rom, function, ram, seed, mostSteps));
}
