namespace RomTrace.PatchMaker;

/// <summary>
/// Makes random bytes to fill the ECU's RAM with before a function is run.
/// </summary>
internal static class JunkRam
{
    /// <summary>
    /// Any byte can be anything.
    /// </summary>
    public static byte[] Make(int length, int seed) => MakeFrom(new Random(seed), length);

    /// <summary>
    /// The same in a quarter of them. In the others, all the bytes or those of a random part are
    /// small numbers. The ECU keeps counts, lengths and states in its RAM, and with large numbers
    /// in those most functions go wrong at once, so nothing would be learned from them.
    /// </summary>
    public static byte[] MakeWithSmallNumbers(int length, int seed)
    {
        var random = new Random(seed);
        byte[] ram = MakeFrom(random, length);
        if (random.Next(4) == 0)
        {
            return ram;
        }

        int start = 0;
        int end = length;
        if (random.Next(2) == 0)
        {
            start = random.Next(length);
            end = random.Next(start, length + 1);
        }
        byte highest = random.Next(2) == 0 ? (byte)15 : (byte)3;
        for (int i = start; i < end; i++)
        {
            ram[i] &= highest;
        }
        return ram;
    }

    private static byte[] MakeFrom(Random random, int length)
    {
        var ram = new byte[length];
        random.NextBytes(ram);
        return ram;
    }
}
