using Microsoft.Extensions.Logging;

namespace RomTrace.Core;

/// <summary>
/// One entry in the Cable list: a name to show, and how to connect through it.
/// </summary>
/// <param name="Open">
/// Connects through the cable. It's given where to log every packet sent and received, or null
/// to not log them.
/// </param>
/// <param name="IsSimulator">It's a pretend ECU, with no cable or driver that could get stuck.</param>
public sealed record Cable(string Name, Func<ILoggerFactory?, IEcuConnection> Open, bool IsSimulator = false);
