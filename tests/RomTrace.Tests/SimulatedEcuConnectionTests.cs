using System.Diagnostics;
using RomTrace.Core;

namespace RomTrace.Tests;

public class SimulatedEcuConnectionTests
{
    // Made-up parameters at made-up addresses, named as the simulator expects.
    private static readonly Parameter EngineSpeed = new("T1", "Engine Speed", "rpm", 0x100, 2, false, null, "x/4", "0");
    private static readonly Parameter CoolantC = new("T2", "Coolant Temperature", "C", 0x102, 1, false, null, "x-40", "0");
    private static readonly Parameter CoolantF = new("T2", "Coolant Temperature", "F", 0x102, 1, false, null, "32+9*(x-40)/5", "0");
    private static readonly Parameter Boost = new("T3", "Manifold Relative Pressure", "psi", 0x103, 1, false, null, "(x-128)*0.145", "0.0");
    private static readonly Parameter Timing = new("T4", "Ignition Total Timing", "degrees", 0x104, 4, true, null, "x", "0.0");
    private static readonly Parameter Unknown = new("T5", "Test Something Else", "%", 0x108, 1, false, null, "x", "0");

    private static double ReadValue(SimulatedEcuConnection ecu, Parameter parameter)
    {
        byte[] raw = ecu.ReadAddresses(parameter.Addresses.ToList());
        return parameter.Convert(raw);
    }

    [Fact]
    public void DescribedValues_FollowTheDrive()
    {
        double seconds = 30;
        var ecu = new SimulatedEcuConnection(() => seconds);
        ecu.Describe([EngineSpeed, CoolantC, CoolantF, Boost, Timing, Unknown]);
        DriveState state = SimulatedDrive.AroundTown.At(seconds);

        Assert.Equal(state.EngineSpeed, ReadValue(ecu, EngineSpeed), tolerance: 0.25);   // one raw step is 0.25 rpm
        Assert.Equal(state.CoolantTemperature, ReadValue(ecu, CoolantC), tolerance: 0.5);
        Assert.Equal(state.CoolantTemperature * 9 / 5 + 32, ReadValue(ecu, CoolantF), tolerance: 1); // the same byte, in F
        Assert.Equal((state.ManifoldPressure - SimulatedDrive.Atmosphere) * 14.504, ReadValue(ecu, Boost), tolerance: 0.1);
        Assert.Equal(state.IgnitionTiming, ReadValue(ecu, Timing), tolerance: 0.001);
    }

