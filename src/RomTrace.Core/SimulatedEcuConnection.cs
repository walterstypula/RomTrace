using System.Buffers.Binary;
using System.Diagnostics;

namespace RomTrace.Core;

/// <summary>
/// A pretend ECU, so you can run and debug the app without a car.
/// </summary>
/// <remarks>
/// Once it's told which parameter is at which address (<see cref="Describe"/>), the values it
/// knows, like engine speed, boost and coolant temperature, follow a pretend drive. Every other
/// address gives a slow wave, so its number still moves on screen.
///
/// It can be given memory too (<see cref="PutInMemory"/>): those addresses give back the bytes
/// put there, and take the blocks written to them. An address with no memory doesn't take a write.
/// </remarks>
public sealed class SimulatedEcuConnection : IEcuConnection
{
    // Which blocks go wrong, counted from 1, for the ECUs that don't take them all.
    private const int RefusedEvery = 5;
    private const int FirstUnanswered = 10;

    // How long a real cable waits for an ECU that doesn't answer.
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(1);

    private readonly SimulatedDrive _drive;
    private readonly SimulatedWrites _writes;
    private readonly Func<double> _secondsSinceStart;
    private int[]? _fastPollAddresses; // null unless fast polling
    private int _blocksWritten;        // every block asked for, taken or not
    private bool _silent;              // it has stopped answering, for good

    // The parameter each address belongs to, for the parameters the drive has a value for.
    // Replaced as a whole by Describe, before reading starts, so the reading thread never sees
    // it half filled.
    private Dictionary<int, Parameter> _parameterAt = [];

    // The bytes put in memory, by address. Filled on one thread while another may be reading, so
    // it's only used under its lock.
    private readonly Dictionary<int, byte> _memory = [];
    private readonly object _memoryLock = new();

    /// <param name="drive">the pretend drive to follow; the one around town if none is given</param>
    /// <param name="writes">what it does with the blocks written to its memory</param>
    public SimulatedEcuConnection(SimulatedDrive? drive = null, SimulatedWrites writes = SimulatedWrites.TakesAll)
    {
        _drive = drive ?? SimulatedDrive.AroundTown;
        _writes = writes;
        Stopwatch clock = Stopwatch.StartNew();
        _secondsSinceStart = () => clock.Elapsed.TotalSeconds;
    }

    /// <summary>
    /// For tests: a pretend ECU whose time is whatever <paramref name="secondsSinceStart"/> says,
    /// so a test can look at any moment of the drive.
    /// </summary>
    public SimulatedEcuConnection(Func<double> secondsSinceStart, SimulatedDrive? drive = null, SimulatedWrites writes = SimulatedWrites.TakesAll)
    {
        _drive = drive ?? SimulatedDrive.AroundTown;
        _writes = writes;
        _secondsSinceStart = secondsSinceStart;
    }

    public EcuInfo ReadEcuInfo()
    {
        ThrowIfSilent();
        // A real SSM ID and ROM ID (2F12785206 has extended parameters in logger.json), then every "supported" bit set.
        byte[] data = [0xA2, 0x10, 0x11, 0x2F, 0x12, 0x78, 0x52, 0x06, .. Enumerable.Repeat((byte)0xFF, 48)];
        return EcuInfo.FromInitResponse(data);
    }

    /// <summary>
    /// Says which parameter is at which address, so the ones the pretend drive knows give
    /// believable values. Call it after connecting, before reading.
    /// </summary>
    public void Describe(IEnumerable<Parameter> parameters)
    {
        var parameterAt = new Dictionary<int, Parameter>();
        DriveState anyMoment = _drive.At(0);
        foreach (Parameter parameter in parameters)
        {
            // A switch is one bit of a byte other switches share, so it's left to the wave.
            if (parameter.Bit is not null)
            {
                continue;
            }
            if (SimulatedValues.ValueFor(parameter.Name, parameter.Units, anyMoment) is null || !CanWorkOut(parameter))
            {
                continue;
            }
            // Two parameters can share bytes (one in C and one in F): the first one counts, for
            // all its bytes. Mixing bytes from two of them would make nonsense of both.
            if (parameter.Addresses.Any(parameterAt.ContainsKey))
            {
                continue;
            }
            foreach (int address in parameter.Addresses)
            {
                parameterAt.Add(address, parameter);
            }
        }
        _parameterAt = parameterAt;
    }

