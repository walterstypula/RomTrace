using Microsoft.Extensions.Logging;

namespace RomTrace.Core;

/// <summary>
/// One entry in the Cable list: a name to show, and how to connect through it.
/// </summary>
/// <param name="Open">
/// Connects through the cable. It's given where to log every packet sent and received, or null
/// to not log them.
/// </param>
public sealed record Cable(string Name, Func<ILoggerFactory?, IEcuConnection> Open);
