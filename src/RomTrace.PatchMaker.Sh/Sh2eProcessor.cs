using System.Buffers.Binary;

namespace RomTrace.PatchMaker.Sh;

/// <summary>
/// The SH-2E, the processor of the 32-bit ECUs.
/// </summary>
/// <remarks>
/// A function there may change R0 to R7 without putting them back, so the routines use only those.
/// R15 is the stack. The way back to the caller is in a register (PR) that every call overwrites,
/// so a routine that calls something has to keep it on the stack.
/// </remarks>
public sealed class Sh2eProcessor : IPatchProcessor
{
    // The ECU's program has a description for each table. With one axis: the number of cells (2
    // bytes), 6 bytes that don't matter here, the cells' address, and 8 more. With two: across
    // (2 bytes), down (2 bytes), 8 that don't matter, the cells' address, and 12 more.
    private const int OneAxisLength = 20;
    private const int OneAxisCellsAt = 8;
    private const int TwoAxisLength = 28;
    private const int TwoAxisDownAt = 2;
    private const int TwoAxisCellsAt = 12;

    // The interrupt mask is the 4 bits F0 of the status register. Setting these three lets only
    // the most urgent interrupt (level 15) through, and can never let through more than before.
    private const byte AlmostNoInterrupts = 0xE0;

    // The marker's 16 bytes.
    private const int LongsInMarker = 4;

    public string Name => "SH-2E";

    // How much there is, and where in here it starts, isn't the same for each chip. From FFFFE000
    // up are the registers of the chip's own timers, outputs and so on.
    public uint RamStart => 0xFFFF0000;
    public uint RamEnd => 0xFFFFE000;

    public int StartUpRoutineLength => 0x50;

    public byte[] MakeStartUpRoutine(uint address, StartUpPlaces places)
    {
        var code = new ShCode(address);

        // First what the ECU would have called. It clears the RAM, and may change R0 to R7, so
        // everything below is loaded after it.
        code.PushWayBack();                                 // keep the way back, as the call overwrites it
        code.LoadNumber(to: 0, places.OldFunction);         // R0 = the ECU's own function
        code.Call(0);                                       // call it
        code.Nop();                                         // runs before the call, so it must do nothing

        code.LoadNumber(to: 1, places.TableCount);          // R1 = where the number of tables is
        code.ReadWord(address: 1, to: 1);                   // R1 = the number of tables
        code.ClearTopHalf(1);                               // it's never negative
        code.LoadNumber(to: 2, places.Tables);              // R2 = the first table in the list

        int nextTable = code.Here;
        code.ReadLongAndStep(address: 2, to: 3);            // R3 = where its cells are in the ROM
        code.ReadLongAndStep(address: 2, to: 4);            // R4 = where they go in RAM
        code.ReadLongAndStep(address: 2, to: 5);            // R5 = how many bytes
        code.AddNumber(2, 4);                               // step over the 4 bytes that aren't needed

        // One byte at a time: the cells can be at an odd address, and reading 2 or 4 bytes from
        // there stops the processor.
        int nextByte = code.Here;
        code.ReadByteAndStep(address: 3, to: 0);            // R0 = a byte of the ROM; on to the next
        code.WriteByte(from: 0, address: 4);                // put it in RAM
        code.AddNumber(4, 1);                               // on to the next in RAM
        code.CountDown(5);                                  // one byte less to go
        code.BranchBackUnlessZero(nextByte);

        code.CountDown(1);                                  // one table less to go
        code.BranchBackUnlessZero(nextTable);

        // The marker says that the copies are there, so it's last.
        code.LoadNumber(to: 1, places.MarkerInRom);         // R1 = the marker in the ROM
        code.LoadNumber(to: 2, places.MarkerInRam);         // R2 = where it goes in RAM
        code.SetTo(3, LongsInMarker);                       // R3 = how many times 4 bytes it is

        int nextLong = code.Here;
        code.ReadLongAndStep(address: 1, to: 0);            // R0 = 4 bytes of it; on to the next
        code.WriteLong(from: 0, address: 2);                // put them in RAM
        code.AddNumber(2, 4);                               // on to the next in RAM
        code.CountDown(3);                                  // 4 bytes less to go
        code.BranchBackUnlessZero(nextLong);

        code.PopWayBack();                                  // get the way back
        code.Return();                                      // go back to the ECU's start-up
        code.Nop();                                         // runs before that, so it must do nothing
        return code.ToBytes();
    }