    /// <summary>
    /// Puts bytes in the pretend ECU's memory, the first at <paramref name="address"/> and the
    /// rest after it. From then on those addresses give these bytes, even where a parameter was
    /// described. Putting bytes there again replaces them. It can be called at any time, from any
    /// thread: one read gets all of the new bytes it asks for, or none.
    /// </summary>
    public void PutInMemory(int address, IReadOnlyList<byte> bytes)
    {
        lock (_memoryLock)
        {
            for (int i = 0; i < bytes.Count; i++)
            {
                _memory[address + i] = bytes[i];
            }
        }
    }

    public byte[] ReadAddresses(IReadOnlyList<int> addresses)
    {
        ThrowIfSilent();
        // Be about as slow as the real thing: at 4800 baud each byte takes ~2 ms, and a
        // request plus its response is about 13 bytes plus 4 per address.
        Thread.Sleep(2 * (13 + 4 * addresses.Count));
        return MakeValues(addresses);
    }

    public byte[] WriteBlock(int address, byte[] bytes)
    {
        // Not sent anywhere: this refuses the blocks a real cable would.
        SsmPacket.CreateWriteBlockRequest(address, bytes);

        _blocksWritten++;
        if (_writes == SimulatedWrites.StopsAnsweringAtTheTenth && _blocksWritten == FirstUnanswered)
        {
            _silent = true;
        }
        ThrowIfSilent();

        // About as slow as the real thing: the block goes out and comes back again, with about
        // 15 bytes around it, ~2 ms each.
        Thread.Sleep(2 * (15 + 2 * bytes.Length));

        bool refused = _writes == SimulatedWrites.RefusesEveryFifth && _blocksWritten % RefusedEvery == 0;
        if (!refused)
        {
            ChangeMemory(address, bytes);
        }
        return MakeValues(Enumerable.Range(address, bytes.Length).ToArray());
    }

    public void StartFastPolling(IReadOnlyList<int> addresses)
    {
        _fastPollAddresses = addresses.ToArray();
    }

    public byte[] ReadNextFastPoll()
    {
        int[] addresses = _fastPollAddresses ?? throw new InvalidOperationException("Call StartFastPolling first.");
        ThrowIfSilent();

        // Only the ECU's answer travels now: about 6 bytes plus 1 per address, ~2 ms each.
        Thread.Sleep(2 * (6 + addresses.Length));
        return MakeValues(addresses);
    }

    public void StopFastPolling()
    {
        _fastPollAddresses = null;
    }

    public void Dispose()
    {
    }

    private void ThrowIfSilent()
    {
        if (_silent)
        {
            Thread.Sleep(AnswerTimeout);
            throw new TimeoutException("The simulator has stopped answering. Connect again to start it afresh.");
        }
    }

