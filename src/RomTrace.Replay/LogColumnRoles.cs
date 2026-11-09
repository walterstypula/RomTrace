using RomTrace.Trace;

namespace RomTrace.Replay;

/// <summary>
/// Works out what a log's columns are for, like which one is the engine speed.
/// </summary>
/// <remarks>
/// A log only has names, and which values were logged is up to the user, so it goes by what the
/// names have in them. Each role goes to the first column that fits it, and any of them can be
/// missing.
/// </remarks>
internal static class LogColumnRoles
{
    /// <returns>a role for each column, in the same order: "rpm", "boost", "timing", "knock",
    /// "af", "load", "throttle" or "coolant", or "" for a column with none</returns>
    public static string[] Assign(IReadOnlyList<string> names, KnockSettings knockSettings)
    {
        var roles = new string[names.Count];
        Array.Fill(roles, "");

        // Each of these has a best match, then something that will do if that wasn't logged. The
        // looser ones leave out names that are close but measure something else.
        GiveRole(roles, names, "rpm", name => Has(name, "Engine Speed"));
        GiveRole(roles, names, "rpm", name => Has(name, "RPM") && !HasAny(name, "Target", "Idle"));
        GiveRole(roles, names, "knock", knockSettings.FallsOnKnock);

        GiveRole(roles, names, "boost", name => Has(name, "Manifold Relative"));
        GiveRole(roles, names, "boost", name => Has(name, "Boost") && !HasAny(name, "Target", "Error", "Duty"));
        GiveRole(roles, names, "timing", name => Has(name, "Ignition Total Timing"));
        GiveRole(roles, names, "timing", name => Has(name, "Timing") && !Has(name, "Knock"));

        // Not "A/F Correction" or "A/F Learning": those aren't the mixture itself.
        GiveRole(roles, names, "af", name => Has(name, "A/F Sensor #1") && !HasAny(name, "Current", "Resistance"));
        GiveRole(roles, names, "af", name => (Has(name, "A/F Sensor") && !HasAny(name, "Current", "Resistance")) || Has(name, "Wideband") || Has(name, "AFR"));
        GiveRole(roles, names, "load", name => Has(name, "Engine Load"));
        GiveRole(roles, names, "throttle", name => Has(name, "Throttle Opening Angle"));
        GiveRole(roles, names, "throttle", name => HasAny(name, "Throttle", "Accelerator") && !HasAny(name, "Voltage", "Sensor", "Motor", "Duty", "Target"));
        GiveRole(roles, names, "coolant", name => Has(name, "Coolant"));
        return roles;
    }

    private static void GiveRole(string[] roles, IReadOnlyList<string> names, string role, Func<string, bool> fits)
    {
        if (roles.Contains(role))
        {
            return;
        }
        for (int i = 0; i < names.Count; i++)
        {
            if (roles[i] == "" && fits(names[i]))
            {
                roles[i] = role;
                return;
            }
        }
    }

    private static bool Has(string name, string text) => name.Contains(text, StringComparison.OrdinalIgnoreCase);

    private static bool HasAny(string name, params string[] texts) => texts.Any(text => Has(name, text));
}
