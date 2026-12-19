namespace RomTrace.LiveTuning;

/// <summary>
/// A value the car didn't take.
/// </summary>
/// <param name="At">where the cell starts in its table, in bytes</param>
/// <param name="Value">the cell's bytes that were sent</param>
/// <param name="InCar">what the car still has instead</param>
internal sealed record RefusedValue(int At, byte[] Value, byte[] InCar);

/// <summary>
/// Remembers which of a table's values didn't reach the car, so the same one isn't sent over and
/// over.
/// </summary>
/// <remarks>
/// The first time a value is refused, the old one is to be put back in the ROM. If the user then
/// brings the refused value back, with undo say, it's sent once more. If it's refused again, it's
/// left in the ROM: putting it back adds a step to undo, so the user could never undo past it.
/// </remarks>
internal sealed class RefusedValues
{
    private readonly Dictionary<int, RefusedValue> _toPutBack = [];

    // Refused before too, so they stay in the ROM until their cell is changed.
    private readonly Dictionary<int, byte[]> _left = [];

    // All the values refused so far, by their cell, also once the cell has another value.
    private readonly Dictionary<int, List<byte[]>> _refusedBefore = [];

    // Values sent once that the car gave no good answer to, and that it turned out not to have.
    private readonly Dictionary<int, byte[]> _sentOnce = [];

    public IReadOnlyCollection<RefusedValue> ToPutBack => _toPutBack.Values;

    /// <summary>
    /// How many refused values are left in the ROM.
    /// </summary>
    public int LeftCount => _left.Count;

    public bool IsLeft(int at) => _left.ContainsKey(at);

    /// <summary>
    /// Whether the car refused the value the cell has now.
    /// </summary>
    public bool Has(int at) => _toPutBack.ContainsKey(at) || _left.ContainsKey(at);

    /// <summary>
    /// Notes that the car doesn't have a value that was sent to it. If it said so itself, it
    /// refused the value. If its answer was lost, the value may be sent once more first.
    /// </summary>
    public void CarHasntGot(RefusedValue value, bool carSaidSo)
    {
        if (!carSaidSo && !_sentOnce.ContainsKey(value.At))
        {
            _sentOnce[value.At] = value.Value;
        }
        else if (WasRefusedBefore(value))
        {
            _left[value.At] = value.Value;
        }
        else
        {
            _toPutBack[value.At] = value;
            RememberRefusal(value);
        }
    }

    /// <summary>
    /// Forgets the values that aren't in the ROM any more, but not that they were refused.
    /// </summary>
    /// <param name="inRom">the table's bytes in the ROM now</param>
    public void UseRomBytes(byte[] inRom)
    {
        foreach (RefusedValue refused in _toPutBack.Values.ToList())
        {
            if (!IsInRom(inRom, refused.At, refused.Value))
            {
                _toPutBack.Remove(refused.At);
            }
        }
        RemoveThoseNotInRom(_left, inRom);
        RemoveThoseNotInRom(_sentOnce, inRom);
    }

    /// <summary>
    /// Forgets which values were refused before, as the next ones may go to another car. Those
    /// still to be put back are kept.
    /// </summary>
    public void ForgetEarlierRefusals()
    {
        _left.Clear();
        _refusedBefore.Clear();
    }

    public void Clear()
    {
        _toPutBack.Clear();
        _sentOnce.Clear();
        ForgetEarlierRefusals();
    }

    private bool WasRefusedBefore(RefusedValue value) =>
        _refusedBefore.TryGetValue(value.At, out List<byte[]>? values) && values.Exists(before => before.SequenceEqual(value.Value));

    private void RememberRefusal(RefusedValue value)
    {
        if (!_refusedBefore.TryGetValue(value.At, out List<byte[]>? values))
        {
            values = [];
            _refusedBefore[value.At] = values;
        }
        values.Add(value.Value);
    }

    private static void RemoveThoseNotInRom(Dictionary<int, byte[]> values, byte[] inRom)
    {
        foreach ((int at, byte[] value) in values.ToList())
        {
            if (!IsInRom(inRom, at, value))
            {
                values.Remove(at);
            }
        }
    }

    private static bool IsInRom(byte[] inRom, int at, byte[] value) =>
        inRom.AsSpan(at, value.Length).SequenceEqual(value);
}