    // Only where there's memory: the other addresses stay as they are.
    private void ChangeMemory(int address, byte[] bytes)
    {
        lock (_memoryLock)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (_memory.ContainsKey(address + i))
                {
                    _memory[address + i] = bytes[i];
                }
            }
        }
    }

    private byte[] MakeValues(IReadOnlyList<int> addresses)
    {
        double seconds = _secondsSinceStart();
        DriveState state = _drive.At(seconds);
        Dictionary<int, Parameter> parameterAt = _parameterAt;

        // Each parameter's bytes, worked out once even when it has several addresses.
        var bytesOf = new Dictionary<Parameter, byte[]>();
        var values = new byte[addresses.Count];
        for (int i = 0; i < values.Length; i++)
        {
            int address = addresses[i];
            if (parameterAt.TryGetValue(address, out Parameter? parameter))
            {
                if (!bytesOf.TryGetValue(parameter, out byte[]? bytes))
                {
                    // Describe only kept the parameters the drive has a value for, so there is one.
                    double value = SimulatedValues.ValueFor(parameter.Name, parameter.Units, state)!.Value;
                    bytes = RawBytesFor(parameter, value);
                    bytesOf[parameter] = bytes;
                }
                values[i] = bytes[address - parameter.Address];
            }
            else
            {
                // A slow wave between 32 and 96, different for each address, so the numbers move
                // on screen.
                values[i] = (byte)(64 + 32 * Math.Sin(seconds + address));
            }
        }

        UseBytesInMemory(addresses, values);
        return values;
    }

    // Replaces the value of each address that has a byte in memory with that byte.
    private void UseBytesInMemory(IReadOnlyList<int> addresses, byte[] values)
    {
        lock (_memoryLock)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (_memory.TryGetValue(addresses[i], out byte inMemory))
                {
                    values[i] = inMemory;
                }
            }
        }
    }

    // Whether the parameter's formula can be worked out from a raw number alone. One that uses
    // other parameters' values, say, can't.
    private static bool CanWorkOut(Parameter parameter)
    {
        if (parameter.Length is not (1 or 2 or 4))
        {
            return false;
        }
        // A float is always 4 bytes: one said to be shorter can't be written.
        if (parameter.IsFloat && parameter.Length != 4)
        {
            return false;
        }
        try
        {
            ExpressionEvaluator.Evaluate(parameter.Expression, 0);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // The bytes the ECU would send for this value: the raw number whose formula gives it, found
    // by halving the range again and again. (The formulas only say how to go from raw to value,
    // not back.) This works because a formula like "x/4" or "(x-40)*9/5+32" only ever goes up,
    // or only ever goes down, as the raw number grows.
    private static byte[] RawBytesFor(Parameter parameter, double value)
    {
        var bytes = new byte[parameter.Length];
        if (parameter.IsFloat)
        {
            // A float could be anything, but no car value is anywhere near 100,000 either way.
            float raw = (float)FindRaw(parameter.Expression, value, -100_000, 100_000, wholeNumbers: false);
            BinaryPrimitives.WriteSingleBigEndian(bytes, raw);
        }
        else
        {
            // Half of a signed number's range is below zero.
            double howMany = Math.Pow(256, parameter.Length);
            double smallest = parameter.IsSigned ? -howMany / 2 : 0;
            double largest = smallest + howMany - 1;
            long whole = (long)FindRaw(parameter.Expression, value, smallest, largest, wholeNumbers: true);
            for (int i = parameter.Length - 1; i >= 0; i--)
            {
                bytes[i] = (byte)(whole & 0xFF); // big-endian: the last byte is the lowest
                whole >>= 8;
            }
        }

        if (parameter.IsLittleEndian)
        {
            Array.Reverse(bytes);
        }
        return bytes;
    }

    // The raw number between low and high whose formula comes closest to the value. A value
    // beyond what the formula can give comes out as the nearest end.
    private static double FindRaw(string expression, double value, double low, double high, bool wholeNumbers)
    {
        bool goesUp = ExpressionEvaluator.Evaluate(expression, high) >= ExpressionEvaluator.Evaluate(expression, low);

        // Stop when low and high are next to each other (whole numbers), or as good as the same.
        double closeEnough = wholeNumbers ? 1 : 1e-6;
        // Each step halves the range. A 4-byte number needs 32 halvings, and the floats' range
        // about 40, so 64 steps is always enough; the limit only guards against a loop forever.
        for (int step = 0; step < 64; step++)
        {
            if (high - low <= closeEnough)
            {
                break;
            }
            double middle = wholeNumbers ? Math.Floor((low + high) / 2) : (low + high) / 2;
            double atMiddle = ExpressionEvaluator.Evaluate(expression, middle);

            // Keep the half the value is in: above the middle if the formula goes up and the
            // middle gives too little, or if it goes down and the middle gives too much.
            bool valueIsAboveMiddle;
            if (goesUp)
            {
                valueIsAboveMiddle = atMiddle < value;
            }
            else
            {
                valueIsAboveMiddle = atMiddle > value;
            }

            if (valueIsAboveMiddle)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        // For whole numbers, low and high are next to each other: take the closer one.
        double lowError = Math.Abs(ExpressionEvaluator.Evaluate(expression, low) - value);
        double highError = Math.Abs(ExpressionEvaluator.Evaluate(expression, high) - value);
        return lowError <= highError ? low : high;
    }
}
