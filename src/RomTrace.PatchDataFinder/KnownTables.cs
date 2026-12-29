namespace RomTrace.PatchDataFinder;

/// <summary>
/// A table that's safe to tune on a running engine.
/// </summary>
/// <param name="Name">its name in the ROM's definition</param>
/// <param name="Picked">false for one few tuners change, so it isn't suggested</param>
/// <param name="GoesWith">a table that has to be patched together with this one, or null</param>
public sealed record KnownTable(string Name, string Group, bool Picked = true, string? GoesWith = null);

/// <summary>
/// The only tables that ever go in a draft.
/// </summary>
/// <remarks>
/// It's a list of names, not a search for words like "boost", so that nothing that protects the
/// engine can slip in. Never add a fuel cut, rev limit, boost limit, knock detection or throttle
/// table here.
/// </remarks>
public static class KnownTables
{
    public static readonly IReadOnlyList<KnownTable> All =
    [
        // Some ROMs have one of these, and others have one for cruising and one for the rest.
        new("Intake Cam Advance Angle (AVCS)", "AVCS"),
        new("Intake Cam Advance Angle (AVCS) (Cruise)", "AVCS"),
        new("Intake Cam Advance Angle A (AVCS)", "AVCS"),
        new("Intake Cam Advance Angle B (AVCS)", "AVCS"),
        new("Intake Cam Advance Angle Cruise (AVCS)", "AVCS"),
        new("Intake Cam Advance Angle Non-Cruise (AVCS)", "AVCS"),

        new("Base Timing", "Timing"),
        new("Base Timing (Cruise)", "Timing"),
        new("Base Timing A", "Timing"),
        new("Base Timing B", "Timing"),
        new("Base Timing Primary Cruise", "Timing"),
        new("Base Timing Primary Non-Cruise", "Timing"),
        new("Timing Compensation (IAT)", "Timing"),
        new("Timing Compensation A (IAT)", "Timing"),
        new("Timing Compensation B (IAT)", "Timing"),
        new("Timing Compensation (IAT) Activation", "Timing", Picked: false),
        new("Timing Compensation A (IAT) Activation", "Timing", Picked: false),
        new("Knock Correction Advance Max", "Timing"),
        new("Knock Correction Advance Max (Cruise)", "Timing"),
        new("Knock Correction Advance Max Primary Cruise (IAM)", "Timing"),
        new("Knock Correction Advance Max Primary Non-Cruise (IAM)", "Timing"),

        new("MAF Sensor Scaling", "MAF"),
        new("MAF Compensation (IAT)", "MAF", Picked: false),

        new("Injector Latency", "Injectors"),
        new("Injector Flow Scaling", "Injectors"),

        new("Primary Open Loop Fueling", "Fueling", GoesWith: "Primary Open Loop Fueling (Failsafe)"),
        new("Primary Open Loop Fueling (Failsafe)", "Fueling"),
        new("Primary Open Loop Fueling (Cruise)", "Fueling", GoesWith: "Primary Open Loop Fueling (Failsafe) (Cruise)"),
        new("Primary Open Loop Fueling (Failsafe) (Cruise)", "Fueling"),
        new("Throttle Tip-in Enrichment", "Fueling"),
        new("Tip-in Enrichment Compensation (ECT)", "Fueling", Picked: false),

        new("Target Boost", "Boost"),
        new("Target Boost (Cruise)", "Boost"),
        new("Initial Wastegate Duty", "Boost"),
        new("Initial Wastegate Duty (Cruise)", "Boost"),
        new("Max Wastegate Duty", "Boost"),
        new("Initial/Max Wastegate Duty Compensation (IAT)", "Boost"),
        new("Turbo Dynamics Proportional", "Boost"),
        new("Turbo Dynamics Integral Negative", "Boost"),
        new("Turbo Dynamics Integral Positive", "Boost"),
    ];
}
