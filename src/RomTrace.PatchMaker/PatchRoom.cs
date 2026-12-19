using RomTrace.PatchRecord;

namespace RomTrace.PatchMaker;

/// <summary>
/// Hands out room in a free piece of the ROM or the RAM, one thing after another, each on a
/// multiple of 4.
/// </summary>
internal sealed class PatchRoom
{
    private readonly string _name;
    private readonly long _end;
    private long _next;

    /// <param name="name">what it is, to tell the user when it's full, like "ROM"</param>
    /// <param name="free">the piece; it may start anywhere</param>
    public PatchRoom(string name, MemoryRange free)
    {
        _name = name;
        _end = free.End;
        _next = RoundUp(free.Start);
        Start = _next;
    }

    /// <summary>
    /// Where the first thing goes.
    /// </summary>
    public long Start { get; }

    /// <summary>
    /// What's been handed out so far.
    /// </summary>
    public MemoryRange Used => new((uint)Start, (uint)(_next - Start));

    /// <summary>
    /// How many bytes are left.
    /// </summary>
    public long Left => Math.Max(0, _end - _next);

    /// <summary>
    /// Takes room for this many bytes, and gives its address.
    /// </summary>
    /// <exception cref="PatchRefusedException">there isn't enough left</exception>
    public uint Take(long length)
    {
        long needed = RoundUp(length);
        if (needed > Left)
        {
            throw new PatchRefusedException($"The patch doesn't fit: there isn't enough free {_name} in this ECU. Pick fewer tables.");
        }
        long address = _next;
        _next += needed;
        return (uint)address;
    }

    private static long RoundUp(long number) => (number + 3) / 4 * 4;
}
