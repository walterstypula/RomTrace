# SSM Logger

A small app that shows live data from a Subaru ECU over SSM (Subaru Select Monitor), and can
save it to CSV. It runs on Windows, macOS and Linux. Built on .NET 10.

SsmLogger is a small web server on your own computer, and its window is a page in your
browser. Only your computer can reach it.

## Running it

Open `SsmLogger.slnx` in Visual Studio and run **SsmLogger.Web**, or:

```
dotnet run --project src/SsmLogger.Web
```

It opens `http://localhost:5280/` in your browser (`dotnet run --project src/SsmLogger.Web -- --no-browser` stops that). Running it
again while it's running just opens the page. **Quit** on the page, or Ctrl+C, stops it.

On Windows it's 32-bit (see [Cables](#cables)), so it needs the **x86** .NET 10 Runtime
(ASP.NET Core). On macOS and Linux it runs as usual.

It also needs `logger.json`, the list of everything the ECU can log, which isn't included
here. Make it from RomRaider's logger definitions (see [Credits](#credits)) with the
LoggerXmlToJson tool, and put it in `.ssmlogger` in your home folder, or in another folder
you add in [Settings](#settings).

No car? Pick **Simulator (no car needed)** in the Cable list. It pretends to be an ECU. It's
there in a Debug build; in a Release build, turn it on with `"showSimulator": true` in
[settings.json](#settings).

1. Pick your cable and click **Connect**.
2. Tick the parameters you want. Their values update live on screen straight away. You can
   tick and untick parameters at any time. A value that comes in more than one units, like a
   temperature in C and F, is one row: pick the units from its list, even while it's ticked.
   **Ticked only** hides the rest. **Tiles** shows
   the values as big tiles instead of a table, and **Gauges** as round dials. A dial's scale
   comes from logger.json when it gives one; otherwise it runs from the lowest to the highest
   value seen. Each value shows its lowest and highest since the ticks or units last changed;
   **Reset min/max** starts them again. The page keeps them, so reloading it starts them
   again too, and each browser tab has its own.
3. Turn on **Log to CSV file** whenever you want to save them, and turn it off to stop. Each
   time you turn it on, a new file starts in the log folder, named `ssmlog-<date>.csv`, and
   **● REC** shows while it's written. A CSV file's columns can't change, so changing the
   ticks while logging also starts a new file. The status line says where each file was saved.

The page follows your computer's light or dark setting. **Light** and **Dark** in the top bar
choose one instead, and **System** follows the computer again. The browser remembers your
choice, and whether you picked Table, Tiles or Gauges.

If the ECU stops answering, SsmLogger stops reading and disconnects from it. Click **Connect**
to carry on: the same parameters are still ticked.

## Profiles

A profile is a list of ticked parameters you save, like "Track day", so you don't tick it all
again:

- **Save to profile...** saves what's ticked now. Picking one in the **Profile** list ticks
  what it has. Saving and deleting are the only ways a profile changes: ticking things
  afterwards doesn't. **Delete** deletes the one shown in the list. Names ignore capitals:
  "track day" is the same profile as "Track day".
- **SsmLogger starts with the profile you used last** (loaded or saved last). After that, what
  you tick stays ticked while SsmLogger runs, through disconnects and reconnects, until you
  pick a profile. Ticks you didn't save to a profile are gone when SsmLogger closes.
- **A profile works on any car.** Parameters are matched by their logger.json ID, not their
  address, so one that's at a different address on another car's ROM is still ticked, and read
  from the right address. Connecting to an ECU unticks any ECU parameter it doesn't have, and
  loading a profile leaves those unticked; the profile keeps them, for a car that has them.
  With no ECU connected, ECU ticks are kept for when one is.
- **Device values stay ticked** when the device's adapter comes back on a different COM port.

They're JSON files in `.ssmlogger/profiles` in your home folder, one per profile, and
`last-used.txt`, which names the profile SsmLogger starts with.

## Settings

**Settings...** says where SsmLogger finds things. It saves them in `.ssmlogger/settings.json`
in your home folder (`C:\Users\<you>` on Windows, `~` on macOS and Linux), which you can also
edit by hand.

| Setting                 | Default                               | Notes                                    |
|-------------------------|---------------------------------------|------------------------------------------|
| Log folder              | `Documents\SsmLogger`                 | **Open log folder** opens it.            |
| logger.json folders     | `C:\Users\<you>\.ssmlogger`           | Looked at in order. The first folder that has `logger.json` is used. |
| Device plugin folders   | `C:\Users\<you>\.ssmlogger\plugins`   | The plugins in all of them are loaded, when SsmLogger starts. If two folders have a plugin with the same name, the earlier folder's is used. |
| Fast polling            | On                                    | One request, then the ECU keeps sending fresh values by itself: several times faster than asking for each row. Turn it off if your ECU has trouble with it. |

In `settings.json`, a path can start with `~` for your home folder, or use environment
variables like `%USERPROFILE%`:

```json
{
  "logFolder": "D:\\Logs",
  "definitionFolders": [ "~\\.ssmlogger", "D:\\Definitions" ],
  "pluginFolders": [ "~\\.ssmlogger\\plugins" ],
  "fastPolling": true,
  "showSimulator": false,
  "logRawPackets": false
}
```

A setting the file leaves out keeps its default. Two are only in the file, not in the Settings
window. You can edit them while SsmLogger is running: click **Refresh** to use the change
(**Save** in the Settings window does too, and keeps them as the file has them).

| Setting         | Default                          | Notes                                        |
|-----------------|----------------------------------|----------------------------------------------|
| `showSimulator` | On in a Debug build, off in a Release build | Offer the simulator in the Cable list. |
| `logRawPackets` | Off                              | Write the packets to and from the ECU to the [application log](#application-log), in hex. J2534 cables log whole packets. Serial cables log what's sent and the data from good answers; a bad answer's bytes are in the warning about it. It writes a lot, so turn it on only while chasing a cable or ECU problem. Used from the next Connect. |

## Application log

SsmLogger keeps a log of what it did and what went wrong, to help work out problems:
`.ssmlogger/applicationlogs` in your home folder, one file a day (`ssmlogger-<date>.log`), kept
for two weeks. Every error the page shows is in it, with the details behind it. (These aren't
the CSV log files of live values: those go in the log folder.)

SsmLogger.Core and SsmLogger.Session write to the standard .NET `ILogger`. SsmLogger.Web
sends that to the file with [Serilog](https://serilog.net).

## Cables

The Cable list shows:

- **Serial ports**, for serial cables: a Tactrix OpenPort 1.3, or a generic KKL / VAG-COM
  cable. `COM3` on Windows, `/dev/ttyUSB0` and the like on Linux and macOS.
- **J2534 devices** (Windows only), for pass-thru cables like the Tactrix OpenPort 2.0.
  These are found through the registry entries their driver installers create
  (`PassThruSupport.04.04`).
- **The simulator.**

Most J2534 drivers are 32-bit DLLs, and a 64-bit program can't load a 32-bit DLL. That's
why SsmLogger is built as x86 on Windows. Windows also shows a 32-bit program only the
32-bit drivers, so the list only offers drivers SsmLogger can actually load.

## External devices (plugins)

Values from other devices, like a wideband O2 controller on its own USB or serial adapter,
can be shown and logged next to the ECU's. SsmLogger has no devices built in: each one is a
plugin DLL, installed in a folder of its own in a plugin folder (see [Settings](#settings)):

```
C:\Users\<you>\.ssmlogger\plugins\MyWideband\MyWideband.dll
```

Then, in the **Device** row:

1. Pick the device and the COM port its adapter is on, and click **Connect device**.
2. Its values appear in the parameter list, after the ECU's. Tick them like any other. A
   value with no recent reading from the device shows blank, and is left empty in the CSV file.

A device works without the ECU too: connect just the device and tick its values.

To write a plugin, see [src/SsmLogger.PluginApi/README.md](src/SsmLogger.PluginApi/README.md).

## Projects

The app's projects are in `src`. The test projects, and the pretend plugin they use, are in
`tests`. `SsmLogger.slnx` has them all.

| Project           | What it is                                                             |
|-------------------|------------------------------------------------------------------------|
| `SsmLogger.Core`  | Talks to the ECU and devices: connects, sends requests, reads values. No UI code. |
| `SsmLogger.Session` | What the app does (connect, tick, read, log to CSV, settings, profiles), without the UI. Uses Core and Profiles. |
| `SsmLogger.Web`   | The web server and the page (`wwwroot`: plain HTML, CSS and JavaScript). Uses Session. |
| `SsmLogger.Tests` | xUnit tests for Core and Session. They run without a car or a cable.   |
| `SsmLogger.Web.Tests` | Tests for the web server's WebSocket hub. 32-bit on Windows, like SsmLogger.Web. |
| `SsmLogger.Profiles` | Saves and loads profiles: lists of ticked parameters.              |
| `SsmLogger.Profiles.Tests` | Tests for the profiles.                                       |
| `SsmLogger.PluginApi` | What an external device plugin builds against: `IExternalDataSource`. See [src/SsmLogger.PluginApi/README.md](src/SsmLogger.PluginApi/README.md). |
| `SsmLogger.TestPlugin` | A pretend device plugin for the tests. Not shipped with the app.  |
| `J2534`           | Talks to J2534 cable drivers. Knows nothing about SSM, so it can be copied into other projects. See [src/J2534/README.md](src/J2534/README.md). |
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
| `ExpressionEvaluator.cs`    | Works out formulas from logger.json, like `32+9*(x-40)/5`.           |
| `LiveDataReader.cs`         | The background read loop. **Read this one first.**                   |

## Where to look in SsmLogger.Session

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `LoggerSession.cs`          | Everything the app does (connect, tick, read, log), without the UI. |
| `UiMessages.cs`             | The commands the page sends, and the messages it gets back.          |
| `AppSettings.cs`            | The settings: where logger.json, plugins and log files are.          |
| `CsvLogWriter.cs`           | Writes the CSV file while logging is on.                             |

## How the page and SsmLogger talk

The page (`src/SsmLogger.Web/wwwroot`) does nothing itself. `app.js` starts it, and each part of the
page has a JavaScript module of its own, like `parameters.js` and `gauges.js`. It sends what the user does to
SsmLogger as JSON over a WebSocket, like `{ "type": "connect", "cable": "COM3" }`, and draws
whatever SsmLogger sends back:

- a **state** message with everything on screen, whenever any of it changes,
- a **row** message for each row of live values,
- an **error** message when something goes wrong.

`LoggerSession` handles the commands, one at a time. `ClientHub` passes messages between it
and every open page, so two tabs show the same thing.

Talking to the ECU is slow: each request takes 50-200 ms at 4800 baud. Fast polling (on by
default) sends the request once, and then the ECU keeps sending fresh answers by itself, so
only the answers use the wire. Even so:

- `LiveDataReader.RunAsync` runs the read loop on a background thread with `Task.Run`.
- Each row goes to `LoggerSession` on that thread. It writes the row to the CSV file, if
  logging is on, and sends it to the page. The log file has a lock, because commands can
  switch logging on and off while rows arrive.
- SsmLogger reads whenever something is connected and ticked. When the ticks change, or the
  connection it reads from is closed, the session cancels a `CancellationToken`. The loop
  sees it and finishes after the current row, and the session closes the CSV file if one is
  open. Then, if anything is still ticked, it starts a new loop for the new ticks.
- Connecting does the same thing on a smaller scale: `await Task.Run(...)` for each slow step.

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
the LoggerXmlToJson tool, and the tests use `tests\SsmLogger.Tests\TestData\sample-logger.json`, a
tiny hand-written file in the same format.

Thanks to both projects, and to the RomRaider community, for the years of reverse-engineering
that made the SSM protocol and these definitions public.
