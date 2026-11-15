# J2534

A small C# wrapper for J2534 (version 04.04) pass-thru cable drivers, like the one that
comes with the Tactrix OpenPort 2.0. It has no dependencies and knows nothing about any
particular car protocol, so you can copy this folder into any .NET 10 project whose licence
works with the GPL: it's under the same licence as RomTrace, the GPL, version 2 or later
(see LICENSE at the top of the repository).

## Using it

```csharp
using J2534;

// Find the installed drivers (from the registry entries their installers create).
PassThruDevice device = PassThruDevice.FindInstalled().First(d => d.Protocols.Contains("ISO9141"));

using var api = new PassThruApi(device.LibraryPath);
uint deviceId = api.Open();

// For example, ask a Subaru ECU to identify itself, using SSM over ISO 9141 at 4800 baud.
uint channelId = api.Connect(deviceId, Protocol.Iso9141, ConnectFlags.Iso9141NoChecksum, baudRate: 4800);
api.StartPassAllFilter(channelId, Protocol.Iso9141); // a new channel receives nothing until a filter allows it

api.WriteMessage(channelId, Protocol.Iso9141, [0x80, 0x10, 0xF0, 0x01, 0xBF, 0x40], timeoutMs: 1000);
PassThruMsg reply = api.ReadMessage(channelId, timeoutMs: 1000); // throws TimeoutException if nothing arrives
Console.WriteLine(Convert.ToHexString(reply.GetData()));

api.Disconnect(channelId);
api.Close(deviceId);
```

## What's here

| File                | What it is                                                                  |
|---------------------|-----------------------------------------------------------------------------|
| `PassThruApi.cs`    | Loads a driver DLL and calls its functions. Throws if the driver reports an error. |
| `PassThruDevice.cs` | Finds the drivers installed on this PC.                                    |
| `PassThruMsg.cs`    | One message to or from the cable (`PASSTHRU_MSG`).                          |
| `SConfig.cs`        | One channel setting, for `SetConfig` (`SCONFIG`).                           |
| `Constants.cs`      | Protocol IDs, flags, and setting numbers from the standard.                 |

Only the functions most programs need are wrapped: open, connect, read, write, a pass-all
filter, `SET_CONFIG`, and `CLEAR_RX_BUFFER`. To add another, copy the pattern in
`PassThruApi.cs`: declare a delegate matching the C function, then load it with `GetFunction`.

## 32-bit vs 64-bit

Most J2534 drivers are 32-bit DLLs, and a 64-bit program can't load a 32-bit DLL. If your
cable's driver is 32-bit, build your program as x86 (`<PlatformTarget>x86</PlatformTarget>`).
`PassThruDevice.FindInstalled` only returns drivers that match your program, because Windows
gives 32-bit and 64-bit programs separate registry lists.

The tests are in `J2534.Tests`. Take that folder too if you want them.
