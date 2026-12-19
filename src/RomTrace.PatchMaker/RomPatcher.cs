using System.Security.Cryptography;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker;

/// <summary>
/// Makes the live tuning patch, tries it on a pretend processor, and takes it out again. It works
/// on copies of a ROM's bytes, so when something is refused nothing has changed.
/// </summary>
public sealed class RomPatcher
{
    private readonly string _dataFolder;
    private readonly IReadOnlyList<IPatchProcessor> _processors;
    private readonly IReadOnlyList<IRomRunner> _runners;

    /// <param name="dataFolder">where the files with what's known about each ROM are</param>
    /// <param name="processors">the processors a patch can be made for</param>
    /// <param name="runners">the processors a patch can be tried on. One that can't be tried isn't made</param>
    public RomPatcher(string dataFolder, IReadOnlyList<IPatchProcessor> processors, IReadOnlyList<IRomRunner> runners)
    {
        _dataFolder = dataFolder;
        _processors = processors;
        _runners = runners;
    }

    /// <summary>
    /// What's known about a ROM.
    /// </summary>
    /// <param name="internalId">the ID text in the ROM</param>
    /// <exception cref="PatchRefusedException">nothing is, or its file can't be used</exception>
    internal PatchData ReadData(string internalId) => PatchDataReader.Read(_dataFolder, internalId);

    /// <summary>
    /// Why no patch can be made for this ROM, whichever tables are picked, or "" if nothing is
    /// against it. It's quick: a patch is only tried when it's made.
    /// </summary>
    internal string WhyNotMake(byte[] rom, PatchData data, ChecksumReport checksums)
    {
        try
        {
            CleanAndChecked(rom, data, checksums);
            return "";
        }
        catch (PatchRefusedException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// The ROM with a new patch for these tables, which did what it should on a pretend processor.
    /// If it has one already, that's taken out first. It can take seconds.
    /// </summary>
    /// <param name="checksums">what the ROM's checksums were like when it was opened</param>
    /// <param name="defined">the tables of the ROM's definition</param>
    /// <param name="tables">the names of the tables to read from RAM</param>
    /// <exception cref="PatchRefusedException">it can't be made; the message is for the user</exception>
    internal byte[] Make(byte[] rom, PatchData data, ChecksumReport checksums, IReadOnlyList<TableDefinition> defined, IReadOnlyList<string> tables)
    {
        byte[] clean = CleanAndChecked(rom, data, checksums);
        List<PatchableTable> picked = TableChoices.Pick(TableChoices.Make(data, defined, patch: null), tables);

        uint patchNumber = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        byte[] patched = new PatchBuilder(clean, data, ProcessorFor(data)).Build(picked, patchNumber);

        if (!PatchRemover.WithoutPatch(patched).SequenceEqual(clean))
        {
            throw new PatchRefusedException("The patch that was made couldn't be taken out again, so nothing was changed.");
        }
        RomPatch patch = PatchRecordFinder.Find(patched).Patch!; // there is one, or it couldn't have been taken out
        new PatchRunCheck(clean, patched, data, patch, RunnerFor(data)).Run();
        return patched;
    }

    /// <summary>
    /// The ROM without its patch. It needs no data file: the patch's record is enough.
    /// </summary>
    /// <exception cref="PatchRefusedException">it has none, or one that can't be trusted; the message is for the user</exception>
    internal static byte[] TakeOut(byte[] rom)
    {
        if (PatchRecordFinder.Find(rom).Status == PatchRecordStatus.None)
        {
            throw new PatchRefusedException("This ROM has no live tuning patch to take out.");
        }
        return PatchRemover.WithoutPatch(rom);
    }

    private byte[] CleanAndChecked(byte[] rom, PatchData data, ChecksumReport checksums)
    {
        if (checksums.Status == ChecksumStatus.Wrong)
        {
            throw new PatchRefusedException($"This ROM's checksums were wrong when it was opened, so it may be a bad read, and the patch can't be made. {checksums.Text}");
        }
        byte[] clean = PatchRemover.WithoutPatch(rom);
        RomChecks.Check(clean, data, ProcessorFor(data));
        RomChecks.CheckOldPatch(rom, clean, data);
        RunnerFor(data); // so the user hears it before picking tables
        return clean;
    }

    private IPatchProcessor ProcessorFor(PatchData data) =>
        _processors.FirstOrDefault(processor => processor.Name == data.Processor)
        ?? throw new PatchRefusedException($"RomTrace can't make a patch for the processor \"{data.Processor}\".");

    private IRomRunner RunnerFor(PatchData data) =>
        _runners.FirstOrDefault(runner => runner.Processor == data.Processor)
        ?? throw new PatchRefusedException($"RomTrace can't check a patch for the processor \"{data.Processor}\", so it can't make one.");
}
