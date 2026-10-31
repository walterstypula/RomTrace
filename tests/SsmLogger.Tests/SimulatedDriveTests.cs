using SsmLogger.Core;

namespace SsmLogger.Tests;

public class SimulatedDriveTests
{
    // Every tenth of a second through one whole drive.
    private static IEnumerable<DriveState> WholeDrive()
    {
        for (double seconds = 0; seconds < SimulatedDrive.CycleSeconds; seconds += 0.1)
        {
            yield return SimulatedDrive.At(seconds);
        }
    }

    [Fact]
    public void StartsAtIdle()
    {
        DriveState start = SimulatedDrive.At(1);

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
        DriveState coasting = SimulatedDrive.At(50); // coasting down in fifth

        Assert.Equal(0, coasting.Throttle);
        Assert.Equal(5, coasting.Gear);
        Assert.Equal(20, coasting.AirFuelRatio);
        Assert.Equal(0, coasting.InjectorDuty);
    }

    [Fact]
    public void GoesRoundAgain()
    {
        // 27 seconds in is the full-throttle pull. (Some values also wobble with the time itself,
        // and the engine keeps warming up, so only the drive's own values are the same.)
        DriveState first = SimulatedDrive.At(27);
        DriveState second = SimulatedDrive.At(27 + SimulatedDrive.CycleSeconds);

        Assert.Equal(first.Throttle, second.Throttle, precision: 6);
        Assert.Equal(first.Gear, second.Gear);
        Assert.Equal(first.EngineSpeed, second.EngineSpeed, precision: 6);
        Assert.Equal(first.ManifoldPressure, second.ManifoldPressure, precision: 6);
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
        Assert.Null(SimulatedValues.ValueFor(name, units, SimulatedDrive.At(0)));
    }

    [Fact]
    public void TimingEasesIntoIdle()
    {
        // Near idle, from one tenth of a second to the next, the timing never jumps by more than
        // a few degrees. (Higher up, shutting the throttle does make it jump, as on a real car.)
        DriveState previous = SimulatedDrive.At(0);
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
