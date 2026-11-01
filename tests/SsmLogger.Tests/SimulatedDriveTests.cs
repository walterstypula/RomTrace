using SsmLogger.Core;

namespace SsmLogger.Tests;

public class SimulatedDriveTests
{
    // Every tenth of a second through one whole drive.
    private static IEnumerable<DriveState> WholeDrive()
    {
        for (double seconds = 0; seconds < SimulatedDrive.AroundTown.CycleSeconds; seconds += 0.1)
        {
            yield return SimulatedDrive.AroundTown.At(seconds);
        }
    }

    [Fact]
    public void StartsAtIdle()
    {
        DriveState start = SimulatedDrive.AroundTown.At(1);

        Assert.InRange(start.EngineSpeed, 750, 850);
        Assert.Equal(0, start.Throttle);
        Assert.Equal(0, start.VehicleSpeed);
        Assert.InRange(start.ManifoldPressure, 0.2, 0.5); // vacuum
    }

    [Fact]
    public void StaysWithinWhatAnEngineDoes()
    {
        foreach (DriveState state in WholeDrive())
        {
            Assert.InRange(state.EngineSpeed, 700, 6600);
            Assert.InRange(state.Throttle, 0, 100);
            Assert.InRange(state.VehicleSpeed, 0, 140);
            Assert.InRange(state.ManifoldPressure, 0.2, 2.0);
            Assert.InRange(state.AirFuelRatio, 10.5, 20);
            Assert.InRange(state.InjectorDuty, 0, 100);
        }
    }

    [Fact]
    public void AFullThrottlePullMakesBoostAndRunsRich()
    {
        DriveState pull = WholeDrive().First(state => state.Throttle == 100 && state.EngineSpeed > 5000);

        Assert.InRange(pull.ManifoldPressure, 1.6, 2.0);
        Assert.InRange(pull.AirFuelRatio, 10.5, 12);
        Assert.Equal(3, pull.Gear);
    }

    [Fact]
    public void KnocksALittleOnTheFullThrottlePull()
    {
        Assert.Contains(WholeDrive(), state => state.KnockCorrection < 0);
        Assert.All(WholeDrive().Where(state => state.Throttle < 80), state => Assert.Equal(0, state.KnockCorrection));
    }

    [Fact]
    public void CuttingTheFuelWhenCoastingInGear()
    {
        DriveState coasting = SimulatedDrive.AroundTown.At(50); // coasting down in fifth

        Assert.Equal(0, coasting.Throttle);
        Assert.Equal(5, coasting.Gear);
        Assert.Equal(20, coasting.AirFuelRatio);
        Assert.Equal(0, coasting.InjectorDuty);
    }

    [Fact]
    public void GoesRoundAgain_EachTimeALittleDifferent()
    {
        // 27 seconds in is the full-throttle pull. The throttle, gear and rpm are the same each
        // time round; the boost is a little different.
        DriveState first = SimulatedDrive.AroundTown.At(27);
        DriveState second = SimulatedDrive.AroundTown.At(27 + SimulatedDrive.AroundTown.CycleSeconds);

        Assert.Equal(first.Throttle, second.Throttle, precision: 6);
        Assert.Equal(first.Gear, second.Gear);
        Assert.Equal(first.EngineSpeed, second.EngineSpeed, precision: 6);
        Assert.NotEqual(first.ManifoldPressure, second.ManifoldPressure);
        Assert.Equal(first.ManifoldPressure, second.ManifoldPressure, tolerance: 0.05);
    }

    // Every tenth of a second through three times round a drive, so the changes from one time
    // round to the next are in it too.
    private static IEnumerable<DriveState> ThreeTimesRound(SimulatedDrive drive)
    {
        for (double seconds = 0; seconds < 3 * drive.CycleSeconds; seconds += 0.1)
        {
            yield return drive.At(seconds);
        }
    }

    // Every tenth of a second through the first time round a drive.
    private static IEnumerable<DriveState> OneTimeRound(SimulatedDrive drive)
    {
        for (double seconds = 0; seconds < drive.CycleSeconds; seconds += 0.1)
        {
            yield return drive.At(seconds);
        }
    }

