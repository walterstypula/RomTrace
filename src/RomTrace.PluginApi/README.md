# Writing an external device plugin

RomTrace can show and log values from devices other than the ECU, like a wideband O2
controller or an EGT box on a USB or serial adapter of its own. It has no devices built in:
each one is a plugin, a DLL with a class that implements `IExternalDataSource`. This project
holds that interface and `ExternalParameter`, and nothing else.

The comments in [`IExternalDataSource.cs`](IExternalDataSource.cs) say exactly when RomTrace
calls what. In short:

| Member              | What RomTrace does with it                                              |
|---------------------|--------------------------------------------------------------------------|
| constructor         | Creates one at startup to read `Name`, then disposes it. Keep it quick.  |
| `Name`              | Shown in the **Device** list.                                            |
| `Connect(portName)` | Called on a background thread when the user clicks **Connect device**.   |
| `Parameters`        | Read after `Connect`. These values join the parameter list.              |
| `GetLatestValue(id)`| Called for each ticked value, once per row, many times a second.         |
| `Dispose()`         | Closes the port. Also called on a device that never connected.           |

## The rules

- A **public** class with a **public constructor that takes no parameters**. Don't open
  anything in the constructor.
- `Connect` blocks until the device is connected, and throws if it isn't there. RomTrace
  gives up on it after 20 seconds. The user sees the exception's message, so make it say what
  went wrong.
- `GetLatestValue` returns straight away, from values you've already read. Return null when
  there's no recent reading (the value shows blank, and is left empty in the CSV file).
  Don't throw; if it does, RomTrace treats that as null.
- `GetLatestValue` runs on RomTrace's reading thread while your own thread is updating the
  values, so guard them with a lock.
- Each `ExternalParameter.Id` is unique within the device.
- Keep the device's `Name` and each `Id` the same between versions: profiles save ticks by them.

## The project file

Copy this. [`RomTrace.TestPlugin`](../../tests/RomTrace.TestPlugin) is a working (pretend)
plugin set up the same way, which the tests load.

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <!-- Copies the DLLs the plugin needs into its output folder, so RomTrace can load them too. -->
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="System.IO.Ports" Version="10.0.13" />

    <!--
      Build against the plugin API, but use RomTrace's own copy of it at run time.
      Change the path to where RomTrace.PluginApi.csproj is on your computer.
    -->
    <ProjectReference Include="..\..\src\RomTrace.PluginApi\RomTrace.PluginApi.csproj">
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
  </ItemGroup>

</Project>
```

RomTrace is a 32-bit (x86) program. A plugin built as above runs as either, but any native
DLL it uses must be 32-bit.

## A skeleton

The usual shape: `Connect` opens the port and starts a thread that reads the device and
keeps the latest value. `ReadOnePacket` stands for your device's own protocol; every device
is different.

```csharp
using System.IO.Ports;
using RomTrace.PluginApi;

namespace MyWideband;

public sealed class MyWidebandDevice : IExternalDataSource
{
    private readonly object _lock = new();
    private SerialPort? _port;
    private double? _afr;       // the latest reading
    private DateTime _afrTime;  // when it arrived

    public string Name => "My Wideband";

    public IReadOnlyList<ExternalParameter> Parameters { get; } =
        [new ExternalParameter("afr", "Wideband AFR", "AFR", "0.00")];

    public void Connect(string portName)
    {
        _port = new SerialPort(portName, 19200) { ReadTimeout = 1000 };
        _port.Open();
        new Thread(ReadLoop) { IsBackground = true }.Start();
    }

    public double? GetLatestValue(string parameterId)
    {
        lock (_lock)
        {
            // More than a second old means the device has stopped sending: show nothing rather than an old value.
            bool recent = DateTime.UtcNow - _afrTime < TimeSpan.FromSeconds(1);
            return parameterId == "afr" && recent ? _afr : null;
        }
    }

    public void Dispose() => _port?.Dispose(); // closing the port ends ReadLoop

    private void ReadLoop()
    {
        while (_port is { IsOpen: true })
        {
            try
            {
                double afr = ReadOnePacket(_port); // your device's protocol goes here
                lock (_lock)
                {
                    _afr = afr;
                    _afrTime = DateTime.UtcNow;
                }
            }
            catch (TimeoutException)
            {
                // Nothing for a second. GetLatestValue returns null meanwhile; keep trying.
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
            {
                return; // the port was closed by Dispose, or the adapter was unplugged
            }
        }
    }
}
```

## Installing it

Build it, and copy everything in its output folder (e.g. `bin\Release\net10.0`) into a
folder named after the DLL in one of RomTrace's plugin folders. By default that's
`.romtrace\plugins` in your home folder; the gear button in RomTrace (Settings) can add others.

```
C:\Users\<you>\.romtrace\plugins\MyWideband\MyWideband.dll
C:\Users\<you>\.romtrace\plugins\MyWideband\MyWideband.deps.json
C:\Users\<you>\.romtrace\plugins\MyWideband\System.IO.Ports.dll
...
```

RomTrace loads plugins when it starts. Each one gets an `AssemblyLoadContext` of its own, so
two plugins can use different versions of the same library. If a plugin can't be loaded,
RomTrace says why in a message at startup, and carries on without it.

If `IExternalDataSource` ever changes, plugins built against the old version need rebuilding.
