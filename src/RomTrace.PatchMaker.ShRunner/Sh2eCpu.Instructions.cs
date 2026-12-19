namespace RomTrace.PatchMaker.ShRunner;

// What each instruction does, sorted by its first hex digit. An instruction has 4 digits. In most,
// the second is the register that's changed (n) and the third another one (m). Each has its name
// in the instruction set next to it, where "Rm,Rn" means from Rm to Rn, and "@" the memory at an
// address.
internal sealed partial class Sh2eCpu
{
    private void Do(ushort instruction, uint at)
    {
        int n = (instruction >> 8) & 0xF;
        int m = (instruction >> 4) & 0xF;
        uint low4 = (uint)instruction & 0xF;
        uint low8 = (uint)instruction & 0xFF;
        uint signed8 = (uint)(sbyte)low8;

        switch (instruction >> 12)
        {
            case 0x0: Do0(instruction, n, m, at); break;
            case 0x1: Write32(R[n] + low4 * 4, R[m]); break;        // mov.l Rm,@(distance,Rn)
            case 0x2: Do2(instruction, n, m, at); break;
            case 0x3: Do3(instruction, n, m, at); break;
            case 0x4: Do4(instruction, n, m, at); break;
            case 0x5: R[n] = Read32(R[m] + low4 * 4); break;        // mov.l @(distance,Rm),Rn
            case 0x6: Do6(instruction, n, m); break;
            case 0x7: R[n] += signed8; break;                       // add #number,Rn
            case 0x8: Do8(instruction, at); break;
            case 0x9:                                               // mov.w @(distance,PC),Rn
                CheckNotInDelaySlot(at);
                R[n] = ReadSigned16(at + 4 + low8 * 2);
                break;
            case 0xA:                                               // bra
                JumpAfterNext(at + 4 + SignedDistance12(instruction), at);
                break;
            case 0xB:                                               // bsr
                JumpAfterNext(at + 4 + SignedDistance12(instruction), at);
                PR = at + 4;
                break;
            case 0xC: DoC(instruction, at); break;
            case 0xD:                                               // mov.l @(distance,PC),Rn
                CheckNotInDelaySlot(at);
                R[n] = Read32(NearestLong(at) + low8 * 4);
                break;
            case 0xE: R[n] = signed8; break;                        // mov #number,Rn
            default: throw Unknown(instruction, at);                // F: floating point
        }
    }

    // The last 3 digits as a signed number of instructions, in bytes.
    private static uint SignedDistance12(ushort instruction)
    {
        int distance = instruction & 0xFFF;
        if (distance >= 0x800)
        {
            distance -= 0x1000;
        }
        return (uint)(distance * 2);
    }

    // What 4-byte numbers near an instruction are counted from: it's always on a multiple of 4.
    private static uint NearestLong(uint at) => (at + 4) & ~3u;

    private void Do0(ushort instruction, int n, int m, uint at)
    {
        switch (instruction & 0xF)
        {
            case 0x4: Write8(R[0] + R[n], R[m]); return;            // mov.b Rm,@(R0,Rn)
            case 0x5: Write16(R[0] + R[n], R[m]); return;           // mov.w Rm,@(R0,Rn)
            case 0x6: Write32(R[0] + R[n], R[m]); return;           // mov.l Rm,@(R0,Rn)
            case 0x7: MACL = R[n] * R[m]; return;                   // mul.l Rm,Rn
            case 0xC: R[n] = ReadSigned8(R[0] + R[m]); return;      // mov.b @(R0,Rm),Rn
            case 0xD: R[n] = ReadSigned16(R[0] + R[m]); return;     // mov.w @(R0,Rm),Rn
            case 0xE: R[n] = Read32(R[0] + R[m]); return;           // mov.l @(R0,Rm),Rn
            case 0xF: MultiplyAndAddLongs(n, m); return;            // mac.l @Rm+,@Rn+
        }

        switch (instruction & 0xFF)
        {
            case 0x02: R[n] = SR; return;                           // stc SR,Rn
            case 0x12: R[n] = GBR; return;                          // stc GBR,Rn
            case 0x22: R[n] = VBR; return;                          // stc VBR,Rn
            case 0x03:                                              // bsrf Rn
                JumpAfterNext(at + 4 + R[n], at);
                PR = at + 4;
                return;
            case 0x23: JumpAfterNext(at + 4 + R[n], at); return;    // braf Rn
            case 0x29: R[n] = TAsNumber; return;                    // movt Rn
            case 0x0A: R[n] = MACH; return;                         // sts MACH,Rn
            case 0x1A: R[n] = MACL; return;                         // sts MACL,Rn
            case 0x2A: R[n] = PR; return;                           // sts PR,Rn
        }

        switch (instruction)
        {
            case 0x0008: T = false; return;                         // clrt
            case 0x0018: T = true; return;                          // sett
            case 0x0028: MACH = 0; MACL = 0; return;                // clrmac
            case 0x0009: return;                                    // nop
            case 0x0019: SR &= ~(MBit | QBit | TBit); return;       // div0u
            case 0x000B: JumpAfterNext(PR, at); return;             // rts
        }
        throw Unknown(instruction, at);
    }

