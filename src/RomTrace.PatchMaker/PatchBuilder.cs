using System.Buffers.Binary;
using RomTrace.PatchRecord;

namespace RomTrace.PatchMaker;

/// <summary>
/// Puts a patch in a copy of a ROM: first the new things in the free ROM, then the pointers to them.
/// </summary>
internal sealed class PatchBuilder
{
    private readonly byte[] _rom;
    private readonly PatchData _data;
    private readonly IPatchProcessor _processor;
    private readonly PatchRoom _romRoom;
    private readonly PatchRoom _ramRoom;
    private readonly List<ChangedPointer> _pointers = [];

    /// <param name="rom">a ROM without a patch, checked against the data. It isn't changed</param>
    public PatchBuilder(byte[] rom, PatchData data, IPatchProcessor processor)
    {
        _rom = [.. rom];
        _data = data;
        _processor = processor;
        _romRoom = new PatchRoom("ROM", data.FreeRom);
        _ramRoom = new PatchRoom("RAM", data.FreeRam);
    }

    /// <summary>
    /// The patched ROM. Only to be called once.
    /// </summary>
    /// <param name="tables">the tables to read from RAM, at least one</param>
    /// <param name="patchNumber">a random number, different for each patch</param>
    /// <exception cref="PatchRefusedException">it doesn't fit in the free ROM or RAM</exception>
    public byte[] Build(IReadOnlyList<PatchableTable> tables, uint patchNumber)
    {
        uint markerInRam = _ramRoom.Take(PatchMarker.Size);
        List<PatchedTable> inRam = PlaceInRam(tables);

        uint startUpAt = _romRoom.Take(_processor.StartUpRoutineLength);
        AddBlockWriteRoutine();
        uint markerInRom = _romRoom.Take(PatchMarker.Size);
        for (int i = 0; i < tables.Count; i++)
        {
            PointToRam(tables[i], inRam[i].RamAddress);
        }
        ChangePointer(_data.StartUpPointer.Address, startUpAt);

        var patch = new RomPatch(_data.RomId, patchNumber, _ramRoom.Used, _romRoom.Used, inRam, _pointers);
        // The ROM space has the record in it too. How long that is doesn't depend on the space.
        uint recordAt = _romRoom.Take(PatchRecordWriter.Write(patch).Length);
        patch = patch with { RomSpace = _romRoom.Used };

        var places = new StartUpPlaces(
            OldFunction: _data.StartUpPointer.Holds,
            TableCount: recordAt + PatchRecordWriter.TableCountAt,
            Tables: recordAt + PatchRecordWriter.TablesAt,
            MarkerInRom: markerInRom,
            MarkerInRam: markerInRam);
        byte[] startUp = _processor.MakeStartUpRoutine(startUpAt, places);
        if (startUp.Length > _processor.StartUpRoutineLength)
        {
            // It would be written over what comes after it.
            throw new PatchRefusedException("The patch's start-up routine is longer than the room kept for it, so nothing was changed.");
        }
        Put(startUpAt, startUp);
        Put(markerInRom, PatchMarker.AtKeyOn(patch).ToBytes());
        byte[] record = PatchRecordWriter.Write(patch);
        Put(recordAt, record);

        CheckItReadsBack(recordAt, record);
        return _rom;
    }

    private List<PatchedTable> PlaceInRam(IReadOnlyList<PatchableTable> tables)
    {
        var placed = new List<PatchedTable>();
        foreach (PatchableTable table in tables)
        {
            placed.Add(new PatchedTable(table.Cells, _ramRoom.Take(table.Length), table.Length, table.ValueSize));
        }
        return placed;
    }

    private void AddBlockWriteRoutine()
    {
        // Its length doesn't depend on where it goes.
        int length = _processor.MakeBlockWriteRoutine(0, _data.BlockWrite).Length;
        uint at = _romRoom.Take(length);
        Put(at, _processor.MakeBlockWriteRoutine(at, _data.BlockWrite));

        // The jump is recorded as if it were pointers, in whole groups of 4 bytes, so that taking
        // the patch out puts it back like everything else.
        uint start = _data.BlockWrite.Address / 4 * 4;
        long end = _data.BlockWrite.End;
        byte[] changed = _rom.AsSpan((int)start, (int)(end - start)).ToArray();
        _processor.MakeJump(_data.BlockWrite.Address, at).CopyTo(changed, (int)(_data.BlockWrite.Address - start));
        for (int i = 0; i < changed.Length; i += 4)
        {
            ChangePointer(start + (uint)i, BinaryPrimitives.ReadUInt32BigEndian(changed.AsSpan(i)));
        }
    }

    private void PointToRam(PatchableTable table, uint ramAddress)
    {
        foreach (TablePointer pointer in table.Pointers)
        {
            if (pointer.Kind == TablePointerKind.Value)
            {
                ChangePointer(pointer.Address, ramAddress);
                continue;
            }

            // The ECU's own description stays as it is: other code may use it too.
            byte[] description = _rom.AsSpan((int)pointer.Holds, _processor.DescriptionLength(pointer.Kind)).ToArray();
            uint copyAt = _romRoom.Take(description.Length);
            Put(copyAt, _processor.MoveCells(description, pointer.Kind, ramAddress));
            ChangePointer(pointer.Address, copyAt);
        }
    }

    private void ChangePointer(uint address, uint now)
    {
        Span<byte> pointer = _rom.AsSpan((int)address, 4);
        _pointers.Add(new ChangedPointer(address, Before: BinaryPrimitives.ReadUInt32BigEndian(pointer), Now: now));
        BinaryPrimitives.WriteUInt32BigEndian(pointer, now);
    }

    private void Put(uint address, byte[] bytes) => bytes.CopyTo(_rom, (int)address);

    // Reading the record checks every address in it against the ROM. This is the last thing
    // before the patch gets to the user.
    private void CheckItReadsBack(uint recordAt, byte[] record)
    {
        FoundPatchRecord found = PatchRecordFinder.Find(_rom);
        if (found.Patch is null || found.Address != recordAt || !PatchRecordWriter.Write(found.Patch).SequenceEqual(record))
        {
            throw new PatchRefusedException($"The patch that was made can't be read back, so nothing was changed. {found.Problem}".TrimEnd());
        }
    }
}