    public static TheoryData<string> DriveNames()
    {
        var names = new TheoryData<string>();
        foreach (SimulatedDrive drive in SimulatedDrive.All)
        {
            names.Add(drive.Name);
        }
        return names;
    }

    private static SimulatedDrive DriveNamed(string name) => SimulatedDrive.All.Single(drive => drive.Name == name);

    [Theory]
    [MemberData(nameof(DriveNames))]
    public void EveryDrive_StaysWithinWhatAnEngineDoes(string name)
    {
        foreach (DriveState state in ThreeTimesRound(DriveNamed(name)))
        {
            Assert.InRange(state.EngineSpeed, 700, 7100);
            Assert.InRange(state.Throttle, 0, 100);
            Assert.InRange(state.VehicleSpeed, 0, 200);
            Assert.InRange(state.ManifoldPressure, 0.2, 2.3);
            Assert.InRange(state.AirFuelRatio, 10.5, 20);
            Assert.InRange(state.InjectorDuty, 0, 100);
            Assert.InRange(state.KnockCorrection, -3, 0);
        }
    }

    [Theory]
    [MemberData(nameof(DriveNames))]
    public void KnockIsPulledInWholeSteps_OnlyAtFullThrottle(string name)
    {
        foreach (DriveState state in ThreeTimesRound(DriveNamed(name)))
        {
            double steps = state.KnockCorrection / -0.35;
            Assert.Equal(Math.Round(steps), steps, precision: 6);
            // -0 equals 0 to Assert.Equal, but would show on screen as "-0".
            Assert.False(double.IsNegative(state.KnockCorrection) && state.KnockCorrection == 0);
            if (state.Throttle < 80)
            {
                Assert.Equal(0, state.KnockCorrection);
            }
        }
    }

    [Fact]
    public void FourthGearPulls_StayInFourth_FromLowRpmToTheTop_WithNoKnock()
    {
        List<DriveState> drive = ThreeTimesRound(SimulatedDrive.FourthGearPulls).ToList();

        Assert.All(drive, state => Assert.Equal(4, state.Gear));
        Assert.Contains(drive, state => state.Throttle == 100 && state.EngineSpeed < 2600);
        Assert.Contains(drive, state => state.Throttle == 100 && state.EngineSpeed > 6600);
        Assert.All(drive, state => Assert.Equal(0, state.KnockCorrection));
    }

    [Fact]
    public void Pulls_StartWithLittleBefore_AndTheThrottleOpenedAllAtOnce()
    {
        SimulatedDrive drive = SimulatedDrive.FourthGearPulls;
        var fullThrottleSeconds = 0.0;
        double? firstOpening = null;
        double? firstFull = null;
        for (double seconds = 0; seconds < drive.CycleSeconds; seconds += 0.01)
        {
            DriveState state = drive.At(seconds);
            if (state.Throttle == 100)
            {
                fullThrottleSeconds += 0.01;
                firstFull ??= seconds;
            }
            if (state.Throttle > 20)
            {
                firstOpening ??= seconds;
            }
        }

        // The rest is lifting off, braking and getting going again, which takes a few seconds.
        Assert.True(fullThrottleSeconds > drive.CycleSeconds / 3, $"{fullThrottleSeconds} s of {drive.CycleSeconds} s at full throttle");
        Assert.InRange(firstFull!.Value - firstOpening!.Value, 0, 0.35);
        Assert.InRange(firstOpening.Value, 1, 2); // a moment rolling along first, not a long cruise
    }

    [Fact]
    public void LiftingOff_GoesStraightToVacuum_WithTheFuelCut()
    {
        DriveState[] drive = OneTimeRound(SimulatedDrive.FourthGearPulls).ToArray();
        int lastFull = Array.FindLastIndex(drive, state => state.Throttle == 100);
        DriveState lifted = drive[lastFull + 1];

        Assert.True(lifted.ManifoldPressure < 1, $"{lifted.ManifoldPressure} bar just after lifting off");
        Assert.Equal(20, lifted.AirFuelRatio);
    }

