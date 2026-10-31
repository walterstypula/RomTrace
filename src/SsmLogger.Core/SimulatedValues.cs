namespace SsmLogger.Core;

/// <summary>
/// Matches a value the user can tick to a number from the simulator's pretend drive, by the
/// usual words in its name, and in its own units.
/// </summary>
public static class SimulatedValues
{
    private const double MostLoad = 2.6; // grams of air per engine turn, at full boost

    /// <summary>
    /// The value with this name and units at this moment of the drive, or null if the simulator
    /// doesn't know what it is.
    /// </summary>
    public static double? ValueFor(string name, string units, DriveState state)
    {
        string lowerName = name.ToLowerInvariant();
        string lowerUnits = units.ToLowerInvariant();

        if (lowerName.Contains("battery"))
        {
            return state.BatteryVoltage;
        }
        // A sensor's own voltage, current or resistance ("Mass Airflow Sensor Voltage") isn't the
        // value its name is about, so it's left out.
        if (lowerUnits == "v" || lowerUnits.Contains("volt") || lowerUnits == "ma" || lowerUnits.Contains("ohm"))
        {
            return null;
        }
        // Corrections and learned values ("A/F Correction #1", "Timing Compensation") are small
        // amounts either side of nothing, not the value itself, so they're left out too. Knock
        // correction is the one the drive has.
        if (lowerName.Contains("knock"))
        {
            return lowerName.Contains("correction") ? state.KnockCorrection : null;
        }
        bool isCorrection = lowerName.Contains("correction") || lowerName.Contains("compensation") || lowerName.Contains("learning");
        if (isCorrection)
        {
            return null;
        }

        if (lowerName.Contains("engine speed"))
        {
            return state.EngineSpeed;
        }
        if (lowerName.Contains("throttle") || lowerName.Contains("accelerator"))
        {
            return state.Throttle;
        }
        if (lowerName.Contains("vehicle speed"))
        {
            return lowerUnits.Contains("mph") ? state.VehicleSpeed / 1.609 : state.VehicleSpeed;
        }
        if (lowerName.Contains("manifold absolute pressure"))
        {
            return InPressureUnits(state.ManifoldPressure, lowerUnits);
        }
        if (lowerName.Contains("manifold relative pressure") || lowerName.Contains("boost"))
        {
            // Some "boost" values aren't a pressure (a boost control duty in %), so the units have to be one.
            if (!IsPressureUnits(lowerUnits))
            {
                return null;
            }
            return InPressureUnits(state.ManifoldPressure - SimulatedDrive.Atmosphere, lowerUnits);
        }
        if (lowerName.Contains("coolant"))
        {
            return InTemperatureUnits(state.CoolantTemperature, lowerUnits);
        }
        if (lowerName.Contains("intake air temp"))
        {
            return InTemperatureUnits(state.IntakeAirTemperature, lowerUnits);
        }
        if (lowerName.Contains("mass airflow") || lowerName.Contains("mass air flow"))
        {
            return state.MassAirflow;
        }
        if (lowerName.Contains("engine load"))
        {
            // Some cars give the load as a % of the most it gets to.
            return lowerUnits.Contains('%') ? state.EngineLoad / MostLoad * 100 : state.EngineLoad;
        }
        if (lowerName.Contains("timing"))
        {
            return state.IgnitionTiming;
        }
        if (lowerName.Contains("a/f") || lowerName.Contains("air/fuel") || lowerName.Contains("afr"))
        {
            return lowerUnits.Contains("lambda") ? state.AirFuelRatio / 14.7 : state.AirFuelRatio;
        }
        if (lowerName.Contains("injector duty"))
        {
            return state.InjectorDuty;
        }
        if (lowerName.Contains("gear"))
        {
            return state.Gear;
        }
        return null;
    }

    // Whether the units are ones a pressure is given in.
    private static bool IsPressureUnits(string lowerUnits)
    {
        return lowerUnits.Contains("bar") || lowerUnits.Contains("psi") || lowerUnits.Contains("kpa")
            || lowerUnits.Contains("mmhg") || lowerUnits.Contains("inhg");
    }

    // From bar to the value's own units. Anything else is left in bar.
    private static double InPressureUnits(double bar, string lowerUnits)
    {
        if (lowerUnits.Contains("psi"))
        {
            return bar * 14.504;
        }
        if (lowerUnits.Contains("kpa"))
        {
            return bar * 100;
        }
        if (lowerUnits.Contains("mmhg"))
        {
            return bar * 750.06;
        }
        if (lowerUnits.Contains("inhg"))
        {
            return bar * 29.53;
        }
        return bar;
    }

    // From °C to °F when the value is in F.
    private static double InTemperatureUnits(double celsius, string lowerUnits)
    {
        bool fahrenheit = lowerUnits == "f" || lowerUnits.Contains("°f") || lowerUnits.Contains("fahrenheit");
        return fahrenheit ? celsius * 9 / 5 + 32 : celsius;
    }
}
