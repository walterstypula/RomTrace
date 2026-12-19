namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// A pretend SH-2E processor, only for the tests: it runs the few instructions the patch's
/// routines use, and stops with <see cref="PretendFaultException"/> on anything the real processor
/// would not do as the routine means (an odd or unaligned access, a write to ROM, an unknown
/// instruction). It was written from the SH-2 instruction set, not from the code that makes the
/// routines, so it is an independent check of them.
/// </summary>
/// <remarks>
/// Big-endian. Jumps, calls and returns run the one instruction after them first (the delay slot).
/// Only the status register bits the real processor keeps are kept (0x3F3), and only T (bit 0) and
/// the interrupt mask (bits 4 to 7) are used.
/// </remarks>
internal sealed class PretendSh2e
{
    private const uint StatusBitsKept = 0x3F3;
    private const uint TBit = 1;

    private readonly List<Region> regions = [];

    /// <summary>R0 to R15. R15 is the stack.</summary>
    public uint[] R { get; } = new uint[16];

    /// <summary>The way back to the caller.</summary>
    public uint PR { get; set; }

    public uint SR { get; set; }

    public uint PC { get; set; }

    public int Steps { get; private set; }

    /// <summary>Every write to memory, in the order it was made.</summary>
    public List<PretendWrite> Writes { get; } = [];

    public int InterruptMask => (int)(SR >> 4 & 0xF);

    public bool T => (SR & TBit) != 0;

    public void AddMemory(uint start, byte[] bytes, bool canBeWritten) =>
        regions.Add(new Region(start, bytes, canBeWritten));

