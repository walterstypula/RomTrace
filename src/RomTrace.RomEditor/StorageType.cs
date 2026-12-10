using System.Buffers.Binary;

namespace RomTrace.RomEditor;

/// <summary>
/// How a number is stored in the ROM: how many bytes, whole number or float, signed or not,
/// and which byte comes first (big endian: the most significant byte first).
/// </summary>
public sealed class StorageType
{
    private StorageType(string name, int size, bool isFloat, bool isSigned, bool bigEndian)
    {
        Name = name;
        Size = size;
        IsFloat = isFloat;
        IsSigned = isSigned;
        BigEndian = bigEndian;
    }

    public string Name { get; }

    /// <summary>
    /// Bytes per number.
    /// </summary>
    public int Size { get; }

    public bool IsFloat { get; }

    public bool IsSigned { get; }

    public bool BigEndian { get; }

    /// <summary>
    /// The smallest and largest number this type can hold.
    /// </summary>
    public double Min
    {
        get
        {
            if (IsFloat)
            {
                return float.MinValue;
            }
            if (IsSigned)
            {
                return -Math.Pow(2, Size * 8 - 1); // e.g. -128 for int8
            }
            return 0;
        }
    }

    public double Max
    {
        get
        {
            if (IsFloat)
            {
                return float.MaxValue;
            }
            if (IsSigned)
            {
                return Math.Pow(2, Size * 8 - 1) - 1; // e.g. 127 for int8
            }
            return Math.Pow(2, Size * 8) - 1; // e.g. 255 for uint8
        }
    }

    /// <summary>
    /// The type a definition names, like storagetype="uint16" endian="little". With no storage
    /// type it's one unsigned byte, and with no endian it's big endian. A float is always big
    /// endian, whatever the definition says.
    /// </summary>
    public static StorageType Parse(string? storageType, string? endian)
    {
        bool bigEndian = endian?.Trim().ToLowerInvariant() switch
        {
            null or "" or "big" => true,
            "little" => false,
            _ => throw new FormatException($"endian=\"{ShortenedForMessage(endian)}\" should be big or little."),
        };

        string name = string.IsNullOrWhiteSpace(storageType) ? "uint8" : storageType.Trim().ToLowerInvariant();
        return name switch
        {
            "uint8" => new StorageType(name, 1, isFloat: false, isSigned: false, bigEndian),
            "int8" => new StorageType(name, 1, isFloat: false, isSigned: true, bigEndian),
            "uint16" => new StorageType(name, 2, isFloat: false, isSigned: false, bigEndian),
            "int16" => new StorageType(name, 2, isFloat: false, isSigned: true, bigEndian),
            "uint32" => new StorageType(name, 4, isFloat: false, isSigned: false, bigEndian),
            "int32" => new StorageType(name, 4, isFloat: false, isSigned: true, bigEndian),
            // Many definitions say endian="little" for floats that the ECU stores big endian, and
            // the editors these definitions were written for read every float as big endian. So
            // the floats' axes show their real values (like 800 to 7200 rpm) only when read that way.
            "float" => new StorageType(name, 4, isFloat: true, isSigned: true, bigEndian: true),
            _ => throw new FormatException($"storagetype=\"{ShortenedForMessage(storageType)}\" isn't a type RomTrace knows."),
        };
    }

    /// <summary>
    /// Text from a definition, cut to its first 40 characters with "..." after if it's longer.
    /// A definition can hold text of any length, and pages of it would hide what the message says.
    /// </summary>
    private static string ShortenedForMessage(string? text)
    {
        const int longest = 40;
        if (text is null || text.Length <= longest)
        {
            return text ?? "";
        }
        return text[..longest] + "...";
    }

    /// <summary>
    /// The number stored at <paramref name="address"/>.
    /// </summary>
    public double Read(byte[] bytes, int address)
    {
        ReadOnlySpan<byte> span = bytes.AsSpan(address, Size);

        // Each one is made a double straight away. Without that, C# would give the whole switch
        // the type float (because one of them is a float), and big whole numbers would lose digits.
        return (Name, BigEndian) switch
        {
            ("uint8", _) => (double)span[0],
            ("int8", _) => (double)(sbyte)span[0],
            ("uint16", true) => (double)BinaryPrimitives.ReadUInt16BigEndian(span),
            ("uint16", false) => (double)BinaryPrimitives.ReadUInt16LittleEndian(span),
            ("int16", true) => (double)BinaryPrimitives.ReadInt16BigEndian(span),
            ("int16", false) => (double)BinaryPrimitives.ReadInt16LittleEndian(span),
            ("uint32", true) => (double)BinaryPrimitives.ReadUInt32BigEndian(span),
            ("uint32", false) => (double)BinaryPrimitives.ReadUInt32LittleEndian(span),
            ("int32", true) => (double)BinaryPrimitives.ReadInt32BigEndian(span),
            ("int32", false) => (double)BinaryPrimitives.ReadInt32LittleEndian(span),
            // Floats are always read big endian: see Parse.
            ("float", _) => (double)BinaryPrimitives.ReadSingleBigEndian(span),
            _ => throw new InvalidOperationException($"{Name} isn't a type RomTrace knows."),
        };
    }

    /// <summary>
    /// The bytes that store <paramref name="number"/>. Call <see cref="Fit"/> first, so it's a
    /// number this type can hold.
    /// </summary>
    public byte[] ToBytes(double number)
    {
        var bytes = new byte[Size];
        Span<byte> span = bytes;
        switch (Name, BigEndian)
        {
            case ("uint8", _): span[0] = (byte)number; break;
            case ("int8", _): span[0] = (byte)(sbyte)number; break;
            case ("uint16", true): BinaryPrimitives.WriteUInt16BigEndian(span, (ushort)number); break;
            case ("uint16", false): BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)number); break;
            case ("int16", true): BinaryPrimitives.WriteInt16BigEndian(span, (short)number); break;
            case ("int16", false): BinaryPrimitives.WriteInt16LittleEndian(span, (short)number); break;
            case ("uint32", true): BinaryPrimitives.WriteUInt32BigEndian(span, (uint)number); break;
            case ("uint32", false): BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)number); break;
            case ("int32", true): BinaryPrimitives.WriteInt32BigEndian(span, (int)number); break;
            case ("int32", false): BinaryPrimitives.WriteInt32LittleEndian(span, (int)number); break;
            case ("float", _): BinaryPrimitives.WriteSingleBigEndian(span, (float)number); break; // always big endian: see Parse
            default: throw new InvalidOperationException($"{Name} isn't a type RomTrace knows.");
        }
        return bytes;
    }

    /// <summary>
    /// The nearest number this type can hold: rounded to a whole number for the whole-number
    /// types, and kept between <see cref="Min"/> and <see cref="Max"/>. <paramref name="clamped"/>
    /// says whether it was too big or too small.
    /// </summary>
    public double Fit(double number, out bool clamped)
    {
        if (!IsFloat)
        {
            number = Math.Round(number, MidpointRounding.AwayFromZero);
        }
        else
        {
            // A float holds fewer digits than a double. Round it the same way it'll be stored,
            // so the number read back is the one compared with what was there.
            number = (float)number;
        }

        clamped = number < Min || number > Max;
        return Math.Clamp(number, Min, Max);
    }
}
