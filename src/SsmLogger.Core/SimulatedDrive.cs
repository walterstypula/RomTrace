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
/// A pretend drive for the simulator, round and round: a drive around town, or pulls in one gear
/// like the ones logged when tuning. Each pull is a little different from the one before.
/// </summary>
/// <remarks>
/// Everything is worked out from the time alone, so the same moment always gives the same
/// numbers (which makes it easy to test). The numbers are only roughly like a turbocharged
/// four-cylinder car's, to look believable on screen: they aren't from any real car.
/// </remarks>
public sealed class SimulatedDrive
{
    // Engine rpm for each km/h in each gear (none for neutral): the lower the gear, the faster
    // the engine turns for the same road speed.
    private static readonly double[] RpmPerKmh = [0, 120, 72, 50, 38, 30];

    private const double IdleRpm = 800;

    // The ECU takes timing away for knock, and gives it back, in steps of this many degrees.
    private const double KnockStep = 0.35;

    /// <summary>
    /// The air's own pressure, in bar absolute: boost is how far the manifold is above it.
    /// </summary>
    public const double Atmosphere = 1.013;

    // One part of the drive: how long it lasts, the gear, and the rpm and throttle at its start
    // and end. With the clutch down (in neutral, changing gear, braking, or letting it out)
    // the road speed doesn't follow the rpm, so those parts give it too.
    private sealed record Part(double Seconds, int Gear, double RpmFrom, double RpmTo, double ThrottleFrom, double ThrottleTo,
        bool ClutchDown = false, double SpeedFrom = 0, double SpeedTo = 0);

    // Where the engine knocks at full throttle, and how many degrees the ECU pulls for it.
    private sealed record KnockSpot(double RpmFrom, double RpmTo, double Pull);

    // How the engine behaves under boost, which is what the pulls differ in.
    // PeakBoost: bar above the air's own pressure, once the turbo has spooled up.
    // BoostPerThousandRpmAtTop: how boost changes above 4500 rpm; it tapers off (below 0), or
    // creeps up when the wastegate can't let enough past (above 0).
    // LeanAtTop: how far the A/F ratio climbs from 5000 to 6500 rpm, as if the fuel pump can't
    // keep up.
    private sealed record EngineTune(double PeakBoost, double BoostPerThousandRpmAtTop, double LeanAtTop, KnockSpot[] Knock);

    private readonly Part[] _parts;
    private readonly EngineTune _tune;

    private SimulatedDrive(string name, Part[] parts, EngineTune tune)
    {
        Name = name;
        _parts = parts;
        _tune = tune;
        CycleSeconds = parts.Sum(part => part.Seconds);
    }

    /// <summary>
    /// What the drive is, for the Cable list: "4th gear pulls", say.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// How long the drive takes before it starts again.
    /// </summary>
    public double CycleSeconds { get; }

    // Must stay above the drives: they're built from it, in order down the file, when this
    // class is first used.
    private static readonly EngineTune Stock = new(PeakBoost: 0.95, BoostPerThousandRpmAtTop: -0.15, LeanAtTop: 0, Knock: []);

    /// <summary>
    /// About a minute: idle, pull away through the gears, cruise, a full-throttle pull in third
    /// (with a little knock), cruise in fifth, coast down, stop.
    /// </summary>
    public static SimulatedDrive AroundTown { get; } = new("around town",
    [
        // Each gear change is a short part with the throttle shut, where the rpm drops to what
        // the next gear needs for the same road speed. A part in neutral (gear 0) must have the
        // clutch down, since there's no gear to work the road speed out from.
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
    ], Stock with { Knock = [new(4150, 4450, 1.4)] });

    /// <summary>
    /// Full-throttle pulls in fourth from 2500 rpm to 6700 rpm, with no knock: the usual
    /// pull for logging boost, fuelling and timing.
    /// </summary>
    public static SimulatedDrive FourthGearPulls { get; } = new("4th gear pulls", PullsIn(gear: 4, fromRpm: 2500, toRpm: 6700, seconds: 8, throttle: 100), Stock);