    public string? WhyNotReplaceable(ExpectedBytes start)
    {
        if (start.Address % 2 != 0)
        {
            return $"is at {start.Address:X}, an odd address.";
        }
        int needed = MakeJump(start.Address, target: 0).Length;
        if (start.Holds.Length != needed)
        {
            return $"has {start.Holds.Length} bytes to replace, but a jump at {start.Address:X} takes {needed}.";
        }

        for (int i = 0; i < start.Holds.Length; i += 2)
        {
            ushort instruction = BinaryPrimitives.ReadUInt16BigEndian(start.Holds.AsSpan(i));
            if (!CanBeMoved(instruction))
            {
                return $"has the instruction {instruction:X4} (at {start.Address + i:X}) to replace, which can't be moved.";
            }
        }
        return null;
    }

    // Only instructions that do the same anywhere. The jump and the routine use R0 before they
    // run, so they can't use it, and the stack may only be used to put a register on it.
    private static bool CanBeMoved(ushort instruction)
    {
        int secondDigit = instruction >> 8 & 0xF;
        int thirdDigit = instruction >> 4 & 0xF;
        if ((instruction & 0xF000) == 0xE000) // mov #value,Rn
        {
            return secondDigit != 0 && secondDigit != 15;
        }
        if ((instruction & 0xFF0F) == 0x2F06) // mov.l Rm,@-R15
        {
            return thirdDigit != 0 && thirdDigit != 15;
        }
        return false;
    }

    public byte[] MakeJump(uint address, uint target)
    {
        var code = new ShCode(address);
        code.LoadNumber(to: 0, target);                     // R0 = where to go
        code.Jump(0);                                       // go there
        code.Nop();                                         // runs before the jump, so it must do nothing
        return code.ToBytes();
    }

    public byte[] MakeBlockWriteRoutine(uint address, ExpectedBytes replaced)
    {
        var code = new ShCode(address);
        code.PushWayBack();                                 // keep the way back, as the call overwrites it
        code.PushStatus();                                  // keep the interrupt mask there was
        code.CopyStatusTo(0);                               // R0 = the status register
        code.SetBitsInR0(AlmostNoInterrupts);               // raise the mask in it
        code.SetStatusFrom(0);                              // from here on almost nothing interrupts

        // What the function puts on the stack here, it takes off itself at its end. That leaves
        // the two above on top.
        code.AddAsTheyAre(replaced.Holds);                  // the instructions the jump replaced

        code.LoadNumber(to: 0, (uint)replaced.End);         // R0 = the rest of the function
        code.Call(0);                                       // run it, with its way back to here
        code.Nop();                                         // runs before the call, so it must do nothing

        // R0 now has the function's answer, so it isn't used any more.
        code.PopStatus();                                   // put back the interrupt mask there was
        code.PopWayBack();                                  // get the way back
        code.Return();                                      // go back to whoever called the function
        code.Nop();                                         // runs before that, so it must do nothing
        return code.ToBytes();
    }

    public int DescriptionLength(TablePointerKind kind) => kind switch
    {
        TablePointerKind.OneAxis => OneAxisLength,
        TablePointerKind.TwoAxis => TwoAxisLength,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public string? WhyNotItsDescription(byte[] description, TablePointerKind kind, PatchableTable table)
    {
        int first = BinaryPrimitives.ReadUInt16BigEndian(description);
        if (kind == TablePointerKind.OneAxis)
        {
            // Which way round a table with one axis is doesn't show in its description.
            bool isOneRow = table.Across == 1 || table.Down == 1;
            if (!isOneRow || first != table.Across * table.Down)
            {
                return $"is for {first} cells in one row.";
            }
        }
        else
        {
            int down = BinaryPrimitives.ReadUInt16BigEndian(description.AsSpan(TwoAxisDownAt));
            if (first != table.Across || down != table.Down)
            {
                return $"is for {first} cells across and {down} down.";
            }
        }

        uint cells = BinaryPrimitives.ReadUInt32BigEndian(description.AsSpan(CellsAt(kind)));
        return cells == table.Cells ? null : $"says the cells are at {cells:X}.";
    }

    public byte[] MoveCells(byte[] description, TablePointerKind kind, uint newCells)
    {
        byte[] moved = [.. description];
        BinaryPrimitives.WriteUInt32BigEndian(moved.AsSpan(CellsAt(kind)), newCells);
        return moved;
    }

    private static int CellsAt(TablePointerKind kind) =>
        kind == TablePointerKind.OneAxis ? OneAxisCellsAt : TwoAxisCellsAt;
}
