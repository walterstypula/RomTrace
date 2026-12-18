using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// The car's copy of a table: every byte of its cells, in order.
/// </summary>
internal sealed record CarCopy(string Table, StoredValues Cells, byte[] Bytes);

/// <summary>
/// Copies the car's values of a table into the open ROM, as one step to undo. Nothing is sent to
/// the car.
/// </summary>
public sealed class StartFromCar
{
    // A change made long after it was asked for would surprise the user.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    private readonly LiveTuner _tuner;
    private readonly RomSession _romSession;

    public StartFromCar(LiveTuner tuner, RomSession romSession)
    {
        _tuner = tuner;
        _romSession = romSession;
    }

    /// <summary>
    /// Does a live.startFrom command.
    /// </summary>
    /// <exception cref="InvalidOperationException">nothing was changed; the message is for the user</exception>
    /// <exception cref="RomEditRefusedException">the same</exception>
    public async Task RunAsync(LiveCommand command)
    {
        if (command.From == "table")
        {
            throw new InvalidOperationException("RomTrace can't write to the car yet. It can only copy the car's values into the ROM.");
        }
        if (command.From != "car")
        {
            throw new InvalidOperationException("The command doesn't say to start from the car, so nothing was changed.");
        }
        if (command.RomNumber is null)
        {
            throw new InvalidOperationException("The command doesn't say which ROM it's for, so nothing was changed.");
        }

        // The car's bytes are only fetched once it's this edit's turn: while it waited, the car
        // may have been disconnected, or the table read again.
        await _romSession.EditOpenRomAsync(command.RomNumber.Value, changedBy: null, LongestWait,
            open => CopyInto(open.Rom, _tuner.CopyToStartFrom(command)));
    }

    // The car's bytes go in as they are, past the definition's limits or not: the engine is
    // running on them.
    private static RomEdit<int> CopyInto(RomImage rom, CarCopy car)
    {
        List<ByteEdit> edits = DifferingCells(rom, car);
        if (edits.Count == 0)
        {
            throw new InvalidOperationException($"\"{car.Table}\" is the same in the car already, so nothing was changed.");
        }
        rom.Apply(edits, car.Table);
        string cells = edits.Count == 1 ? "1 cell" : $"{edits.Count} cells";
        return new RomEdit<int>(edits.Count, car.Table, $"Copied the car's values into \"{car.Table}\" ({cells} changed).{PastLimitsText(rom, car, edits)}");
    }

    // Values past the limits are copied all the same, but the user should know they're there.
    private static string PastLimitsText(RomImage rom, CarCopy car, List<ByteEdit> copied)
    {
        int count = CountPastLimits(rom, car.Cells, copied);
        if (count == 0)
        {
            return "";
        }
        if (copied.Count == 1)
        {
            return " It's past the table's limits.";
        }
        string are = count == 1 ? "is" : "are";
        return $" {count} of them {are} past the table's limits.";
    }

    private static int CountPastLimits(RomImage rom, StoredValues cells, List<ByteEdit> copied)
    {
        int count = 0;
        foreach (ByteEdit edit in copied)
        {
            int index = (edit.Address - cells.Address) / cells.Storage.Size;
            if (cells.Scaling.IsPastLimits(rom.ReadValue(cells, index)))
            {
                count++;
            }
        }
        return count;
    }

    // Only the cells that differ, so the others aren't marked as changed.
    private static List<ByteEdit> DifferingCells(RomImage rom, CarCopy car)
    {
        var edits = new List<ByteEdit>();
        int cellSize = car.Cells.Storage.Size;
        for (int at = 0; at < car.Bytes.Length; at += cellSize)
        {
            int address = car.Cells.Address + at;
            byte[] inRom = rom.ReadBytes(address, cellSize);
            byte[] inCar = car.Bytes[at..(at + cellSize)];
            if (!inCar.SequenceEqual(inRom))
            {
                edits.Add(new ByteEdit(address, inRom, inCar));
            }
        }
        return edits;
    }
}