    /// <summary>
    /// The same pulls, with knock in the midrange and a bigger pull up top: something to find
    /// on the timing tables.
    /// </summary>
    public static SimulatedDrive FourthGearPullsWithKnock { get; } = new("4th gear pulls with knock",
        PullsIn(gear: 4, fromRpm: 2500, toRpm: 6700, seconds: 8, throttle: 100),
        Stock with { Knock = [new(3600, 3900, 1.4), new(5100, 5600, 2.8)] });

    /// <summary>
    /// Pulls in fourth with the throttle two-thirds open: about half the boost, through the
    /// part-throttle cells of the tables.
    /// </summary>
    public static SimulatedDrive FourthGearPartThrottle { get; } = new("4th gear part-throttle pulls",
        PullsIn(gear: 4, fromRpm: 2500, toRpm: 6000, seconds: 10, throttle: 65), Stock);

    /// <summary>
    /// Pulls in third where the boost creeps up past 5000 rpm and the fuelling goes lean, and
    /// the engine knocks at the top: a pull that wants fixing.
    /// </summary>
    public static SimulatedDrive ThirdGearLeanAtTheTop { get; } = new("3rd gear pulls, lean at the top",
        PullsIn(gear: 3, fromRpm: 2700, toRpm: 7000, seconds: 6, throttle: 100),
        new EngineTune(PeakBoost: 1.0, BoostPerThousandRpmAtTop: 0.08, LeanAtTop: 2.0, Knock: [new(6200, 7000, 2.1)]));

    /// <summary>
    /// Pulls in fifth from low rpm: slow, with lots of load where the turbo spools, which is
    /// where engines knock most.
    /// </summary>
    public static SimulatedDrive FifthGearFromLowRpm { get; } = new("5th gear pulls from low rpm",
        PullsIn(gear: 5, fromRpm: 1800, toRpm: 5500, seconds: 12, throttle: 100),
        Stock with { Knock = [new(2900, 3300, 2.1)] });

    /// <summary>
    /// Every drive, for the Cable list, the one around town first.
    /// </summary>
    public static IReadOnlyList<SimulatedDrive> All { get; } =
        [AroundTown, FourthGearPulls, FourthGearPullsWithKnock, FourthGearPartThrottle, ThirdGearLeanAtTheTop, FifthGearFromLowRpm];

    // Pulls in one gear, over and over, the way a log of pulls looks: a moment rolling along,
    // the throttle opened all at once, the pull, then lift off, clutch in and brake, and clutch
    // out again just below the rpm the pull starts from. Little happens before the pull.
    private static Part[] PullsIn(int gear, double fromRpm, double toRpm, double seconds, double throttle)
    {
        // Lifting off, the car slows the engine a little before the clutch goes in.
        double liftRpm = toRpm - 150;
        double liftSpeed = liftRpm / RpmPerKmh[gear];
        // Rolling along a little below the pull's start, so the rpm is already climbing when the
        // throttle opens.
        double rollingRpm = fromRpm - 100;
        double rollingSpeed = rollingRpm / RpmPerKmh[gear];
        return
        [
            new(1.5, gear, rollingRpm, fromRpm, 20, 20),            // rolling along
            new(0.3, gear, fromRpm, fromRpm, 20, throttle),         // open the throttle
            new(seconds, gear, fromRpm, toRpm, throttle, throttle), // the pull
            new(0.4, gear, toRpm, liftRpm, 0, 0),                   // lift off, fuel cut off
            new(1.5, gear, liftRpm, IdleRpm, 0, 0,                  // clutch in: the engine drops to idle
                ClutchDown: true, SpeedFrom: liftSpeed, SpeedTo: liftSpeed),
            new(6, gear, IdleRpm, IdleRpm, 0, 0,                    // brake, about as hard as road tyres allow
                ClutchDown: true, SpeedFrom: liftSpeed, SpeedTo: rollingSpeed),
            new(0.8, gear, IdleRpm, rollingRpm, 5, 20,              // clutch out
                ClutchDown: true, SpeedFrom: rollingSpeed, SpeedTo: rollingSpeed),
        ];
    }