    [Theory]
    [MemberData(nameof(DriveNames))]
    public void EveryDrive_JoinsUp_WithNoJumpsInRpmOrSpeed(string name)
    {
        // Every hundredth of a second. The fastest real changes are the engine dropping to idle
        // with the clutch in (about 60 rpm a step) and braking (about 0.3 km/h a step), so a
        // bigger jump means two parts of the drive don't meet. The throttle is left out: lifting
        // off is meant to be all at once.
        SimulatedDrive drive = DriveNamed(name);
        DriveState previous = drive.At(0);
        for (double seconds = 0.01; seconds < 3 * drive.CycleSeconds; seconds += 0.01)
        {
            DriveState state = drive.At(seconds);
            Assert.InRange(Math.Abs(state.EngineSpeed - previous.EngineSpeed), 0, 100);
            Assert.InRange(Math.Abs(state.VehicleSpeed - previous.VehicleSpeed), 0, 1);
            previous = state;
        }
    }

    [Fact]
    public void AFullThrottlePull_BoostsByTheMidrange_AndTapersAtTheTop()
    {
        // The first time round has no wobble, so the ranges can be tight.
        DriveState[] pull = OneTimeRound(SimulatedDrive.FourthGearPulls)
            .Where(state => state.Throttle == 100).ToArray();
        DriveState midrange = pull.First(state => state.EngineSpeed > 4200);
        DriveState top = pull.Last();

        Assert.InRange(midrange.ManifoldPressure, 1.85, 2.0);
        Assert.InRange(top.ManifoldPressure, 1.55, 1.8);
    }

    [Fact]
    public void FourthGearPullsWithKnock_KnockInTheMiddle_AndMoreUpTop_AtADifferentRpmEachTime()
    {
        SimulatedDrive drive = SimulatedDrive.FourthGearPullsWithKnock;
        List<DriveState> pulls = ThreeTimesRound(drive).ToList();

        Assert.Contains(pulls, state => state.KnockCorrection == -1.4 && state.EngineSpeed < 4200);
        Assert.Contains(pulls, state => state.KnockCorrection == -2.8 && state.EngineSpeed > 5000);

        // The second time round and the third knock at different rpm.
        Assert.True(Math.Abs(FirstKnockRpm(drive, timeRound: 1) - FirstKnockRpm(drive, timeRound: 2)) > 100);
    }

    // Where the knock first comes on in one time round of the drive.
    private static double FirstKnockRpm(SimulatedDrive drive, int timeRound)
    {
        double start = timeRound * drive.CycleSeconds;
        for (double seconds = start; seconds < start + drive.CycleSeconds; seconds += 0.05)
        {
            DriveState state = drive.At(seconds);
            if (state.KnockCorrection < 0)
            {
                return state.EngineSpeed;
            }
        }
        Assert.Fail($"No knock in time round {timeRound}.");
        return 0;
    }

    [Fact]
    public void AfterTheKnock_TheTimingComesBackAStepAtATime()
    {
        // The first time round of the pulls with knock: once past the midrange knock, the
        // correction climbs back to 0 one step at a time as the rpm goes up.
        SimulatedDrive drive = SimulatedDrive.FourthGearPullsWithKnock;
        var corrections = new List<double>();
        for (double seconds = 0; seconds < drive.CycleSeconds; seconds += 0.01)
        {
            DriveState state = drive.At(seconds);
            if (state.Throttle == 100 && state.EngineSpeed > 3900 && state.EngineSpeed < 4400
                && (corrections.Count == 0 || corrections[^1] != state.KnockCorrection))
            {
                corrections.Add(state.KnockCorrection);
            }
        }

        Assert.Equal([-1.4, -1.05, -0.7, -0.35, 0], corrections.Select(c => Math.Round(c, 2)));
    }

    [Fact]
    public void PartThrottlePulls_MakeAboutHalfTheBoost()
    {
        List<DriveState> drive = ThreeTimesRound(SimulatedDrive.FourthGearPartThrottle).ToList();

        Assert.All(drive, state => Assert.InRange(state.Throttle, 0, 70));
        Assert.InRange(drive.Max(state => state.ManifoldPressure), 1.35, 1.6);
    }

