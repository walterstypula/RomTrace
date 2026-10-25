namespace SsmLogger.Core;

/// <summary>
/// Something the user can tick, watch live and log: a <see cref="Parameter"/> read from the
/// ECU, or a <see cref="DeviceParameter"/> from an external device.
/// </summary>
public interface ILogParameter
{
    string Name { get; }        // e.g. "Engine Speed"
    string Units { get; }       // e.g. "rpm"
    string DisplayName { get; } // e.g. "Engine Speed (rpm)", the CSV column header

    /// <summary>
    /// The value as text, for the screen and the CSV file. NaN means "no value" and comes out as "".
    /// </summary>
    string FormatValue(double value);
}