    private void Do2(ushort instruction, int n, int m, uint at)
    {
        uint value = R[m];
        switch (instruction & 0xF)
        {
            case 0x0: Write8(R[n], value); break;                   // mov.b Rm,@Rn
            case 0x1: Write16(R[n], value); break;                  // mov.w Rm,@Rn
            case 0x2: Write32(R[n], value); break;                  // mov.l Rm,@Rn
            case 0x4: R[n] -= 1; Write8(R[n], value); break;        // mov.b Rm,@-Rn
            case 0x5: R[n] -= 2; Write16(R[n], value); break;       // mov.w Rm,@-Rn
            case 0x6: Push(n, value); break;                        // mov.l Rm,@-Rn
            case 0x7:                                               // div0s Rm,Rn
                SetStatusBit(QBit, IsNegative(R[n]));
                SetStatusBit(MBit, IsNegative(value));
                T = IsNegative(R[n]) != IsNegative(value);
                break;
            case 0x8: T = (R[n] & value) == 0; break;               // tst Rm,Rn
            case 0x9: R[n] &= value; break;                         // and Rm,Rn
            case 0xA: R[n] ^= value; break;                         // xor Rm,Rn
            case 0xB: R[n] |= value; break;                         // or Rm,Rn
            case 0xC: T = HasAByteTheSame(R[n], value); break;      // cmp/str Rm,Rn
            case 0xD: R[n] = (value << 16) | (R[n] >> 16); break;       // xtrct Rm,Rn
            case 0xE: MACL = (uint)(ushort)R[n] * (ushort)value; break; // mulu.w Rm,Rn
            case 0xF: MACL = (uint)((short)R[n] * (short)value); break; // muls.w Rm,Rn
            default: throw Unknown(instruction, at);
        }
    }

    private void Do3(ushort instruction, int n, int m, uint at)
    {
        switch (instruction & 0xF)
        {
            case 0x0: T = R[n] == R[m]; break;                      // cmp/eq Rm,Rn
            case 0x2: T = R[n] >= R[m]; break;                      // cmp/hs Rm,Rn
            case 0x3: T = (int)R[n] >= (int)R[m]; break;            // cmp/ge Rm,Rn
            case 0x4: DivideOneBit(n, m); break;                    // div1 Rm,Rn
            case 0x5: SetMac((ulong)R[n] * R[m]); break;            // dmulu.l Rm,Rn
            case 0x6: T = R[n] > R[m]; break;                       // cmp/hi Rm,Rn
            case 0x7: T = (int)R[n] > (int)R[m]; break;             // cmp/gt Rm,Rn
            case 0x8: R[n] -= R[m]; break;                          // sub Rm,Rn
            case 0xA: R[n] = SubtractWithT(R[n], R[m]); break;      // subc Rm,Rn
            case 0xB: KeepAndSeeIfItFits(n, (long)(int)R[n] - (int)R[m]); break; // subv Rm,Rn
            case 0xC: R[n] += R[m]; break;                          // add Rm,Rn
            case 0xD: SetMac((ulong)((long)(int)R[n] * (int)R[m])); break; // dmuls.l Rm,Rn
            case 0xE:                                               // addc Rm,Rn
                ulong sum = (ulong)R[n] + R[m] + TAsNumber;
                R[n] = (uint)sum;
                T = sum > uint.MaxValue;
                break;
            case 0xF: KeepAndSeeIfItFits(n, (long)(int)R[n] + (int)R[m]); break; // addv Rm,Rn
            default: throw Unknown(instruction, at);
        }
    }

