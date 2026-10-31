namespace SsmLogger.Trace;

/// <summary>
/// Which logged values say the ECU heard knock, and which values to show with each knock. The
/// user sets them in the Settings window; a value counts when its name has one of these in it,
/// ignoring capitals.
/// </summary>
public sealed class KnockSettings
{
    /// <summary>
    /// Values the ECU lowers when it hears knock, like the feedback knock correction (the
    /// timing it pulls). A knock is each time one of them falls.
    /// </summary>
    public List<string> FallingValues { get; set; } = ["Feedback Knock Correction"];

    /// <summary>
    /// Values the ECU raises when it hears knock, like a knock count. A knock is each time one
    /// of them goes up.
    /// </summary>
    public List<string> RisingValues { get; set; } = ["Knock Sum", "Knock Count"];

    /// <summary>
    /// Values to show with each knock, besides the knock values and the open table's own.
    /// </summary>
    public List<string> DetailValues { get; set; } =
    [
        "Engine Speed", "Engine Load", "Manifold Relative Pressure", "Manifold Absolute Pressure",
        "A/F Sensor #1", "Wideband", "Ignition Total Timing", "Throttle Opening Angle", "IAM",
    ];

    /// <summary>
    /// Ready-made settings to start from, by name. The defaults are the Subaru ones.
    /// </summary>
    public static IReadOnlyList<KnockPreset> Presets { get; } = [new KnockPreset("Subaru", new KnockSettings())];

    /// <summary>
    /// Whether this is a value the ECU lowers when it hears knock.
    /// </summary>
    public bool FallsOnKnock(string name) => NameHasAny(name, FallingValues);

    /// <summary>
    /// Whether this is a value the ECU raises when it hears knock.
    /// </summary>
    public bool RisesOnKnock(string name) => NameHasAny(name, RisingValues);

    /// <summary>
    /// Whether this value says when the ECU hears knock.
    /// </summary>
    public bool IsKnockValue(string name) => FallsOnKnock(name) || RisesOnKnock(name);

    /// <summary>
    /// Whether to show this value with a knock: a knock value, or one of the detail values.
    /// </summary>
    public bool IsWorthShowing(string name) => IsKnockValue(name) || NameHasAny(name, DetailValues);

    // A line can be blank, or null when settings.json was edited by hand; it matches nothing.
    private static bool NameHasAny(string name, List<string> texts)
    {
        foreach (string? text in texts)
        {
            if (!string.IsNullOrEmpty(text) && name.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>
/// Ready-made knock settings, like the ones for Subarus.
/// </summary>
public sealed record KnockPreset(string Name, KnockSettings Settings);
