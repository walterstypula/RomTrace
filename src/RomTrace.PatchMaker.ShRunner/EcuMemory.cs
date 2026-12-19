using System.Buffers.Binary;

namespace RomTrace.PatchMaker.ShRunner;

/// <summary>
/// The memory the pretend processor sees: the ROM, the RAM, the chip's own registers (its timers,
/// outputs and so on), and a stack. All of it is big-endian.
/// </summary>
/// <remarks>
/// It's strict: a write to the ROM, an access that isn't on a multiple of its size, or one where
/// there's nothing, ends the run with a <see cref="RunProblemException"/>.
/// </remarks>
internal sealed class EcuMemory
{
    // Each chip has its RAM somewhere in here. All of it is RAM, so it fits every one of them.
    public const uint RamStart = 0xFFFF0000;
    public const uint RamEnd = 0xFFFFE000;
    public const int RamLength = (int)(RamEnd - RamStart);

    // The chip's registers are from the end of the RAM up, and on some chips there are more just
    // below the RAM. How far down isn't the same for each, so the whole last 1 MB of the addresses
    // that isn't RAM counts as registers.
    private const uint RegistersStart = 0xFFF00000;

    // No chip has anything here. So what a function puts on its stack can't be mistaken for a
    // change of the RAM.
    private const uint StackStart = 0xA0000000;
    private const int StackLength = 0x4000;

    /// <summary>
    /// Where the stack is when a function is called. It grows down from here. What's above it
    /// belongs to the caller: there's nothing there, so touching it ends the run.
    /// </summary>
    public const uint StackTop = StackStart + StackLength;

    // How far above that an address still counts as the caller's stack, and not as a wild one.
    private const uint CallersStackLength = 0x1000;

    // Far more than a start-up makes. Without a limit, a function that goes round for ever could
    // fill the computer's memory.
    private const int MostWrites = 1_000_000;

    /// <summary>
    /// What's in the stack before anything is put there.
    /// </summary>
    public const byte StackFill = 0x99;

    private readonly byte[] _rom;
    private readonly byte[] _ram;
    private readonly byte[] _stack = new byte[StackLength];
    private readonly Dictionary<uint, byte> _registers = []; // only those that were written

    /// <param name="rom">only read, so it isn't copied</param>
    /// <param name="ram">changed by the run</param>
    public EcuMemory(byte[] rom, byte[] ram)
    {
        if (ram.Length != RamLength)
        {
            throw new ArgumentException($"The RAM has to be {RamLength} bytes, not {ram.Length}.", nameof(ram));
        }
        _rom = rom;
        _ram = ram;
        _stack.AsSpan().Fill(StackFill);
    }

    /// <summary>
    /// Every write to the RAM and the chip's registers, in the order they were made.
    /// </summary>
    public List<RomWrite> Writes { get; } = [];

    /// <summary>
    /// Whether the program read or wrote what its caller has on the stack.
    /// </summary>
    public bool UsedCallersStack { get; private set; }

    public byte Read8(uint address)
    {
        // The ROM and the RAM come first, as nearly every read is there.
        if (address < _rom.Length)
        {
            return _rom[address];
        }
        if (IsRam(address))
        {
            return _ram[address - RamStart];
        }
        if (IsRegister(address))
        {
            return ReadRegister(address);
        }
        return Bytes(address, 1)[0];
    }

    public ushort Read16(uint address)
    {
        CheckMultiple(address, 2);
        if (IsRegister(address))
        {
            return (ushort)((ReadRegister(address) << 8) | ReadRegister(address + 1));
        }
        return BinaryPrimitives.ReadUInt16BigEndian(Bytes(address, 2));
    }

    public uint Read32(uint address)
    {
        CheckMultiple(address, 4);
        if (IsRegister(address))
        {
            return (uint)((ReadRegister(address) << 24) | (ReadRegister(address + 1) << 16) | (ReadRegister(address + 2) << 8) | ReadRegister(address + 3));
        }
        return BinaryPrimitives.ReadUInt32BigEndian(Bytes(address, 4));
    }

    /// <param name="size">how many bytes: 1, 2 or 4</param>
    /// <param name="value">the bytes to write are its lowest ones</param>
    /// <param name="interruptsHeldOff">whether almost nothing could interrupt the program then</param>
    public void Write(uint address, int size, uint value, bool interruptsHeldOff)
    {
        CheckMultiple(address, size);
        if (address < _rom.Length)
        {
            throw new RunProblemException($"It wrote to the ROM, at {address:X}.");
        }

        if (IsRegister(address))
        {
            WriteRegister(address, size, value);
            KeepWrite(address, size, value, interruptsHeldOff);
            if (DmaUnit.IsStartedBy(address))
            {
                DmaUnit.Run(this, interruptsHeldOff);
            }
            return;
        }

        Span<byte> bytes = Bytes(address, size);
        for (int i = 0; i < size; i++)
        {
            bytes[i] = ByteOf(value, size, i);
        }
        if (IsRam(address))
        {
            KeepWrite(address, size, value, interruptsHeldOff);
        }
    }

    private void KeepWrite(uint address, int size, uint value, bool interruptsHeldOff)
    {
        if (Writes.Count == MostWrites)
        {
            throw new RunProblemException($"It wrote to memory more than {MostWrites} times.");
        }
        Writes.Add(new RomWrite(address, size, OnlyBytes(value, size), interruptsHeldOff));
    }

    /// <summary>
    /// Changes a chip register as the chip itself does. It isn't in <see cref="Writes"/>, as the
    /// program didn't do it.
    /// </summary>
    public void WriteRegister(uint address, int size, uint value)
    {
        for (int i = 0; i < size; i++)
        {
            _registers[address + (uint)i] = ByteOf(value, size, i);
        }
    }

    public static bool IsRam(uint address) => address >= RamStart && address < RamEnd;

    private static bool IsRegister(uint address) => address >= RegistersStart && !IsRam(address);

    // What the chip itself does with its registers isn't known here, so one holds what was last
    // written to it, or 0.
    private byte ReadRegister(uint address) => _registers.GetValueOrDefault(address);

    // The bytes of the ROM, the RAM or the stack at an address.
    private Span<byte> Bytes(uint address, int size)
    {
        if (address < _rom.Length && address + size <= _rom.Length)
        {
            return _rom.AsSpan((int)address, size);
        }
        if (IsRam(address))
        {
            return _ram.AsSpan((int)(address - RamStart), size);
        }
        if (address >= StackStart && address < StackTop)
        {
            return _stack.AsSpan((int)(address - StackStart), size);
        }
        if (address >= StackTop && address < StackTop + CallersStackLength)
        {
            UsedCallersStack = true;
            throw new RunProblemException("It used its caller's stack.");
        }
        throw new RunProblemException($"It used the address {address:X}, where there's nothing.");
    }

    private static void CheckMultiple(uint address, int size)
    {
        if (address % (uint)size != 0)
        {
            throw new RunProblemException($"It read or wrote {size} bytes at {address:X}, which isn't a multiple of {size}.");
        }
    }

    // The first byte is the highest one.
    private static byte ByteOf(uint value, int size, int index) => (byte)(value >> (8 * (size - 1 - index)));

    private static uint OnlyBytes(uint value, int size) => size switch
    {
        1 => (byte)value,
        2 => (ushort)value,
        _ => value,
    };
}
