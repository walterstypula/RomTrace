namespace SsmLogger.PluginApi;

/// <summary>
/// A device other than the ECU with values worth logging next to the ECU's: a wideband O2
/// controller, an EGT box, a pressure sensor... usually on a USB or serial adapter of its own.
/// </summary>
/// <remarks>
/// SsmLogger has no devices built in. Each one is a plugin: a public class implementing this
/// interface, in a DLL that SsmLogger loads from its plugin folders (by default .ssmlogger\plugins
/// in the user's home folder). README.md says how to build one.
///
/// What SsmLogger does with it:
///
/// 1. At startup it creates one with the public parameterless constructor, just to show
///    <see cref="Name"/> in the Device list, and disposes it. So keep the constructor quick
///    and don't open anything in it.
/// 2. When the user picks the device and a COM port and clicks "Connect device", SsmLogger
///    creates a new one and calls <see cref="Connect"/> on a background thread.
/// 3. The values in <see cref="Parameters"/> appear in the parameter list, next to the ECU's.
/// 4. While showing or logging values, SsmLogger calls <see cref="GetLatestValue"/> for each
///    ticked value once per row. The device sends data at its own pace, so the usual design
///    is to read the port on a thread of your own (or in SerialPort.DataReceived), and keep
///    the latest value of each parameter for GetLatestValue to return.
/// 5. <see cref="IDisposable.Dispose"/> closes the port. It's also called on a device that
///    was never connected.
///
/// Threading: GetLatestValue runs on SsmLogger's reading thread while your own thread updates
/// the values, so store them in a way that's safe for that (a lock is the simplest).
/// </remarks>
public interface IExternalDataSource : IDisposable
{
    /// <summary>
    /// The name in the Device list, e.g. "Innovate LC-2".
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Opens the device on a port, e.g. "COM5", and starts reading. Blocks until it's
    /// connected, and throws if the device doesn't answer. SsmLogger shows the exception's
    /// message to the user, so make it say what went wrong.
    /// </summary>
    void Connect(string portName);

    /// <summary>
    /// The values this device supplies. SsmLogger reads this after <see cref="Connect"/>,
    /// so it can depend on what the device reports about itself.
    /// </summary>
    IReadOnlyList<ExternalParameter> Parameters { get; }

    /// <summary>
    /// The most recent reading of one of the <see cref="Parameters"/>, by its Id, or null if
    /// there isn't a recent one (nothing received yet, or the device stopped sending).
    /// </summary>
    /// <remarks>
    /// Called many times a second, so return straight away: never wait for the device here.
    /// Don't throw either. If it does, SsmLogger treats that as null and carries on logging.
    /// </remarks>
    double? GetLatestValue(string parameterId);
}
