using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// A table's axes in the open ROM and in the car's flash. The car goes on using its own, so a
/// value sent to a table whose axes differ would end up at another rpm or load.
/// </summary>
internal sealed class TableAxes
{
    private readonly IReadOnlyList<ComparedBytes> _axes;

    /// <param name="axes">every axis that has bytes in the ROM; one with fixed labels has none to compare</param>
    public TableAxes(IReadOnlyList<ComparedBytes> axes)
    {
        _axes = axes;
    }

    public IReadOnlyList<ComparedBytes> All => _axes;

    /// <summary>
    /// True once the car's are known to be the ROM's.
    /// </summary>
    public bool AreTheSame => _axes.All(axis => axis.IsTheSame);

    /// <summary>
    /// Why the table's changes never go to the car, as the rest of a sentence, or "" when nothing
    /// is known to be wrong.
    /// </summary>
    public string Problem
    {
        get
        {
            foreach (ComparedBytes axis in _axes)
            {
                if (axis.GaveUp)
                {
                    return "its axes couldn't be read from the car";
                }
                if (axis.IsChecked && !axis.IsTheSame)
                {
                    return "its axes in the car aren't the ones in this ROM";
                }
            }
            return "";
        }
    }

    /// <summary>
    /// The axis to read from next, or null when nothing more is needed to know whether they're
    /// the same.
    /// </summary>
    public ComparedBytes? NextToRead()
    {
        if (Problem != "")
        {
            return null;
        }
        return _axes.FirstOrDefault(axis => axis.NextPiece() is not null);
    }

    public void LookAtRom(RomImage rom)
    {
        foreach (ComparedBytes axis in _axes)
        {
            axis.UseRomBytes(rom.ReadBytes((int)axis.Address, axis.Length));
        }
    }

    public void ForgetCar()
    {
        foreach (ComparedBytes axis in _axes)
        {
            axis.ForgetCar();
        }
    }

    /// <summary>
    /// Whether any of these edits changes a byte of an axis.
    /// </summary>
    public bool AreTouchedBy(IReadOnlyList<ByteEdit> edits) =>
        _axes.Any(axis => Touches(edits, (int)axis.Address, axis.Length));

    /// <summary>
    /// Whether any of these edits changes a byte in this part of the ROM.
    /// </summary>
    public static bool Touches(IReadOnlyList<ByteEdit> edits, int address, int length) =>
        edits.Any(edit => edit.Address < address + length && address < edit.Address + edit.After.Length);
}