    public byte[] Memory(uint start, int length)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = Read8(start + (uint)i);
        }
        return bytes;
    }

    /// <summary>
    /// Runs from <see cref="PC"/> until the processor is about to run the instruction at
    /// <paramref name="stopAt"/>.
    /// </summary>
    public void RunUntil(uint stopAt, int mostSteps = 200_000)
    {
        while (PC != stopAt)
        {
            if (Steps++ >= mostSteps)
            {
                throw new PretendFaultException($"Still running after {mostSteps} steps, at {PC:X8}.");
            }
            Step();
        }
    }

    private void Step()
    {
        uint at = PC;
        ushort op = Fetch(at);
        Branch branch = Run(op, at, inDelaySlot: false);
        if (branch.HasDelaySlot)
        {
            // The target is known before the slot runs, as the real processor does it.
            Branch slot = Run(Fetch(at + 2), at + 2, inDelaySlot: true);
            if (slot.Target is not null || slot.HasDelaySlot)
            {
                throw new PretendFaultException($"A jump in the delay slot at {at + 2:X8}.");
            }
            PC = branch.Target!.Value;
        }
        else
        {
            PC = branch.Target ?? at + 2;
        }
    }

    private readonly record struct Branch(uint? Target, bool HasDelaySlot);

    private static readonly Branch NoBranch = new(null, false);

    private Branch Run(ushort op, uint at, bool inDelaySlot)
    {
        int n = op >> 8 & 0xF;
        int m = op >> 4 & 0xF;
        int low = op & 0xF;
        byte byte8 = (byte)(op & 0xFF);
        sbyte signed8 = (sbyte)byte8;

        switch (op >> 12)
        {
            case 0x0:
                if (op == 0x0009)
                {
                    return NoBranch; // nop
                }
                if (op == 0x000B)
                {
                    return new Branch(PR, true); // rts
                }
                if ((op & 0xF0FF) == 0x0002)
                {
                    R[n] = SR; // stc SR,Rn
                    return NoBranch;
                }
                if ((op & 0xF0FF) == 0x002A)
                {
                    R[n] = PR; // sts PR,Rn
                    return NoBranch;
                }
                break;

            case 0x2:
                return Store(op, n, m, low);

            case 0x4:
                return Four(op, n, at);

            case 0x6:
                return Six(op, n, m, low);

            case 0x7:
                R[n] += (uint)(int)signed8; // add #imm,Rn
                return NoBranch;

            case 0x8:
                if ((op & 0xFF00) == 0x8B00) // bf: no delay slot
                {
                    return T ? NoBranch : new Branch(at + 4 + (uint)(signed8 * 2), false);
                }
                break;

            case 0xC:
                if ((op & 0xFF00) == 0xCB00)
                {
                    R[0] |= byte8; // or #imm,R0
                    return NoBranch;
                }
                break;

            case 0xD:
                if (inDelaySlot)
                {
                    // What PC means there differs between processors, so a routine mustn't rely on it.
                    throw new PretendFaultException($"A PC-relative load in a delay slot at {at:X8}.");
                }
                R[n] = Read32((at + 4 & ~3u) + (uint)byte8 * 4); // mov.l @(disp,PC),Rn
                return NoBranch;

            case 0xE:
                R[n] = (uint)(int)signed8; // mov #imm,Rn
                return NoBranch;
        }
        throw new PretendFaultException($"Unknown instruction {op:X4} at {at:X8}.");
    }

    // 2nm0, 2nm1, 2nm2: stores. 2nm4, 2nm5, 2nm6: stores that first take the size off the address.
    private Branch Store(ushort op, int n, int m, int low)
    {
        switch (low)
        {
            case 0x0:
                Write8(R[n], (byte)R[m]);
                return NoBranch;
            case 0x1:
                Write16(R[n], (ushort)R[m]);
                return NoBranch;
            case 0x2:
                Write32(R[n], R[m]);
                return NoBranch;
            case 0x4:
                R[n] -= 1;
                Write8(R[n], (byte)R[m]);
                return NoBranch;
            case 0x5:
                R[n] -= 2;
                Write16(R[n], (ushort)R[m]);
                return NoBranch;
            case 0x6:
                // mov.l Rm,@-Rn: the register is read before the address changes.
                uint value = R[m];
                R[n] -= 4;
                Write32(R[n], value);
                return NoBranch;
        }
        throw new PretendFaultException($"Unknown instruction {op:X4}.");
    }

    private Branch Four(ushort op, int n, uint at)
    {
        switch (op & 0xF0FF)
        {
            case 0x4010: // dt Rn
                R[n] -= 1;
                SR = R[n] == 0 ? SR | TBit : SR & ~TBit;
                return NoBranch;
            case 0x400B: // jsr @Rn
                PR = at + 4;
                return new Branch(R[n], true);
            case 0x402B: // jmp @Rn
                return new Branch(R[n], true);
            case 0x400E: // ldc Rn,SR
                SR = R[n] & StatusBitsKept;
                return NoBranch;
            case 0x4003: // stc.l SR,@-Rn
                R[n] -= 4;
                Write32(R[n], SR);
                return NoBranch;
            case 0x4007: // ldc.l @Rn+,SR
                SR = Read32(R[n]) & StatusBitsKept;
                R[n] += 4;
                return NoBranch;
            case 0x4022: // sts.l PR,@-Rn
                R[n] -= 4;
                Write32(R[n], PR);
                return NoBranch;
            case 0x4026: // lds.l @Rn+,PR
                PR = Read32(R[n]);
                R[n] += 4;
                return NoBranch;
        }
        throw new PretendFaultException($"Unknown instruction {op:X4} at {at:X8}.");
    }

    private Branch Six(ushort op, int n, int m, int low)
    {
        switch (low)
        {
            case 0x0: // mov.b @Rm,Rn: a byte is sign-extended
                R[n] = (uint)(int)(sbyte)Read8(R[m]);
                return NoBranch;
            case 0x1: // mov.w @Rm,Rn: a word is sign-extended
                R[n] = (uint)(int)(short)Read16(R[m]);
                return NoBranch;
            case 0x2: // mov.l @Rm,Rn
                R[n] = Read32(R[m]);
                return NoBranch;
            case 0x3: // mov Rm,Rn
                R[n] = R[m];
                return NoBranch;
            case 0x4: // mov.b @Rm+,Rn: when the two are the same register, the byte wins
                uint byteAt = R[m];
                if (n != m)
                {
                    R[m] += 1;
                }
                R[n] = (uint)(int)(sbyte)Read8(byteAt);
                return NoBranch;
            case 0x5: // mov.w @Rm+,Rn
                uint wordAt = R[m];
                if (n != m)
                {
                    R[m] += 2;
                }
                R[n] = (uint)(int)(short)Read16(wordAt);
                return NoBranch;
            case 0x6: // mov.l @Rm+,Rn
                uint longAt = R[m];
                if (n != m)
                {
                    R[m] += 4;
                }
                R[n] = Read32(longAt);
                return NoBranch;
            case 0xC: // extu.b Rm,Rn
                R[n] = R[m] & 0xFF;
                return NoBranch;
            case 0xD: // extu.w Rm,Rn
                R[n] = R[m] & 0xFFFF;
                return NoBranch;
        }
        throw new PretendFaultException($"Unknown instruction {op:X4}.");
    }

    private ushort Fetch(uint address)
    {
        if (address % 2 != 0)
        {
            throw new PretendFaultException($"An instruction fetch from the odd address {address:X8}.");
        }
        return Read16(address);
    }

    private byte Read8(uint address)
    {
        Region region = RegionAt(address, 1, writing: false);
        return region.Bytes[address - region.Start];
    }

    private ushort Read16(uint address)
    {
        CheckAligned(address, 2);
        Region region = RegionAt(address, 2, writing: false);
        int at = (int)(address - region.Start);
        return (ushort)(region.Bytes[at] << 8 | region.Bytes[at + 1]);
    }

    private uint Read32(uint address)
    {
        CheckAligned(address, 4);
        Region region = RegionAt(address, 4, writing: false);
        int at = (int)(address - region.Start);
        return (uint)(region.Bytes[at] << 24 | region.Bytes[at + 1] << 16 | region.Bytes[at + 2] << 8 | region.Bytes[at + 3]);
    }

    private void Write8(uint address, byte value) => Write(address, 1, value);

    private void Write16(uint address, ushort value)
    {
        CheckAligned(address, 2);
        Write(address, 2, value);
    }

    private void Write32(uint address, uint value)
    {
        CheckAligned(address, 4);
        Write(address, 4, value);
    }

    private void Write(uint address, int size, uint value)
    {
        Region region = RegionAt(address, size, writing: true);
        int at = (int)(address - region.Start);
        for (int i = 0; i < size; i++)
        {
            region.Bytes[at + i] = (byte)(value >> 8 * (size - 1 - i));
        }
        Writes.Add(new PretendWrite(address, size, value, PC, SR));
    }

    private static void CheckAligned(uint address, int size)
    {
        if (address % (uint)size != 0)
        {
            throw new PretendFaultException($"A {size}-byte access at {address:X8}, which isn't a multiple of {size}.");
        }
    }

    private Region RegionAt(uint address, int size, bool writing)
    {
        foreach (Region region in regions)
        {
            if (address >= region.Start && (long)address + size <= (long)region.Start + region.Bytes.Length)
            {
                if (writing && !region.CanBeWritten)
                {
                    throw new PretendFaultException($"A write to ROM at {address:X8}.");
                }
                return region;
            }
        }
        throw new PretendFaultException($"{(writing ? "A write to" : "A read from")} {address:X8}, where there is no memory.");
    }

    private sealed record Region(uint Start, byte[] Bytes, bool CanBeWritten);
}

/// <summary>
/// One write, with where the processor was and what its status register held.
/// </summary>
internal sealed record PretendWrite(uint Address, int Size, uint Value, uint Pc, uint Status)
{
    public int InterruptMask => (int)(Status >> 4 & 0xF);
}

/// <summary>
/// The pretend processor was asked to do what the real one wouldn't, or what it can't.
/// </summary>
internal sealed class PretendFaultException(string message) : Exception(message);