    [Fact]
    public void ThirdGearLeanAtTheTop_GoesLeanAndKnocksNearTheRevLimit()
    {
        List<DriveState> fullThrottle = ThreeTimesRound(SimulatedDrive.ThirdGearLeanAtTheTop)
            .Where(state => state.Throttle == 100).ToList();

        Assert.All(fullThrottle, state => Assert.Equal(3, state.Gear));
        DriveState middle = fullThrottle.First(state => state.EngineSpeed > 4000);
        DriveState top = fullThrottle.First(state => state.EngineSpeed > 6800);
        Assert.InRange(middle.AirFuelRatio, 10.5, 11.5);
        Assert.InRange(top.AirFuelRatio, 12.5, 13.5);
        Assert.True(top.ManifoldPressure > middle.ManifoldPressure); // the boost creeps up
        Assert.Contains(fullThrottle, state => state.KnockCorrection < 0 && state.EngineSpeed > 6000);
    }

    [Fact]
    public void FifthGearPulls_KnockAtLowRpm_WhereTheTurboSpools()
    {
        List<DriveState> drive = ThreeTimesRound(SimulatedDrive.FifthGearFromLowRpm).ToList();

        Assert.All(drive, state => Assert.Equal(5, state.Gear));
        Assert.Contains(drive, state => state.Throttle == 100 && state.EngineSpeed < 1900);
        Assert.All(drive.Where(state => state.KnockCorrection < 0), state => Assert.InRange(state.EngineSpeed, 2500, 3900));
    }

    [Theory]
    [InlineData("Engine Speed", "rpm", 2400)]
    [InlineData("Manifold Absolute Pressure", "bar", 1.5)]
    [InlineData("Manifold Absolute Pressure", "kPa", 150)]
    [InlineData("Manifold Relative Pressure", "psi", 7.06)]
    [InlineData("Coolant Temperature", "C", 85)]
    [InlineData("Coolant Temperature", "F", 185)]
    [InlineData("Vehicle Speed", "mph", 49.72)]
    [InlineData("Knock Correction", "degrees", -1.4)]
    [InlineData("A/F Sensor #1", "lambda", 0.8)]
    public void ValueFor_FindsTheValueByItsName_InItsUnits(string name, string units, double expected)
    {
        var state = new DriveState(
            EngineSpeed: 2400, Throttle: 50, VehicleSpeed: 80, Gear: 3, ManifoldPressure: 1.5, EngineLoad: 1.8,
            MassAirflow: 72, AirFuelRatio: 11.76, IgnitionTiming: 20, KnockCorrection: -1.4, InjectorDuty: 24,
            CoolantTemperature: 85, IntakeAirTemperature: 30, BatteryVoltage: 14.1);

        Assert.Equal(expected, SimulatedValues.ValueFor(name, units, state)!.Value, precision: 2);
    }

    [Theory]
    [InlineData("Test Something Else", "%")]
    [InlineData("A/F Correction #1", "%")]          // a correction, not the ratio itself
    [InlineData("Timing Compensation (IAT)", "degrees")]
    [InlineData("Knock Sum", "count")]              // knock, but not the correction
    [InlineData("Mass Airflow Sensor Voltage", "V")] // the sensor's voltage, not the airflow
    [InlineData("A/F Sensor #1 Current", "mA")]
    [InlineData("Boost Control Duty", "%")]          // boost, but not a pressure
    public void ValueFor_ANameItDoesNotKnow_IsNull(string name, string units)
    {
        Assert.Null(SimulatedValues.ValueFor(name, units, SimulatedDrive.AroundTown.At(0)));
    }

    [Fact]
    public void TimingEasesIntoIdle()
    {
        // Near idle, from one tenth of a second to the next, the timing never jumps by more than
        // a few degrees. (Higher up, shutting the throttle does make it jump, as on a real car.)
        DriveState previous = SimulatedDrive.AroundTown.At(0);
        foreach (DriveState state in WholeDrive().Skip(1))
        {
            if (state.EngineSpeed < 1500 && previous.EngineSpeed < 1500)
            {
                Assert.InRange(Math.Abs(state.IgnitionTiming - previous.IgnitionTiming), 0, 4);
            }
            previous = state;
        }
    }
}
