using System.Globalization;
using SsmLogger.PluginApi;

namespace SsmLogger.Core;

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

    public string FormatValue(double value) =>
        double.IsNaN(value) ? "" : value.ToString(Info.Format, CultureInfo.InvariantCulture);

    // The parameter list calls ToString. Saying which device it's from tells it apart from the ECU's values.
    public override string ToString() => $"{DisplayName} - {Device.Name}";
}