    private void Do4(ushort instruction, int n, int m, uint at)
    {
        if ((instruction & 0xF) == 0xF)
        {
            MultiplyAndAddWords(n, m);                              // mac.w @Rm+,@Rn+
            return;
        }

        uint value = R[n];
        switch (instruction & 0xFF)
        {
            // Moving the bits of a register. The bit that falls off goes to T.
            case 0x00:                                              // shll Rn
            case 0x20: R[n] = value << 1; T = IsNegative(value); break; // shal Rn
            case 0x01: R[n] = value >> 1; T = IsOdd(value); break;  // shlr Rn
            case 0x21: R[n] = (uint)((int)value >> 1); T = IsOdd(value); break; // shar Rn
            case 0x04: R[n] = (value << 1) | (value >> 31); T = IsNegative(value); break; // rotl Rn
            case 0x05: R[n] = (value >> 1) | (value << 31); T = IsOdd(value); break; // rotr Rn
            case 0x24: R[n] = (value << 1) | TAsNumber; T = IsNegative(value); break; // rotcl Rn
            case 0x25: R[n] = (value >> 1) | (TAsNumber << 31); T = IsOdd(value); break; // rotcr Rn
            case 0x08: R[n] = value << 2; break;                    // shll2 Rn
            case 0x18: R[n] = value << 8; break;                    // shll8 Rn
            case 0x28: R[n] = value << 16; break;                   // shll16 Rn
            case 0x09: R[n] = value >> 2; break;                    // shlr2 Rn
            case 0x19: R[n] = value >> 8; break;                    // shlr8 Rn
            case 0x29: R[n] = value >> 16; break;                   // shlr16 Rn

            case 0x10: R[n] = value - 1; T = R[n] == 0; break;      // dt Rn
            case 0x11: T = (int)value >= 0; break;                  // cmp/pz Rn
            case 0x15: T = (int)value > 0; break;                   // cmp/pl Rn
            case 0x1B:                                              // tas.b @Rn
                byte tested = _memory.Read8(value);
                T = tested == 0;
                Write8(value, (uint)tested | 0x80);
                break;

            case 0x0B: JumpAfterNext(value, at); PR = at + 4; break; // jsr @Rn
            case 0x2B: JumpAfterNext(value, at); break;             // jmp @Rn

            // The special registers: onto the stack, off it, and from another register.
            case 0x03: Push(n, SR); break;                          // stc.l SR,@-Rn
            case 0x13: Push(n, GBR); break;                         // stc.l GBR,@-Rn
            case 0x23: Push(n, VBR); break;                         // stc.l VBR,@-Rn
            case 0x02: Push(n, MACH); break;                        // sts.l MACH,@-Rn
            case 0x12: Push(n, MACL); break;                        // sts.l MACL,@-Rn
            case 0x22: Push(n, PR); break;                          // sts.l PR,@-Rn
            case 0x07: SR = Pop(n) & StatusBits; break;             // ldc.l @Rn+,SR
            case 0x17: GBR = Pop(n); break;                         // ldc.l @Rn+,GBR
            case 0x27: VBR = Pop(n); break;                         // ldc.l @Rn+,VBR
            case 0x06: MACH = Pop(n); break;                        // lds.l @Rn+,MACH
            case 0x16: MACL = Pop(n); break;                        // lds.l @Rn+,MACL
            case 0x26: PR = Pop(n); break;                          // lds.l @Rn+,PR
            case 0x0E: SR = value & StatusBits; break;              // ldc Rn,SR
            case 0x1E: GBR = value; break;                          // ldc Rn,GBR
            case 0x2E: VBR = value; break;                          // ldc Rn,VBR
            case 0x0A: MACH = value; break;                         // lds Rn,MACH
            case 0x1A: MACL = value; break;                         // lds Rn,MACL
            case 0x2A: PR = value; break;                           // lds Rn,PR
            default: throw Unknown(instruction, at);
        }
    }

