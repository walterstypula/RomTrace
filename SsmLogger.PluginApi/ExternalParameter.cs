namespace SsmLogger.PluginApi;

/// <summary>
/// One value an external device supplies, like "Wideband AFR" in "AFR".
/// </summary>
/// <remarks>
/// It shows up in SsmLogger's parameter list next to the ECU's parameters, and is shown
/// live and logged to CSV the same way.
/// </remarks>
/// <param name="Id">Identifies the value to its device, e.g. "afr". Unique within the device.</param>
/// <param name="Name">What the user sees, e.g. "Wideband AFR".</param>
/// <param name="Units">e.g. "AFR" or "C".</param>
/// <param name="Format">.NET number format for showing and logging the value, e.g. "0.00".</param>
public sealed record ExternalParameter(string Id, string Name, string Units, string Format = "0.00");
