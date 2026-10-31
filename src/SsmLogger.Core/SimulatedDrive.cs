namespace SsmLogger.Core;

/// <summary>
/// What a pretend car is doing at one moment: the numbers a real ECU would report.
/// </summary>
/// <param name="EngineSpeed">rpm</param>
/// <param name="Throttle">how far the throttle is open, 0 to 100 %</param>
/// <param name="VehicleSpeed">km/h</param>
/// <param name="Gear">0 for neutral, then 1 to 5</param>
/// <param name="ManifoldPressure">bar absolute: about 0.3 at idle, 1.0 with no boost, 1.9 at full boost</param>
/// <param name="EngineLoad">grams of air per engine turn</param>
/// <param name="MassAirflow">grams of air a second</param>
/// <param name="AirFuelRatio">14.7 when cruising, about 11 at full boost, 20 with the fuel cut off</param>
/// <param name="IgnitionTiming">degrees before top dead centre</param>
/// <param name="KnockCorrection">degrees taken off the timing because of knock: 0, or a little below</param>
/// <param name="InjectorDuty">%</param>
/// <param name="CoolantTemperature">°C</param>
/// <param name="IntakeAirTemperature">°C</param>
/// <param name="BatteryVoltage">volts</param>
public sealed record DriveState(
    double EngineSpeed,
    double Throttle,
    double VehicleSpeed,
    int Gear,
    double ManifoldPressure,
    double EngineLoad,
    double MassAirflow,
    double AirFuelRatio,
    double IgnitionTiming,
    double KnockCorrection,
    double InjectorDuty,
    double CoolantTemperature,
    double IntakeAirTemperature,
    double BatteryVoltage);

/// <summary>
/// A pretend drive for the simulator, about a minute long and then round again: idle, pull away
/// through the gears, cruise, a full-throttle pull in third, cruise in fifth, coast down, stop.
/// </summary>
/// <remarks>
/// Everything is worked out from the time alone, so the same moment always gives the same
/// numbers (which makes it easy to test). The numbers are only roughly like a turbocharged
/// four-cylinder car's, to look believable on screen: they aren't from any real car.
/// </remarks>
public static class SimulatedDrive
{
    // Engine rpm for each km/h in each gear (none for neutral): the lower the gear, the faster
    // the engine turns for the same road speed.
    private static readonly double[] RpmPerKmh = [0, 120, 72, 50, 38, 30];

    private const double IdleRpm = 800;
    /// <summary>
    /// The air's own pressure, in bar absolute: boost is how far the manifold is above it.
    /// </summary>
    public const double Atmosphere = 1.013;

    // One part of the drive: how long it lasts, the gear, and the rpm and throttle at its start
    // and end. With the clutch down (in neutral, changing gear, or letting it out to pull away)
    // the road speed doesn't follow the rpm, so those parts give it too.
    private sealed record Part(double Seconds, int Gear, double RpmFrom, double RpmTo, double ThrottleFrom, double ThrottleTo,
        bool ClutchDown = false, double SpeedFrom = 0, double SpeedTo = 0);

    // Each gear change is a short part with the throttle shut, where the rpm drops to what the
    // next gear needs for the same road speed. A part in neutral (gear 0) must have the clutch
    // down, since there's no gear to work the road speed out from.
    private static readonly Part[] Parts =
    [
        new(6, 0, IdleRpm, IdleRpm, 0, 0, ClutchDown: true),                             // idle
        new(1.5, 1, IdleRpm, 1000, 0, 20, ClutchDown: true, SpeedFrom: 0, SpeedTo: 8.3), // let the clutch out
        new(4, 1, 1000, 2800, 20, 30),                                                   // pull away in first
        new(0.8, 2, 2800, 1680, 0, 0, ClutchDown: true, SpeedFrom: 23.3, SpeedTo: 23.3), // change to second
        new(5, 2, 1680, 3200, 25, 35),
        new(0.8, 3, 3200, 2220, 0, 0, ClutchDown: true, SpeedFrom: 44.4, SpeedTo: 44.4), // change to third
        new(6, 3, 2220, 2400, 15, 15),                                                   // cruise
        new(7, 3, 2400, 6500, 100, 100),                                                 // full throttle up to the rev limit
        new(1, 3, 6500, 6200, 0, 0),                                                     // lift off
        new(1, 5, 6200, 3720, 0, 0, ClutchDown: true, SpeedFrom: 124, SpeedTo: 124),     // change up to fifth
        new(15, 5, 3720, 3300, 18, 16),                                                  // cruise on the motorway
        new(10, 5, 3300, 1800, 0, 0),                                                    // coast down, fuel cut off
        new(6, 0, 1800, IdleRpm, 0, 0, ClutchDown: true, SpeedFrom: 60, SpeedTo: 0),     // clutch down, brake to a stop
    ];

    /// <summary>
    /// How long the drive takes before it starts again.
    /// </summary>
    public static double CycleSeconds { get; } = Parts.Sum(part => part.Seconds);

