using System.Buffers.Binary;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// The ROM's bytes, and the few ways they're looked through. Numbers have their highest byte first.
/// </summary>
public sealed class Rom(byte[] bytes)
{
    // lds.l @R15+,PR: how nearly every function that calls another one gets its return address
    // back. Data almost never has these two bytes by chance.
    private const ushort RestoresReturnAddress = 0x4F26;

    // Code this close after one function's end is taken to be the next function.
    private const int AfterAFunction = 0x1000;

    // Before the first function there can be table values, so less counts there.
    private const int BeforeAFunction = 0x400;

    public byte[] Bytes => bytes;

    public uint Read4Bytes(int address) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(address));

    /// <summary>
    /// Every place that holds this address. The processor can only read 4 bytes from a multiple of
    /// 4, so there's no need to look anywhere else.
    /// </summary>
    public List<int> PlacesHolding(uint wanted)
    {
        var places = new List<int>();
        for (int at = 0; at + 4 <= bytes.Length; at += 4)
        {
            if (Read4Bytes(at) == wanted)
            {
                places.Add(at);
            }
        }
        return places;
    }

    /// <summary>
    /// The RAM addresses the program keeps in only 2 bytes. The processor fills in the rest with
    /// the highest bit, so 9000 becomes FFFF9000.
    /// </summary>
    /// <remarks>
    /// Other numbers can look like the instruction that does this. So it only counts near a
    /// function, and not where it's part of a number the program loads itself. A few that aren't
    /// real can still be among them.
    /// </remarks>
    public List<uint> AddressesKeptIn2Bytes()
    {
        var addresses = new List<uint>();
        bool[] isCode = FindCode();
        bool[] isNumber = FindNumbersOf4Bytes(isCode);
        for (int at = 0; at + 2 <= bytes.Length; at += 2)
        {
            // The instruction is 9ndd: the number is dd times 2 bytes on from the one after the next.
            bool loads2Bytes = bytes[at] >> 4 == 9;
            int numberAt = at + 4 + bytes[at + 1] * 2;
            if (!loads2Bytes || !isCode[at] || isNumber[at] || numberAt + 2 > bytes.Length)
            {
                continue;
            }
            short number = BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(numberAt));
            if (number < 0)
            {
                addresses.Add((uint)number);
            }
        }
        return addresses;
    }

    // Which bytes are near enough to a function to be instructions.
    private bool[] FindCode()
    {
        var isCode = new bool[bytes.Length];
        for (int at = 0; at + 2 <= bytes.Length; at += 2)
        {
            if (BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at)) == RestoresReturnAddress)
            {
                int start = Math.Max(0, at - BeforeAFunction);
                int end = Math.Min(bytes.Length, at + AfterAFunction);
                isCode.AsSpan(start, end - start).Fill(true);
            }
        }
        return isCode;
    }

    // Which bytes are part of a 4-byte number an instruction loads. Those are kept between the
    // functions, and half of one can look like an instruction.
    private bool[] FindNumbersOf4Bytes(bool[] isCode)
    {
        var isNumber = new bool[bytes.Length];
        for (int at = 0; at + 2 <= bytes.Length; at += 2)
        {
            // The instruction is Dndd: the number is dd times 4 bytes on, at a multiple of 4.
            bool loads4Bytes = bytes[at] >> 4 == 0xD;
            int numberAt = at / 4 * 4 + 4 + bytes[at + 1] * 4;
            // A number comes after the instruction that loads it, so it's already marked here. Half
            // of one can look like this instruction too.
            if (loads4Bytes && isCode[at] && !isNumber[at] && numberAt + 4 <= bytes.Length)
            {
                isNumber.AsSpan(numberAt, 4).Fill(true);
            }
        }
        return isNumber;
    }
}