    private void Do6(ushort instruction, int n, int m)
    {
        uint value = R[m];
        switch (instruction & 0xF)
        {
            case 0x0: R[n] = ReadSigned8(value); break;             // mov.b @Rm,Rn
            case 0x1: R[n] = ReadSigned16(value); break;            // mov.w @Rm,Rn
            case 0x2: R[n] = Read32(value); break;                  // mov.l @Rm,Rn
            case 0x3: R[n] = value; break;                          // mov Rm,Rn

            // Rm goes on first, so if the two are the same register, what was read stays in it.
            case 0x4: R[m] += 1; R[n] = ReadSigned8(value); break;  // mov.b @Rm+,Rn
            case 0x5: R[m] += 2; R[n] = ReadSigned16(value); break; // mov.w @Rm+,Rn
            case 0x6: R[m] += 4; R[n] = Read32(value); break;       // mov.l @Rm+,Rn

            case 0x7: R[n] = ~value; break;                         // not Rm,Rn
            case 0x8:                                               // swap.b Rm,Rn: the lowest two bytes
                R[n] = (value & 0xFFFF0000) | ((value & 0xFF) << 8) | ((value >> 8) & 0xFF);
                break;
            case 0x9: R[n] = (value << 16) | (value >> 16); break;      // swap.w Rm,Rn
            case 0xA: R[n] = SubtractWithT(0, value); break;        // negc Rm,Rn
            case 0xB: R[n] = 0 - value; break;                      // neg Rm,Rn
            case 0xC: R[n] = (byte)value; break;                    // extu.b Rm,Rn
            case 0xD: R[n] = (ushort)value; break;                  // extu.w Rm,Rn
            case 0xE: R[n] = (uint)(sbyte)value; break;             // exts.b Rm,Rn
            case 0xF: R[n] = (uint)(short)value; break;             // exts.w Rm,Rn
        }
    }

    private void Do8(ushort instruction, uint at)
    {
        int m = (instruction >> 4) & 0xF;
        uint low4 = (uint)instruction & 0xF;
        uint signed8 = (uint)(sbyte)(instruction & 0xFF);
        uint target = at + 4 + signed8 * 2;

        switch ((instruction >> 8) & 0xF)
        {
            case 0x0: Write8(R[m] + low4, R[0]); break;             // mov.b R0,@(distance,Rm)
            case 0x1: Write16(R[m] + low4 * 2, R[0]); break;        // mov.w R0,@(distance,Rm)
            case 0x4: R[0] = ReadSigned8(R[m] + low4); break;       // mov.b @(distance,Rm),R0
            case 0x5: R[0] = ReadSigned16(R[m] + low4 * 2); break;  // mov.w @(distance,Rm),R0
            case 0x8: T = R[0] == signed8; break;                   // cmp/eq #number,R0
            case 0x9:                                               // bt
                CheckNotInDelaySlot(at);                            // also when it doesn't jump
                if (T)
                {
                    JumpNow(target);
                }
                break;
            case 0xB:                                               // bf
                CheckNotInDelaySlot(at);
                if (!T)
                {
                    JumpNow(target);
                }
                break;
            case 0xD:                                               // bt/s
                CheckNotInDelaySlot(at);
                if (T)
                {
                    JumpAfterNext(target, at);
                }
                break;
            case 0xF:                                               // bf/s
                CheckNotInDelaySlot(at);
                if (!T)
                {
                    JumpAfterNext(target, at);
                }
                break;
            default: throw Unknown(instruction, at);
        }
    }

    private void DoC(ushort instruction, uint at)
    {
        uint low8 = (uint)instruction & 0xFF;
        uint place = GBR + R[0]; // for the last four
        switch ((instruction >> 8) & 0xF)
        {
            case 0x0: Write8(GBR + low8, R[0]); break;              // mov.b R0,@(distance,GBR)
            case 0x1: Write16(GBR + low8 * 2, R[0]); break;         // mov.w R0,@(distance,GBR)
            case 0x2: Write32(GBR + low8 * 4, R[0]); break;         // mov.l R0,@(distance,GBR)
            case 0x4: R[0] = ReadSigned8(GBR + low8); break;        // mov.b @(distance,GBR),R0
            case 0x5: R[0] = ReadSigned16(GBR + low8 * 2); break;   // mov.w @(distance,GBR),R0
            case 0x6: R[0] = Read32(GBR + low8 * 4); break;         // mov.l @(distance,GBR),R0
            case 0x7:                                               // mova @(distance,PC),R0
                CheckNotInDelaySlot(at);
                R[0] = NearestLong(at) + low8 * 4;
                break;
            case 0x8: T = (R[0] & low8) == 0; break;                // tst #number,R0
            case 0x9: R[0] &= low8; break;                          // and #number,R0
            case 0xA: R[0] ^= low8; break;                          // xor #number,R0
            case 0xB: R[0] |= low8; break;                          // or #number,R0
            case 0xC: T = (_memory.Read8(place) & low8) == 0; break;    // tst.b #number,@(R0,GBR)
            case 0xD: Write8(place, _memory.Read8(place) & low8); break; // and.b #number,@(R0,GBR)
            case 0xE: Write8(place, _memory.Read8(place) ^ low8); break; // xor.b #number,@(R0,GBR)
            case 0xF: Write8(place, _memory.Read8(place) | low8); break; // or.b #number,@(R0,GBR)
            default: throw Unknown(instruction, at);                // 3: trapa
        }
    }