    /// <summary>
    /// What the car is doing this many seconds after the simulator was connected.
    /// </summary>
    public static DriveState At(double seconds)
    {
        // Find the part of the drive we're in, and how far through it (0 to 1).
        double intoCycle = seconds % CycleSeconds;
        Part part = Parts[^1];
        double through = 1;
        foreach (Part candidate in Parts)
        {
            if (intoCycle < candidate.Seconds)
            {
                part = candidate;
                through = intoCycle / candidate.Seconds;
                break;
            }
            intoCycle -= candidate.Seconds;
        }

        // Eased, so the rpm and throttle start and stop changing gently rather than in a jerk.
        double eased = through * through * (3 - 2 * through);
        double rpm = Between(part.RpmFrom, part.RpmTo, eased);
        double throttle = Between(part.ThrottleFrom, part.ThrottleTo, eased);
        if (part.Gear == 0 && part.RpmTo == IdleRpm)
        {
            rpm += 15 * Math.Sin(seconds * 3); // an idling engine hunts a little
        }

        double speed = part.ClutchDown
            ? Between(part.SpeedFrom, part.SpeedTo, eased)
            : rpm / RpmPerKmh[part.Gear];

        // Shut throttle while the car drives the engine (in gear, clutch up): the ECU cuts the
        // fuel, as a real one does.
        bool fuelCut = throttle < 1 && !part.ClutchDown && rpm > 1300;

        double pressure = ManifoldPressure(rpm, throttle, fuelCut);
        double load = 1.25 * pressure;
        double knock = KnockCorrection(rpm, throttle);

        return new DriveState(
            EngineSpeed: rpm,
            Throttle: throttle,
            VehicleSpeed: speed,
            Gear: part.Gear,
            ManifoldPressure: pressure,
            EngineLoad: load,
            MassAirflow: load * rpm / 60,
            AirFuelRatio: AirFuelRatio(load, fuelCut, seconds),
            IgnitionTiming: IgnitionTiming(rpm, load, knock, seconds),
            KnockCorrection: knock,
            InjectorDuty: fuelCut ? 0 : Math.Min(100, rpm * load / 180),
            // The engine warms up from 70 °C to 90 °C over the first few minutes.
            CoolantTemperature: 90 - 20 * Math.Exp(-seconds / 90),
            // Boost heats the air going in.
            IntakeAirTemperature: 28 + 10 * Math.Max(0, pressure - 1),
            BatteryVoltage: 14.1 + 0.05 * Math.Sin(seconds));
    }

    // From vacuum at idle, to about the air's own pressure with the throttle well open, plus the
    // turbo's boost at full throttle once the engine is fast enough to spin it up.
    private static double ManifoldPressure(double rpm, double throttle, bool fuelCut)
    {
        if (throttle < 1)
        {
            return fuelCut ? 0.22 : 0.33;
        }
        double withoutBoost = 0.33 + (Atmosphere - 0.33) * Math.Min(1, throttle / 60);
        if (throttle < 80)
        {
            return withoutBoost;
        }
        double spooledUp = Math.Clamp((rpm - 2400) / 1100, 0, 1);
        double fallingOff = 0.05 * Math.Max(0, (rpm - 4500) / 1000); // boost tapers off near the top
        return withoutBoost + 0.95 * spooledUp - fallingOff;
    }

    // Stoichiometric (14.7) at light load, richer as the load climbs, lean with the fuel cut off.
    private static double AirFuelRatio(double load, bool fuelCut, double seconds)
    {
        if (fuelCut)
        {
            return 20;
        }
        if (load < 1.1)
        {
            return 14.7 + 0.2 * Math.Sin(seconds * 5); // the ECU keeps nudging it either side
        }
        double richer = (Math.Min(load, 2.2) - 1.1) / 1.1;
        return 14.7 - 3.7 * richer;
    }

    // Lots of advance at light load, much less under boost, a little more as the rpm climbs. Near
    // idle it eases towards the idle timing, so it doesn't jump when the clutch goes down or
    // comes up.
    private static double IgnitionTiming(double rpm, double load, double knock, double seconds)
    {
        double driving = Math.Clamp(45 - 14 * load + 1.5 * (rpm - 2000) / 1000 + knock, 0, 50);
        double idle = 15 + 2 * Math.Sin(seconds * 2); // the idle speed control keeps nudging it
        // 1 at 1300 rpm and above, 0 at idle, and in between on the way down.
        double towardsDriving = Math.Clamp((rpm - IdleRpm) / (1300 - IdleRpm), 0, 1);
        return Between(idle, driving, towardsDriving);
    }

    // A small knock pull on each full-throttle pull, around 4300 rpm, as a real car might show.
    private static double KnockCorrection(double rpm, double throttle)
    {
        bool knocking = throttle >= 80 && rpm >= 4150 && rpm <= 4450;
        return knocking ? -1.4 : 0;
    }

    private static double Between(double from, double to, double fraction) => from + (to - from) * fraction;
}
