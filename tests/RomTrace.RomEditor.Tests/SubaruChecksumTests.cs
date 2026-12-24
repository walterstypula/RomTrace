using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

public class SubaruChecksumTests
{
    // A tiny 64-byte ROM with a checksum table of two entries at 0x20.
    private static readonly TableDefinition Table = new()
    {
        Name = "Checksum Fix",
        Category = "Checksum Fix",
        Kind = TableKind.Switch,
        SwitchAddress = 0x20,
        SwitchSize = 24,
    };

    private static byte[] TinyRom(uint secondStart = 0x10, uint secondEnd = 0x18)
    {
        var bytes = new byte[64];
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x00), 0x00000001);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x04), 0x00000002);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x10), 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x14), 0x00000003);

        // Entry 1 covers 0x00 to 0x08, entry 2 the range given.
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x20), 0x00);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x24), 0x08);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x2C), secondStart);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x30), secondEnd);
        return bytes;
    }

    private static uint Stored(byte[] bytes, int entry) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(0x20 + entry * 12 + 8));

    [Fact]
    public void Fix_WorksOutEachStoredNumber()
    {
        byte[] bytes = TinyRom();

        SubaruChecksum.Fix(bytes, Table);

        // 1 + 2 = 3, and 0x5AA5A55A - 3 = 0x5AA5A557.
        Assert.Equal(0x5AA5A557u, Stored(bytes, 0));
        // 0xFFFFFFFF + 3 wraps round to 2, and 0x5AA5A55A - 2 = 0x5AA5A558.
        Assert.Equal(0x5AA5A558u, Stored(bytes, 1));
        Assert.Equal(ChecksumStatus.Good, SubaruChecksum.Check(bytes, [Table]).Status);
    }

    [Fact]
    public void Check_FindsTheWrongEntry()
    {
        byte[] bytes = TinyRom();
        SubaruChecksum.Fix(bytes, Table);
        bytes[0x14] = 9; // inside entry 2's range

        ChecksumReport report = SubaruChecksum.Check(bytes, [Table]);

        Assert.Equal(new ChecksumReport(ChecksumStatus.Wrong, "Checksum 2 in \"Checksum Fix\" is wrong."), report);
    }

    [Fact]
    public void AnEntryFromZeroToZero_CoversNothing()
    {
        byte[] bytes = TinyRom(secondStart: 0, secondEnd: 0);

        SubaruChecksum.Fix(bytes, Table);

        Assert.Equal(0x5AA5A55Au, Stored(bytes, 1));
        Assert.Equal(ChecksumStatus.Good, SubaruChecksum.Check(bytes, [Table]).Status);
    }

    [Fact]
    public void AFirstEntryFromZeroToZero_MeansTheChecksumsAreOff()
    {
        var bytes = new byte[64];
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x28), 0x5AA5A55A);

        Assert.Equal(ChecksumStatus.Off, SubaruChecksum.Check(bytes, [Table]).Status);
    }

    [Fact]
    public void Fix_LeavesTurnedOffChecksumsAlone()
    {
        // The first entry turns them off. The second covers a range, but mustn't be rewritten.
        byte[] bytes = TinyRom(secondStart: 0x10, secondEnd: 0x18);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x24), 0x00);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x28), 0x5AA5A55A);
        byte[] before = (byte[])bytes.Clone();

        SubaruChecksum.Fix(bytes, Table);

        Assert.Equal(before, bytes);
        Assert.Equal(ChecksumStatus.Off, SubaruChecksum.Check(bytes, [Table]).Status);
    }

    [Fact]
    public void Check_WithoutAChecksumTable_SaysSo()
    {
        Assert.Equal(ChecksumStatus.NoTable, SubaruChecksum.Check(new byte[64], []).Status);
    }

    [Fact]
    public void Check_ATableTooSmallForOneEntry_IsNoTable()
    {
        TableDefinition tooSmall = Table with { SwitchSize = 11 };

        Assert.Equal(ChecksumStatus.NoTable, SubaruChecksum.Check(TinyRom(), [tooSmall]).Status);
    }

    [Fact]
    public void Check_ATableTooSmallForOneEntry_DoesntHideTheOthers()
    {
        TableDefinition tooSmall = Table with { SwitchSize = 11 };
        byte[] bytes = TinyRom();

        Assert.Equal(ChecksumStatus.Wrong, SubaruChecksum.Check(bytes, [tooSmall, Table]).Status);
        SubaruChecksum.Fix(bytes, Table);
        Assert.Equal(ChecksumStatus.Good, SubaruChecksum.Check(bytes, [tooSmall, Table]).Status);
    }

    [Fact]
    public void ARangeOutsideTheRom_IsWrong_AndCantBeFixed()
    {
        byte[] bytes = TinyRom(secondStart: 0x10, secondEnd: 0x100);

        Assert.Equal(ChecksumStatus.Wrong, SubaruChecksum.Check(bytes, [Table]).Status);
        var ex = Assert.Throws<InvalidDataException>(() => SubaruChecksum.Fix(bytes, Table));
        Assert.Contains("Checksum 2", ex.Message);
    }
}
