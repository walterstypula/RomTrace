using System.Globalization;
using RomTrace.PluginApi;

namespace RomTrace.Core;

/// <summary>
/// A value from an external device plugin, ready to tick, show and log like an ECU parameter.
/// </summary>
/// <param name="Device">The connected device that supplies it.</param>
/// <param name="Info">What the device says about the value: its id, name, units and format.</param>
public sealed record DeviceParameter(IExternalDataSource Device, ExternalParameter Info) : ILogParameter
{
    public string Name => Info.Name;

    public string Units => Info.Units;

    public string DisplayName => $"{Name} ({Units})";

    /// <summary>
    /// The device's latest reading, or NaN if it doesn't have a recent one.
    /// </summary>
    public double ReadLatestValue()
    {
        try
        {
            return Device.GetLatestValue(Info.Id) ?? double.NaN;
        }
        catch (Exception)
        {
            // A plugin bug or an unplugged adapter mustn't stop the ECU log. The value just goes blank.
            return double.NaN;
        }
    }

    // A plain format, for when the plugin's own can't show a number with decimals.
    private const string PlainFormat = "0.##";

    // Worked out once, so a bad format can't stop the reading on every row.
    private readonly string _format = UsableFormat(Info.Format);

    public string FormatValue(double value) =>
        double.IsNaN(value) ? "" : value.ToString(_format, CultureInfo.InvariantCulture);

    /// <summary>
    /// False if the plugin's format couldn't be used, so a plain one is used instead.
    /// </summary>
    public bool UsesItsOwnFormat => _format == Info.Format;

    // The plugin's format if it works, or a plain one. "D1" and "X2", say, are for whole numbers
    // only, and would fail for every value. A plain format, not leaving the value out: the user
    // can't change a plugin, but would still want its values. (A bad format in logger.json can
    // be put right, so those parameters are left out until it is.)
    private static string UsableFormat(string format)
    {
        try
        {
            1234.5.ToString(format, CultureInfo.InvariantCulture);
            return format;
        }
        catch (FormatException)
        {
            return PlainFormat;
        }
    }

    // The parameter list calls ToString. Saying which device it's from tells it apart from the ECU's values.
    public override string ToString() => $"{DisplayName} - {Device.Name}";
}
