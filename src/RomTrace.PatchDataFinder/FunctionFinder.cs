using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// Finds the two functions of the ECU's program that a patch changes, by the instructions they
/// start with.
/// </summary>
/// <remarks>
/// With no match, or more than one, the answer is null: a wrong guess could stop the engine.
/// </remarks>
public static class FunctionFinder
{
    // Hex bytes, where .. is any byte. Each clears a register, keeps the ones it's going to use on
    // the stack, and so on.
    private const string StartUpStart = "2FE6 EE00 D3.. 2FD6 2FC6 2FB6 4F22";
    private static readonly string[] BlockWriteStarts =
    [
        "E300 2FE6 2FD6 2FC6 2FB6 2FA6 EB03",
        "2FE6 E300 2FD6 2FC6 2FB6 EB03",        // the oldest 32-bit ECUs
    ];

    /// <summary>
    /// The one place that points to the function that clears the RAM at start-up.
    /// </summary>
    public static ExpectedPointer? FindStartUpPointer(Rom rom)
    {
        List<int> functions = PlacesOf(rom, StartUpStart);
        if (functions.Count != 1)
        {
            return null;
        }
        List<int> pointers = rom.PlacesHolding((uint)functions[0]);
        return pointers.Count == 1 ? new ExpectedPointer((uint)pointers[0], (uint)functions[0]) : null;
    }

    /// <summary>
    /// The function that writes a block to RAM over SSM, and the bytes a jump would replace.
    /// </summary>
    public static ExpectedBytes? FindBlockWrite(Rom rom)
    {
        List<int> functions = BlockWriteStarts.SelectMany(start => PlacesOf(rom, start)).ToList();
        if (functions.Count != 1)
        {
            return null;
        }

        var processor = new Sh2eProcessor();
        int length = processor.MakeJump((uint)functions[0], target: 0).Length;
        var found = new ExpectedBytes((uint)functions[0], rom.Bytes.AsSpan(functions[0], length).ToArray());
        return processor.WhyNotReplaceable(found) is null ? found : null;
    }

    private static List<int> PlacesOf(Rom rom, string pattern)
    {
        byte?[] wanted = ReadPattern(pattern);
        var places = new List<int>();

        // An instruction is 2 bytes, and always at an even address.
        for (int at = 0; at + wanted.Length <= rom.Bytes.Length; at += 2)
        {
            if (Matches(rom.Bytes, at, wanted))
            {
                places.Add(at);
            }
        }
        return places;
    }

    private static bool Matches(byte[] bytes, int at, byte?[] wanted)
    {
        for (int i = 0; i < wanted.Length; i++)
        {
            if (wanted[i] is not null && wanted[i] != bytes[at + i])
            {
                return false;
            }
        }
        return true;
    }

    private static byte?[] ReadPattern(string pattern)
    {
        string digits = pattern.Replace(" ", "");
        var bytes = new byte?[digits.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
        {
            string two = digits.Substring(i * 2, 2);
            bytes[i] = two == ".." ? null : Convert.ToByte(two, 16);
        }
        return bytes;
    }
}
