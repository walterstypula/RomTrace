namespace RomTrace.PatchMaker.ShRunner;

/// <summary>
/// A pretend SH-2E processor. It was written from the public instruction set, and not from the
/// code that makes a patch's routines, so it's an independent check of them.
/// </summary>
/// <remarks>
/// It knows the instructions for whole numbers. Anything else ends the run: those for floating
/// point, and "sleep", "trapa" and "rte", which a function has no use for. There are no interrupts,
/// and it knows nothing of how long things take.
/// </remarks>
internal sealed partial class Sh2eCpu
{
    // The status register (SR): T is the result of a comparison or a carry, S is for mac, Q and M
    // are for dividing, and the 4 bits F0 are the interrupt level. It has no other bits.
    private const uint StatusBits = 0x3F3;
    private const uint TBit = 1;
    private const uint SBit = 2;
    private const int InterruptLevelShift = 4;
    private const uint InterruptLevelBits = 0xF0;
    private const uint QBit = 0x100;
    private const uint MBit = 0x200;

    // From this level on, only the most urgent interrupts (level 15) or none get through.
    private const int HeldOffLevel = 14;

    private readonly EcuMemory _memory;

    private uint _pc;              // the instruction that runs next
    private uint _afterNext;       // the one after that
    private bool _nextIsInDelaySlot;
    private bool _inDelaySlot;     // the same, for the one that's running

    public Sh2eCpu(EcuMemory memory)
    {
        _memory = memory;
    }

    /// <summary>R0 to R15. R15 is the stack.</summary>
    public uint[] R { get; } = new uint[16];

    /// <summary>The way back to the caller.</summary>
    public uint PR { get; set; }

    /// <summary>The status register.</summary>
    public uint SR { get; set; }

    /// <summary>The start of the memory that some instructions reach with a short distance.</summary>
    public uint GBR { get; set; }

    /// <summary>Where the list of interrupt functions is. Nothing here uses it.</summary>
    public uint VBR { get; set; }

    /// <summary>The top half of what a multiplication gives.</summary>
    public uint MACH { get; set; }

    /// <summary>The bottom half of what a multiplication gives.</summary>
    public uint MACL { get; set; }

    public int InterruptLevel => (int)((SR & InterruptLevelBits) >> InterruptLevelShift);

    public void SetInterruptLevel(int level) => SR = (SR & ~InterruptLevelBits) | ((uint)level << InterruptLevelShift);

    public bool T
    {
        get => (SR & TBit) != 0;
        private set => SetStatusBit(TBit, value);
    }

    /// <summary>
    /// Runs from one address until it's about to run the instruction at another.
    /// </summary>
    /// <exception cref="RunProblemException">it went wrong, or took too many steps</exception>
    public void Run(uint from, uint stopAt, int mostSteps)
    {
        _pc = from;
        _afterNext = from + 2;
        for (int steps = 0; _pc != stopAt; steps++)
        {
            if (steps == mostSteps)
            {
                throw new RunProblemException($"It was still running after {mostSteps} instructions, at {_pc:X}.");
            }
            Step();
        }
    }

    private void Step()
    {
        uint at = _pc;
        if (at % 2 != 0)
        {
            throw new RunProblemException($"It jumped to {at:X}, an odd address.");
        }
        ushort instruction = _memory.Read16(at);

        _pc = _afterNext;
        _afterNext = _pc + 2;
        _inDelaySlot = _nextIsInDelaySlot;
        _nextIsInDelaySlot = false;
        Do(instruction, at);
    }

    /// <summary>
    /// Goes to an address after the next instruction. Most jumps of this processor run the one
    /// instruction after them first (it's in their "delay slot").
    /// </summary>
    private void JumpAfterNext(uint target, uint at)
    {
        CheckNotInDelaySlot(at);
        _afterNext = target;
        _nextIsInDelaySlot = true;
    }

    private void JumpNow(uint target)
    {
        _pc = target;
        _afterNext = target + 2;
    }

    // For jumps, which the processor refuses there, and for what's read from a distance to the
    // instruction itself: the manual counts that from the jump's target, which no program means.
    private void CheckNotInDelaySlot(uint at)
    {
        if (_inDelaySlot)
        {
            throw new RunProblemException($"The instruction at {at:X} can't be straight after a jump.");
        }
    }

    private static RunProblemException Unknown(ushort instruction, uint at) =>
        new($"The instruction {instruction:X4} at {at:X} isn't known.");

    private uint TAsNumber => SR & TBit;

    private void SetStatusBit(uint bit, bool isSet) => SR = isSet ? (SR | bit) : (SR & ~bit);

    private void Write8(uint address, uint value) => _memory.Write(address, 1, value, InterruptLevel >= HeldOffLevel);

    private void Write16(uint address, uint value) => _memory.Write(address, 2, value, InterruptLevel >= HeldOffLevel);

    private void Write32(uint address, uint value) => _memory.Write(address, 4, value, InterruptLevel >= HeldOffLevel);

    // A byte or a word that's read into a register keeps its sign.
    private uint ReadSigned8(uint address) => (uint)(sbyte)_memory.Read8(address);

    private uint ReadSigned16(uint address) => (uint)(short)_memory.Read16(address);

    private uint Read32(uint address) => _memory.Read32(address);

    private void Push(int stack, uint value)
    {
        Write32(R[stack] - 4, value);
        R[stack] -= 4;
    }

    private uint Pop(int stack)
    {
        uint value = Read32(R[stack]);
        R[stack] += 4;
        return value;
    }
}