    [Fact]
    public void ValuesItDoesNotKnow_StillMove()
    {
        double seconds = 0;
        var ecu = new SimulatedEcuConnection(() => seconds);
        ecu.Describe([EngineSpeed, Unknown]);

        double first = ReadValue(ecu, Unknown);
        seconds = 1;
        double second = ReadValue(ecu, Unknown);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void FastPolling_GivesTheSameValues()
    {
        double seconds = 25;
        var ecu = new SimulatedEcuConnection(() => seconds);
        ecu.Describe([EngineSpeed]);

        ecu.StartFastPolling(EngineSpeed.Addresses.ToList());
        double rpm = EngineSpeed.Convert(ecu.ReadNextFastPoll());

        Assert.Equal(SimulatedDrive.AroundTown.At(seconds).EngineSpeed, rpm, tolerance: 0.25);
    }

    [Fact]
    public void AFormulaThatGoesDown_StillGivesTheValue()
    {
        var falling = new Parameter("T7", "Engine Speed", "rpm", 0x120, 2, false, null, "10000-x/4", "0");
        var ecu = new SimulatedEcuConnection(() => 27);
        ecu.Describe([falling]);

        Assert.Equal(SimulatedDrive.AroundTown.At(27).EngineSpeed, ReadValue(ecu, falling), tolerance: 0.25);
    }

    [Fact]
    public void AValueBeyondWhatTheFormulaCanGive_IsTheNearestEnd()
    {
        // One byte of x/100 only reaches 2.55 rpm, far below any engine speed.
        var tooSmall = new Parameter("T8", "Engine Speed", "rpm", 0x130, 1, false, null, "x/100", "0");
        var ecu = new SimulatedEcuConnection(() => 27);
        ecu.Describe([tooSmall]);

        Assert.Equal(255, ecu.ReadAddresses([0x130])[0]);
    }

    [Fact]
    public void AFourByteWholeNumber_IsWrittenBigEndian()
    {
        var fourBytes = new Parameter("T9", "Engine Speed", "rpm", 0x140, 4, false, null, "x/1000", "0");
        var ecu = new SimulatedEcuConnection(() => 27);
        ecu.Describe([fourBytes]);

        Assert.Equal(SimulatedDrive.AroundTown.At(27).EngineSpeed, ReadValue(ecu, fourBytes), tolerance: 0.001);
    }

    [Fact]
    public void ASignedLittleEndianNumber_IsWrittenTheWayItsRead()
    {
        // The formula takes 5000 off the engine speed, so at idle the raw number is below zero.
        var signed = new Parameter("T13", "Engine Speed", "rpm", 0x170, 2, false, null, "x+5000", "0")
        {
            IsSigned = true,
            IsLittleEndian = true,
        };
        var ecu = new SimulatedEcuConnection(() => 0);
        ecu.Describe([signed]);

        Assert.Equal(SimulatedDrive.AroundTown.At(0).EngineSpeed, ReadValue(ecu, signed), tolerance: 1);
    }

    [Fact]
    public void AFloatShorterThanFourBytes_IsLeftToTheWave()
    {
        var shortFloat = new Parameter("T10", "Engine Speed", "rpm", 0x150, 2, true, null, "x", "0");
        var ecu = new SimulatedEcuConnection(() => 0);

        ecu.Describe([shortFloat]); // doesn't throw

        Assert.InRange(ecu.ReadAddresses([0x150])[0], 32, 96);
    }

    [Fact]
    public void ParametersThatOverlap_TheFirstOneKeepsAllItsBytes()
    {
        // Coolant takes 0x101, the second of engine speed's two bytes, so it's left out.
        var overlapping = new Parameter("T11", "Coolant Temperature", "C", 0x101, 1, false, null, "x-40", "0");
        var ecu = new SimulatedEcuConnection(() => 27);
        ecu.Describe([EngineSpeed, overlapping]);

        Assert.Equal(SimulatedDrive.AroundTown.At(27).EngineSpeed, ReadValue(ecu, EngineSpeed), tolerance: 0.25);
    }

    [Fact]
    public void ASwitch_IsLeftToTheWave()
    {
        var aSwitch = new Parameter("T12", "Engine Speed", "on/off", 0x160, 1, false, 3, "x", "0");
        var ecu = new SimulatedEcuConnection(() => 0);

        ecu.Describe([aSwitch]);

        Assert.InRange(ecu.ReadAddresses([0x160])[0], 32, 96);
    }

    [Fact]
    public void AFormulaUsingOtherValues_IsLeftToTheWave()
    {
        var calculated = new Parameter("T6", "Engine Speed", "rpm", 0x110, 1, false, null, "P8*2", "0");
        var ecu = new SimulatedEcuConnection(() => 0);

        ecu.Describe([calculated]); // doesn't throw

        Assert.InRange(ecu.ReadAddresses([0x110])[0], 32, 96);
    }

    [Fact]
    public void BytesPutInMemory_AreReadBack_InTheOrderAsked_AndOtherAddressesStayAsTheyWere()
    {
        var ecu = new SimulatedEcuConnection(() => 27);
        ecu.Describe([EngineSpeed]);
        byte[] before = ecu.ReadAddresses([0x1FF, 0x203, 0x100, 0x101]);

        ecu.PutInMemory(0x200, [0x00, 0xFF, 0x07]);

        Assert.Equal([0x07, 0x00, 0xFF], ecu.ReadAddresses([0x202, 0x200, 0x201]));
        Assert.Equal(before, ecu.ReadAddresses([0x1FF, 0x203, 0x100, 0x101])); // the ones either side, and engine speed
    }

    [Fact]
    public void BytesPutInMemoryAgain_ReplaceTheOldOnes_AndTheRestStay()
    {
        var ecu = new SimulatedEcuConnection(() => 0);
        ecu.PutInMemory(0x200, [1, 2, 3]);

        ecu.PutInMemory(0x201, [9]);

        Assert.Equal([1, 9, 3], ecu.ReadAddresses([0x200, 0x201, 0x202]));
    }

    [Fact]
    public void BytesPutInMemory_AreReadByFastPollingToo_AndComeBeforeADescribedParameter()
    {
        var ecu = new SimulatedEcuConnection(() => 27);
        ecu.Describe([EngineSpeed]);
        ecu.PutInMemory(EngineSpeed.Address, [0x12, 0x34]);

        ecu.StartFastPolling([0x100, 0x101]);

        Assert.Equal([0x12, 0x34], ecu.ReadNextFastPoll());
    }

    [Fact]
    public void ABlockWritten_ChangesOnlyAddressesWithMemory_AndIsReadBack()
    {
        var ecu = new SimulatedEcuConnection(() => 0);
        ecu.PutInMemory(0x200, [1, 2, 3]);
        byte before = ecu.ReadAddresses([0x203])[0]; // no memory there

        byte[] readBack = ecu.WriteBlock(0x201, [8, 9, 200]);

        Assert.Equal([8, 9, before], readBack);
        Assert.Equal([1, 8, 9, before], ecu.ReadAddresses([0x200, 0x201, 0x202, 0x203]));
    }

    [Fact]
    public void AWrite_TakesAboutAsLongAsTheRealThing()
    {
        var ecu = new SimulatedEcuConnection(() => 0);
        var stopwatch = Stopwatch.StartNew();

        ecu.WriteBlock(0x200, new byte[32]);

        // 79 bytes there and back, 2 ms each. Never less, though a busy computer can take longer.
        Assert.True(stopwatch.ElapsedMilliseconds >= 150, $"It took {stopwatch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void ABlockARealCableWouldRefuse_IsRefused()
    {
        var ecu = new SimulatedEcuConnection(() => 0);

        Assert.ThrowsAny<ArgumentException>(() => ecu.WriteBlock(0x200, []));
        Assert.ThrowsAny<ArgumentException>(() => ecu.WriteBlock(0x200, new byte[SsmPacket.MaxBytesPerWrite + 1]));
    }

    [Fact]
    public void TheOneThatRefusesEveryFifthWrite_KeepsTheOldBytesEachTime_AndAnswersWithThem()
    {
        var ecu = new SimulatedEcuConnection(() => 0, writes: SimulatedWrites.RefusesEveryFifth);
        ecu.PutInMemory(0x200, [0]);

        var answers = new List<byte>();
        for (byte value = 1; value <= 11; value++)
        {
            answers.Add(ecu.WriteBlock(0x200, [value])[0]);
        }

        Assert.Equal([1, 2, 3, 4, 4, 6, 7, 8, 9, 9, 11], answers);
        Assert.Equal([11], ecu.ReadAddresses([0x200]));
    }

    [Fact]
    public void TheOneThatStopsAnswering_AnswersNineWrites_ThenNothingAtAll()
    {
        var ecu = new SimulatedEcuConnection(() => 0, writes: SimulatedWrites.StopsAnsweringAtTheTenth);
        ecu.PutInMemory(0x200, [0]);
        for (byte value = 1; value <= 9; value++)
        {
            Assert.Equal([value], ecu.WriteBlock(0x200, [value]));
        }
        Assert.Equal([9], ecu.ReadAddresses([0x200]));

        Assert.Throws<TimeoutException>(() => ecu.WriteBlock(0x200, [10]));

        Assert.Throws<TimeoutException>(() => ecu.WriteBlock(0x200, [11]));
        Assert.Throws<TimeoutException>(() => ecu.ReadAddresses([0x200]));
        Assert.Throws<TimeoutException>(() => ecu.ReadEcuInfo());
        ecu.StartFastPolling([0x200]);
        Assert.Throws<TimeoutException>(() => ecu.ReadNextFastPoll());
        ecu.StopFastPolling(); // nothing to wait for, so this still works
    }
}