    private static bool IsNegative(uint value) => (int)value < 0;

    private static bool IsOdd(uint value) => (value & 1) != 0;

    // Whether any of the 4 bytes is the same in both.
    private static bool HasAByteTheSame(uint one, uint other)
    {
        for (int shift = 0; shift < 32; shift += 8)
        {
            if ((byte)(one >> shift) == (byte)(other >> shift))
            {
                return true;
            }
        }
        return false;
    }

    // T is the 1 that was borrowed for the bits below, and then the 1 borrowed from those above.
    private uint SubtractWithT(uint from, uint value)
    {
        long difference = (long)from - value - TAsNumber;
        T = difference < 0;
        return (uint)difference;
    }

    // T says that the signed result didn't fit in 4 bytes.
    private void KeepAndSeeIfItFits(int n, long result)
    {
        R[n] = (uint)result;
        T = result < int.MinValue || result > int.MaxValue;
    }

    private void SetMac(ulong value)
    {
        MACH = (uint)(value >> 32);
        MACL = (uint)value;
    }

    // One step of a division, which gives one bit of the answer in T. Q is the sign of what's left
    // so far, and M that of the number to divide by. The number is taken off while the two are the
    // same, and added back after it was taken off once too often.
    private void DivideOneBit(int n, int m)
    {
        bool isDividerNegative = (SR & MBit) != 0;
        bool wasNegative = (SR & QBit) != 0;
        bool topBit = IsNegative(R[n]);

        uint shifted = (R[n] << 1) | TAsNumber;
        bool wentRound; // past 0 when taking off, or past the top when adding
        if (wasNegative == isDividerNegative)
        {
            R[n] = shifted - R[m];
            wentRound = R[n] > shifted;
        }
        else
        {
            R[n] = shifted + R[m];
            wentRound = R[n] < shifted;
        }

        bool isNegative = topBit ^ wentRound ^ isDividerNegative;
        SetStatusBit(QBit, isNegative);
        T = isNegative == isDividerNegative;
    }

    // Multiplies two signed 4-byte numbers from memory and adds that to MACH and MACL. With S set,
    // the sum is kept within 48 bits.
    private void MultiplyAndAddLongs(int n, int m)
    {
        const long highest48 = 0x7FFFFFFFFFFF;
        int first = (int)Pop(n);
        int second = (int)Pop(m);
        long mac = (long)(((ulong)MACH << 32) | MACL);
        long product = (long)first * second;

        if ((SR & SBit) == 0)
        {
            SetMac((ulong)(mac + product));
            return;
        }
        long sumSoFar = (mac << 16) >> 16; // only the lowest 48 bits count, with their sign
        SetMac((ulong)Math.Clamp(sumSoFar + product, -highest48 - 1, highest48));
    }

    // The same for 2-byte numbers. With S set, the sum is kept within the 32 bits of MACL, and the
    // lowest bit of MACH says that it didn't fit.
    private void MultiplyAndAddWords(int n, int m)
    {
        int first = (short)_memory.Read16(R[n]);
        R[n] += 2;
        int second = (short)_memory.Read16(R[m]);
        R[m] += 2;
        long product = (long)first * second;

        if ((SR & SBit) == 0)
        {
            long mac = (long)(((ulong)MACH << 32) | MACL);
            SetMac((ulong)(mac + product));
            return;
        }
        long sum = (int)MACL + product;
        long kept = Math.Clamp(sum, int.MinValue, int.MaxValue);
        if (kept != sum)
        {
            MACH |= 1;
        }
        MACL = (uint)(int)kept;
    }
}
