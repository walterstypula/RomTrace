# SSM Logger

A small Windows app that shows live data from a Subaru ECU over SSM (Subaru Select Monitor),
and can save it to CSV. Built on .NET 10.

## Running it

Open `SsmLogger.slnx` in Visual Studio and run **SsmLogger.App**, or:

```
dotnet run --project SsmLogger.App
```

The app is 32-bit (see [Cables](#cables)), so it needs the **x86** .NET 10 Desktop Runtime.

It also needs `logger.json`, the list of everything the ECU can log, which isn't included
here. Make it from RomRaider's logger definitions (see [Credits](#credits)) with the
LoggerXmlToJson tool, and put it in `.ssmlogger` in your home folder, or in another folder
you add in [Settings](#settings).

No car? Pick **Simulator (no car needed)** in the Cable list. It pretends to be an ECU.

1. Pick your cable and click **Connect**.
2. Tick the parameters you want.
3. Click **Start**. Values update live on screen.
4. Tick **Log to CSV file** whenever you want to save them, and untick it to stop. You can do
   this while values are updating. Each time you tick it, a new file starts in the log
   folder, named `ssmlog-<date>.csv`.

## Settings

**Settings...** says where SsmLogger finds things. It saves them in
`C:\Users\<you>\.ssmlogger\settings.json`, which you can also edit by hand.

| Setting                 | Default                               | Notes                                    |
|-------------------------|---------------------------------------|------------------------------------------|
| Log folder              | `Documents\SsmLogger`                 | **Open log folder** opens it.            |
| logger.json folders     | `C:\Users\<you>\.ssmlogger`           | Looked at in order. The first folder that has `logger.json` is used. |
| Device plugin folders   | `C:\Users\<you>\.ssmlogger\plugins`   | The plugins in all of them are loaded, when SsmLogger starts. If two folders have a plugin with the same name, the earlier folder's is used. |

In `settings.json`, a path can start with `~` for your home folder, or use environment
variables like `%USERPROFILE%`:

```json
{
  "logFolder": "D:\\Logs",
  "definitionFolders": [ "~\\.ssmlogger", "D:\\Definitions" ],
  "pluginFolders": [ "~\\.ssmlogger\\plugins" ]
}
```

A setting the file leaves out keeps its default.

## Cables

The Cable list shows:

- **COM ports**, for serial cables: a Tactrix OpenPort 1.3, or a generic KKL / VAG-COM cable.
- **J2534 devices**, for pass-thru cables like the Tactrix OpenPort 2.0. These are found
  through the registry entries their driver installers create (`PassThruSupport.04.04`).
- **The simulator.**

Most J2534 drivers are 32-bit DLLs, and a 64-bit program can't load a 32-bit DLL. That's
why `SsmLogger.App` is built as x86. Windows also shows a 32-bit program only the 32-bit
drivers, so the list only offers drivers the app can actually load.

## External devices (plugins)

Values from other devices, like a wideband O2 controller on its own USB or serial adapter,
can be shown and logged next to the ECU's. SsmLogger has no devices built in: each one is a
plugin DLL, installed in a folder of its own in a plugin folder (see [Settings](#settings)):

```
C:\Users\<you>\.ssmlogger\plugins\MyWideband\MyWideband.dll
```

Then, in the **Device** row:

1. Pick the device and the COM port its adapter is on, and click **Connect device**.
2. Its values appear in the parameter list, after the ECU's. Tick them like any other.
3. Click **Start**. A value with no recent reading from the device shows blank, and is left
   empty in the CSV file.

A device works without the ECU too: connect just the device and click **Start**.

To write a plugin, see [SsmLogger.PluginApi/README.md](SsmLogger.PluginApi/README.md).

## Projects

| Project           | What it is                                                             |
|-------------------|------------------------------------------------------------------------|
| `SsmLogger.Core`  | Everything about SSM and logging. No UI code.                          |
| `SsmLogger.App`   | The Windows Forms window.                                              |
| `SsmLogger.Tests` | xUnit tests. They run without a car or a cable.                        |
| `SsmLogger.PluginApi` | What an external device plugin builds against: `IExternalDataSource`. See [SsmLogger.PluginApi/README.md](SsmLogger.PluginApi/README.md). |
| `SsmLogger.TestPlugin` | A pretend device plugin for the tests. Not shipped with the app.  |
| `J2534`           | Talks to J2534 cable drivers. Knows nothing about SSM, so it can be copied into other projects. See [J2534/README.md](J2534/README.md). |
| `J2534.Tests`     | Tests for the J2534 library.                                           |

## Where to look in SsmLogger.Core

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `SsmPacket.cs`              | Builds request packets and reads the ECU's responses.                |
| `IEcuConnection.cs`         | What every kind of cable can do: identify the ECU, read addresses.   |
| `SerialEcuConnection.cs`    | Sends packets through a COM port at 4800 baud.                       |
| `J2534EcuConnection.cs`     | Sends packets through a J2534 cable, using the `J2534` library.      |
| `SimulatedEcuConnection.cs` | A fake ECU for testing at your desk.                                 |
| `ParameterDatabase.cs`      | Reads `logger.json` to find out what can be logged and where it is.  |
| `ILogParameter.cs`          | Anything you can tick and log: an ECU parameter or a device value.   |
| `Parameter.cs`              | One value from the ECU, and how to turn raw bytes into a real number. |
| `DeviceParameter.cs`        | One value from an external device plugin.                           |
| `PluginLoader.cs`           | Loads device plugins from the plugin folders.                       |
| `AppSettings.cs`            | The settings: where logger.json, plugins and log files are.          |
| `ExpressionEvaluator.cs`    | Works out formulas from logger.json, like `32+9*(x-40)/5`.           |
| `LiveDataReader.cs`         | The background read loop. **Read this one first.**                   |
| `CsvLogWriter.cs`           | Writes the CSV file while logging is on.                             |

## How the window stays responsive

Talking to the ECU is slow: each request takes 50-200 ms at 4800 baud. If the UI thread
did that work, the window would freeze. So:

- `LiveDataReader.RunAsync` runs the read loop on a background thread with `Task.Run`.
- Each row goes back to the window through `IProgress<LogRow>`. The window creates a
  `Progress<LogRow>`, which always calls back on the UI thread, so it's safe to update
  controls there.
- The window also writes the CSV file in that same callback. Because the file and the
  **Log to CSV file** checkbox are only used on the UI thread, logging can be switched on
  and off at any time without any locks.
- **Stop** cancels a `CancellationToken`. The loop sees it and finishes after the current
  row, and the window closes the CSV file if one is open.
- Connecting does the same thing on a smaller scale: `await Task.Run(...)` for each slow step.

Rule of thumb: code inside `Task.Run` must never touch a control. Code after an `await`
in a button click handler is back on the UI thread and can.

## Not supported (yet)

- Calculated parameters (the ones in logger.json with `depends`, like Injector Duty Cycle).
- J2534 drivers older than version 04.04 (the ones without `PassThruOpen`).
- Any particular external device (PLX, LM-1...). The plugin interface is there, but no
  plugins are written yet.

## Credits

### Inspiration: Lumberjack, by Nate Waddoups

SsmLogger is inspired by Lumberjack, the SSM data logger in Nate Waddoups' C# SSM library
and utilities: [natewaddoups/SSM](https://github.com/natewaddoups/SSM) (also at
[LegacyNsfw/SSM](https://github.com/LegacyNsfw/SSM)). SsmLogger is a new program, written
from scratch for .NET 10 with its own design, but Lumberjack's source was open for reference
while it was written. To be specific:

- No code from the SSM project is used here.
- The J2534 settings in `J2534EcuConnection.cs` (`P1Max` 2, `P3Min` 0, `P4Min` 0 and
  `Loopback` 1) are the ones the SSM project's J2534 library uses (in its
  `J2534/PassThruChannel.cs`).

The SSM project doesn't include a license.

### Parameter definitions: RomRaider

What SsmLogger can log, and how, comes from [RomRaider](https://www.romraider.com)
([source](https://github.com/RomRaider/RomRaider)), the open-source Subaru tuning and logging
suite, licensed under the GPL v2. Its logger definitions list each parameter's address and
formula, and which bit of the ECU's init data says the ECU supports it. Newer definitions are
maintained by the community in [Merp/SubaruDefs](https://github.com/Merp/SubaruDefs).

None of that data is in this repo. You convert the definitions to `logger.json` yourself with
the LoggerXmlToJson tool, and the tests use `SsmLogger.Tests\TestData\sample-logger.json`, a
tiny hand-written file in the same format.

Thanks to both projects, and to the RomRaider community, for the years of reverse-engineering
that made the SSM protocol and these definitions public.