    /// <summary>
    /// What the car is doing this many seconds after the simulator was connected.
    /// </summary>
    public DriveState At(double seconds)
    {
        // Each time round is a little different, as real pulls are: the knock comes a little
        // higher or lower in the rpm, and the boost peaks a little higher or lower. wobble is
        // between -1 and 1, and the same all the way round, so each pull holds together. 2.3 is
        // any step that isn't a whole turn of the wave, so each time round lands on a different
        // point of it: it looks random, but is the same every time. The first time round (sin 0)
        // has no wobble at all.
        int timeRound = (int)Math.Floor(seconds / CycleSeconds);
        double wobble = Math.Sin(timeRound * 2.3);

        // Find the part of the drive we're in, and how far through it (0 to 1).
        double intoCycle = seconds - timeRound * CycleSeconds;
        Part part = _parts[^1];
        double through = 1;
        foreach (Part candidate in _parts)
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
        if (part.ClutchDown && part.RpmTo == IdleRpm)
        {
            rpm += 15 * Math.Sin(seconds * 3); // an idling engine hunts a little
        }

        double speed = part.ClutchDown
            ? Between(part.SpeedFrom, part.SpeedTo, eased)
            : rpm / RpmPerKmh[part.Gear];

        // Shut throttle well above idle: the ECU cuts the fuel, as a real one does, until the
        // engine is nearly back to idle.
        bool fuelCut = throttle < 1 && rpm > 1300;

        double pressure = ManifoldPressure(rpm, throttle, fuelCut, wobble);
        double load = 1.25 * pressure;
        double knock = KnockCorrection(rpm, throttle, wobble);

        return new DriveState(
            EngineSpeed: rpm,
            Throttle: throttle,
            VehicleSpeed: speed,
            Gear: part.Gear,
            ManifoldPressure: pressure,
            EngineLoad: load,
            MassAirflow: load * rpm / 60,
            AirFuelRatio: AirFuelRatio(rpm, load, fuelCut, seconds),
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
    // turbo's boost once the engine is fast enough to spin it up: none with the throttle half
    // open or less, all of it from four-fifths open.
    private double ManifoldPressure(double rpm, double throttle, bool fuelCut, double wobble)
    {
        if (throttle < 1)
        {
            return fuelCut ? 0.22 : 0.33;
        }
        double withoutBoost = 0.33 + (Atmosphere - 0.33) * Math.Min(1, throttle / 60);
        double boostWanted = Math.Clamp((throttle - 50) / 30, 0, 1);
        if (boostWanted == 0)
        {
            return withoutBoost;
        }
        double spooledUp = Math.Clamp((rpm - 2600) / 1400, 0, 1);
        double atTop = _tune.BoostPerThousandRpmAtTop * Math.Max(0, (rpm - 4500) / 1000);
        double peak = _tune.PeakBoost + 0.03 * wobble;
        return withoutBoost + boostWanted * (peak * spooledUp + atTop);
    }

    // Stoichiometric (14.7) at light load, richer as the load climbs, lean with the fuel cut off.
    private double AirFuelRatio(double rpm, double load, bool fuelCut, double seconds)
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
        double goingLean = _tune.LeanAtTop * Math.Clamp((rpm - 5000) / 1500, 0, 1);
        return 14.7 - 3.7 * richer + goingLean;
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

    // At full throttle, the ECU pulls timing where the engine knocks, then gives it back a step
    // at a time over the next 400 rpm once the knock stops. Each time round, the knock comes up
    // to 150 rpm higher or lower.
    private double KnockCorrection(double rpm, double throttle, double wobble)
    {
        if (throttle < 80)
        {
            return 0;
        }
        double pulled = 0;
        foreach (KnockSpot spot in _tune.Knock)
        {
            double from = spot.RpmFrom + 150 * wobble;
            double to = spot.RpmTo + 150 * wobble;
            if (rpm < from)
            {
                continue;
            }
            double givenBack = Math.Clamp((rpm - to) / 400, 0, 1);
            pulled = Math.Max(pulled, spot.Pull * (1 - givenBack));
        }
        // In whole steps, as the ECU does it. (No steps is plain 0, not -0, which would show as "-0".)
        double steps = Math.Round(pulled / KnockStep);
        if (steps == 0)
        {
            return 0;
        }
        return -steps * KnockStep;
    }

    private static double Between(double from, double to, double fraction) => from + (to - from) * fraction;
}
