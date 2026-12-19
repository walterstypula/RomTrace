using System.Buffers.Binary;

namespace RomTrace.PatchMaker.Sh;

/// <summary>
/// Puts machine code for the SH-2E together, one instruction a call. Each is 2 bytes, big-endian.
/// </summary>
/// <remarks>
/// After a jump (jsr, jmp, rts) the processor still runs the one instruction that follows, before
/// anything at the place it jumps to. The methods don't add that instruction: the routine does.
/// </remarks>
internal sealed class ShCode
{
    private const ushort NopCode = 0x0009;
    private const ushort LoadNumberCode = 0xD000;

    private readonly uint _address;
    private readonly List<ushort> _instructions = [];

    // The 4-byte numbers the code loads. They don't fit in an instruction, so they're put after
    // the code, and each is loaded from there.
    private readonly List<LoadedNumber> _numbers = [];

    private sealed record LoadedNumber(int Instruction, uint Value);

    /// <param name="address">where the code will be in the ROM</param>
    public ShCode(uint address)
    {
        if (address % 2 != 0)
        {
            throw new ArgumentException("Code can't be at an odd address.", nameof(address));
        }
        _address = address;
    }

    /// <summary>
    /// The place the next instruction gets, to branch back to.
    /// </summary>
    public int Here => _instructions.Count;

    /// <summary>nop: does nothing.</summary>
    public void Nop() => _instructions.Add(NopCode);

    /// <summary>mov.l @(disp,PC),Rn: loads a 4-byte number that's after the code.</summary>
    public void LoadNumber(int to, uint value)
    {
        _numbers.Add(new LoadedNumber(_instructions.Count, value));
        Add(LoadNumberCode, n: to);
    }

    /// <summary>mov #value,Rn: sets a register to a small number.</summary>
    public void SetTo(int register, sbyte value) => Add(0xE000 | (byte)value, n: register);

    /// <summary>add #value,Rn.</summary>
    public void AddNumber(int register, sbyte value) => Add(0x7000 | (byte)value, n: register);

    /// <summary>mov.l @Rm+,Rn: reads 4 bytes, and moves the address past them.</summary>
    public void ReadLongAndStep(int address, int to) => Add(0x6006, n: to, m: address);

    /// <summary>mov.b @Rm+,Rn: reads 1 byte, and moves the address past it.</summary>
    public void ReadByteAndStep(int address, int to) => Add(0x6004, n: to, m: address);

    /// <summary>mov.w @Rm,Rn: reads 2 bytes. A number of 0x8000 or more comes out negative.</summary>
    public void ReadWord(int address, int to) => Add(0x6001, n: to, m: address);

    /// <summary>extu.w Rn,Rn: clears the top 2 bytes, so a 2-byte number is never negative.</summary>
    public void ClearTopHalf(int register) => Add(0x600D, n: register, m: register);

    /// <summary>mov.l Rm,@Rn: writes 4 bytes.</summary>
    public void WriteLong(int from, int address) => Add(0x2002, n: address, m: from);

    /// <summary>mov.b Rm,@Rn: writes 1 byte.</summary>
    public void WriteByte(int from, int address) => Add(0x2000, n: address, m: from);

    /// <summary>dt Rn: takes 1 off, and remembers whether that made it 0.</summary>
    public void CountDown(int register) => Add(0x4010, n: register);

    /// <summary>bf: branches back unless the last count down made 0. Nothing after it is run first.</summary>
    public void BranchBackUnlessZero(int target)
    {
        // Counted in instructions, from 2 past this one.
        int distance = target - (_instructions.Count + 2);
        if (distance is < sbyte.MinValue or >= 0)
        {
            throw new InvalidOperationException("That's too far for a branch, or not back.");
        }
        Add(0x8B00 | (byte)distance);
    }

    /// <summary>jsr @Rn: calls a function. The instruction after it runs first.</summary>
    public void Call(int register) => Add(0x400B, n: register);

    /// <summary>jmp @Rn: jumps. The instruction after it runs first.</summary>
    public void Jump(int register) => Add(0x402B, n: register);

    /// <summary>rts: goes back to the caller. The instruction after it runs first.</summary>
    public void Return() => Add(0x000B);

    /// <summary>sts.l PR,@-R15: puts the way back to the caller on the stack.</summary>
    public void PushWayBack() => Add(0x4F22);

    /// <summary>lds.l @R15+,PR: takes the way back to the caller off the stack.</summary>
    public void PopWayBack() => Add(0x4F26);

    /// <summary>stc.l SR,@-R15: puts the status register, with the interrupt mask in it, on the stack.</summary>
    public void PushStatus() => Add(0x4F03);

    /// <summary>ldc.l @R15+,SR: takes the status register off the stack.</summary>
    public void PopStatus() => Add(0x4F07);

    /// <summary>stc SR,Rn: copies the status register.</summary>
    public void CopyStatusTo(int register) => Add(0x0002, n: register);

    /// <summary>ldc Rn,SR: sets the status register.</summary>
    public void SetStatusFrom(int register) => Add(0x400E, n: register);

    /// <summary>or #value,R0: sets bits. The processor only has this for R0.</summary>
    public void SetBitsInR0(byte bits) => Add(0xCB00 | bits);

    /// <summary>
    /// Adds instructions that were made already.
    /// </summary>
    public void AddAsTheyAre(byte[] instructions)
    {
        for (int i = 0; i < instructions.Length; i += 2)
        {
            _instructions.Add(BinaryPrimitives.ReadUInt16BigEndian(instructions.AsSpan(i)));
        }
    }

    /// <summary>
    /// The whole code, with its numbers after it.
    /// </summary>
    public byte[] ToBytes()
    {
        var instructions = new List<ushort>(_instructions);
        // A 4-byte number can only be loaded from a multiple of 4.
        if ((_address + instructions.Count * 2) % 4 != 0)
        {
            instructions.Add(NopCode);
        }

        int numbersAt = instructions.Count * 2;
        var bytes = new byte[numbersAt + _numbers.Count * 4];
        for (int i = 0; i < _numbers.Count; i++)
        {
            int numberAt = numbersAt + i * 4;
            int instruction = _numbers[i].Instruction;
            instructions[instruction] |= StepsTo(numberAt, instruction * 2);
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(numberAt), _numbers[i].Value);
        }
        for (int i = 0; i < instructions.Count; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), instructions[i]);
        }
        return bytes;
    }

    // The processor counts from 4 past the instruction, rounded down to a multiple of 4, in
    // steps of 4. The instruction has 1 byte for it.
    private byte StepsTo(int numberAt, int instructionAt)
    {
        long from = (_address + instructionAt + 4) / 4 * 4;
        long steps = (_address + numberAt - from) / 4;
        if (steps is < 0 or > byte.MaxValue)
        {
            throw new InvalidOperationException("That's too far from the code to load a number from.");
        }
        return (byte)steps;
    }

    // Most instructions have one register as their second hex digit (n), and another, if they
    // use two, as their third (m).
    private void Add(int code, int n = 0, int m = 0) => _instructions.Add((ushort)(code | n << 8 | m << 4));
}
