# RomTrace

Shows and records live data from a Subaru ECU over SSM (Subaru Select Monitor), and edits the tables in its
ROM. It runs on Windows, macOS and Linux. Built on .NET 10.

RomTrace is a small web server on your own computer, and its window is a page in your browser. Only your
computer can reach it.

## How to use it

- **[User guide](docs/USER-GUIDE.md)**: install it, log, and work on ROMs.
- **[Live tuning guide](docs/LIVE-TUNING.md)**: change tables while the engine runs, how the patch works, and its risks.
- **[AI agent guide](docs/AI-AGENT.md)**: let an agent like Claude read your logs and ROMs.

The rest of this page is for running it from the source code, and for working on it.

## Running it

Open `RomTrace.slnx` in Visual Studio and run **RomTrace.Web**, or:

```
dotnet run --project src/RomTrace.Web
```

It opens `http://localhost:5280/` in your browser (`dotnet run --project src/RomTrace.Web -- --no-browser` stops that). Running it
again while it's running just opens the page. The **Off** button at the bottom of the rail on the left of the page, or
Ctrl+C, stops it.

On Windows it's 32-bit (see [Cables](docs/USER-GUIDE.md#cables)), so it needs the **x86** .NET 10 Runtime
(ASP.NET Core). On macOS and Linux it runs as usual. Or use a
[release package](docs/USER-GUIDE.md#install-it), which needs no .NET installed.

It also needs data that isn't included here: see [What you need](docs/USER-GUIDE.md#what-you-need). With no
car, use the [Simulator](docs/USER-GUIDE.md#try-it-without-a-car). It's on in a Debug build, and off in a Release one.

## Making a release

On Windows:

```
.\build.ps1 -Version 1.2.0
```

On macOS or Linux, with PowerShell 7 installed:

```
pwsh ./build.ps1 -Version 1.2.0
```

It runs the tests, then makes these in `artifacts/1.2.0`:

- a package for each system: `win-x86` (a .zip), and `osx-x64`, `osx-arm64`, `linux-x64` and
  `linux-arm64` (each a .tar.gz, so the programs stay runnable);
- `RomTrace-1.2.0-source.zip`, the source code of the commit it was built from;
- `SHA256SUMS.txt`, each file's checksum. It's written last, so a folder without it isn't a
  finished release.

It needs the .NET 10 SDK and git. It stops if anything is uncommitted, so the source always
matches the programs. `Get-Help .\build.ps1` lists the other options, like building for one
system only.

If Windows says running scripts is disabled, allow your own scripts once with
`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`. If the script came in a downloaded
source zip, clear its download mark too: `Unblock-File .\build.ps1`.

## Application log

RomTrace.Core, RomTrace.Session, RomTrace.RomEditor and RomTrace.Replay write to the standard .NET
`ILogger`. RomTrace.Web sends that to a file in `.romtrace/applicationlogs` with [Serilog](https://serilog.net).

## Projects

Before adding a project or a feature, read [the design rules](https://github.com/walterstypula/RomTrace/blob/main/docs/DESIGN-RULES.md): how the projects
are kept apart.

The app's projects are in `src`. The test projects, and the pretend plugin they use, are in
`tests`. `RomTrace.slnx` has them all, in solution folders by what they do
(AiAgent, Patching, RomEditor and so on), each with its tests. Put a new project in the folder it fits.

| Project           | What it is                                                             |
|-------------------|------------------------------------------------------------------------|
| `RomTrace.Core`   | Talks to the ECU and devices: connects, sends requests, reads values. No UI code. |
| `RomTrace.Cables.J2534` | Finds J2534 cables and talks to the ECU through them (Windows only). Any other kind of cable that isn't for every computer gets a project of its own too. Uses Core and J2534. |
| `RomTrace.Session` | What the app does (connect, tick, read, log to CSV, settings, profiles), without the UI. Uses Core, Settings, Profiles and Trace. |
| `RomTrace.Settings` | Reads and saves the settings (`settings.json`): where logger.json, plugins, ECU definitions and log files are, the knock values, the colour theme and so on. In a project of its own, so a part can use the settings without everything else the app does. Uses Profiles and Trace. |
| `RomTrace.RomEditor` | The ROM editor: finds a ROM's definition, reads and changes its tables, fixes the checksums and saves it, and can save the open ROM's definition as RomTrace JSON. Knows no format of definition file: each format is a project of its own that it's given. No UI code. Uses Core, Profiles and Trace. |
| `RomTrace.Definitions.Json` | Reads and writes RomTrace's own JSON definition files. Uses RomEditor. |
| `RomTrace.Definitions.RomRaider` | Reads RomRaider's XML definition files. Uses RomEditor and Definitions.Xml. |
| `RomTrace.Definitions.EcuFlash` | Reads EcuFlash's XML definition files. Uses RomEditor and Definitions.Xml. |
| `RomTrace.Definitions.Xml` | What the XML definition formats share: opening a file safely (its size and nesting are checked), and reading numbers, with a message that says which line is wrong. Knows no format. Uses RomEditor. |
| `RomTrace.Definitions.Tests` | Tests for reading each format of definition file, with made-up files. |
| `RomTrace.Trace` | Follows the car across a ROM table from live values: where it is, the heat map, and where knock was heard. Also whether two ways of writing units match. Uses nothing else. |
| `RomTrace.Dialogs.Windows` | The Windows Open, Save and folder windows, through Windows' own functions. Uses RomEditor and Settings. |
| `RomTrace.Dialogs.Mac` | The macOS Open, Save and folder windows, through `osascript`. Uses RomEditor and Settings. |
| `RomTrace.Dialogs.Linux` | The Linux desktop's Open, Save and folder windows, through its file chooser portal over D-Bus. Its own project, as it's the only one that needs the Tmds.DBus.Protocol package. Web uses it only in a build for Linux, so the package isn't copied into the Windows and macOS builds. Uses RomEditor and Settings. |
| `RomTrace.Dialogs.Tests` | Tests for the macOS and Linux ones, that run on any computer. |
| `RomTrace.Trace.Tests` | Tests for the trace. |
| `RomTrace.Replay` | Replays and analyzes logs: reads a CSV log, plays it like a video, and finds pulls and knocks in it. No UI code. Uses Core and Trace. |
| `RomTrace.Replay.Tests` | Tests for the replay, with made-up logs. |
| `RomTrace.RomEditor.Tests` | Tests for the ROM editor, with a made-up ROM and definitions.  |
| `RomTrace.AgentRom` | What an AI agent can do with an open ROM: read its tables, change them, list the changes and save a copy, with the checks each change must pass. Also the switch that lets an agent work on the ROM open in RomTrace, and both ends of the link it does that through: a named pipe, or a socket file on macOS and Linux, for this user only. It can't reach the car: it uses no cable project. No UI code. Uses Profiles and RomEditor. |
| `RomTrace.AgentRom.Tests` | Tests for that switch and link, and for an agent's changes to the open ROM, with the ROM editor's made-up ROM. |
| `RomTrace.Mcp` | A program an AI agent's app starts, to let the agent read logs, see one on a ROM table, and read and change ROM tables (MCP, over standard input and output). It opens ROMs only from the folders named with `--rom-folder`, and the one open in RomTrace while the user lets it, and saves them only with `--allow-save`. It can't reach the car: it uses no cable project. Uses AgentRom, Settings, Profiles, Replay, RomEditor, Definitions.Json, Definitions.RomRaider and Definitions.EcuFlash. |
| `RomTrace.Mcp.Tests` | Tests for it, and for AgentRom on the agent's own copies, with made-up logs, ROMs and settings, and no agent. |
| `RomTrace.Web`    | The web server and the page (`wwwroot`: plain HTML, CSS and JavaScript). Uses Session, Settings, RomEditor, AgentRom, LiveTuning, PatchMaker, PatchMaker.Sh, PatchMaker.ShRunner, PatchDataFinder, Cables.J2534, Definitions.Json, Definitions.RomRaider, Definitions.EcuFlash, Replay, Dialogs.Windows and Dialogs.Mac, and Dialogs.Linux in a build for Linux. |
| `RomTrace.Tests` | xUnit tests for Core, Session, Settings and Cables.J2534. They run without a car or a cable. |
| `RomTrace.Web.Tests` | Tests for the web server's WebSocket hub, and for the AI agent's switch, live tuning, its patch and drafting its patch data file on the page. 32-bit on Windows, like RomTrace.Web. |
| `RomTrace.Profiles` | Saves and loads profiles: lists of ticked parameters. Also saves files so a power cut can't leave one half-written, which the settings, saved ROMs, the combined tables, drafted patch data files and definitions saved as JSON use too. |
| `RomTrace.Profiles.Tests` | Tests for the profiles.                                       |
| `RomTrace.PatchRecord` | Reads, writes and checks what a patch for live tuning leaves behind: its record in the ROM, and its marker in the ECU's RAM. Uses nothing else. |
| `RomTrace.PatchRecord.Tests` | Tests for it, with made-up bytes. |
| `RomTrace.LiveTuning` | Reads the copies of its tables that a patched ECU keeps in RAM, says which differ from the open ROM, and copies the car's values into the ROM when the user asks. Once the user turns writing on, it sends their changes to the car and checks that each was taken. Uses Core, PatchRecord and RomEditor. |
| `RomTrace.LiveTuning.Tests` | Tests for it, with a made-up patched ROM, and a pretend ECU or the simulator. |
| `RomTrace.PatchMaker` | Puts a live tuning patch in the open ROM and takes it out, from a file with what's known about the ECU. Tries the patch before it goes in. Knows no processor: making a patch for one and running one are projects of their own that it's given. It can't reach the car: it uses no cable project. No UI code. Uses PatchRecord and RomEditor. |
| `RomTrace.PatchMaker.Sh` | The part of the patch that's for the SH-2E processor: its machine code and how the ECU describes a table. Uses PatchMaker. |
| `RomTrace.PatchMaker.ShRunner` | The pretend SH-2E processor that runs a ROM's functions, to check a patch. Uses only PatchMaker, and shares nothing with PatchMaker.Sh: a mistake in one can't hide in the other. |
| `RomTrace.PatchMaker.Tests` | Tests for making the patch, with a made-up ROM and data file. |
| `RomTrace.PatchMaker.Sh.Tests` | Tests for the machine code: against bytes worked out by hand, and by running it on the pretend processor. |
| `RomTrace.PatchMaker.ShRunner.Tests` | Tests for the pretend processor: each instruction, against results worked out by hand. |
| `RomTrace.PatchDataFinder` | Looks through the open ROM and drafts its patch data file, with a list of what to check by hand, and takes that list out once the user has done it. It can't reach the car: it uses no cable project. No UI code. Uses PatchMaker, PatchMaker.Sh, PatchMaker.ShRunner, PatchRecord, RomEditor and Profiles. |
| `RomTrace.PatchDataFinder.Tests` | Tests for it, with a made-up ROM and definition. One makes a patch from the draft. |
| `RomTrace.PluginApi` | What an external device plugin builds against: `IExternalDataSource`. See [src/RomTrace.PluginApi/README.md](https://github.com/walterstypula/RomTrace/blob/main/src/RomTrace.PluginApi/README.md). |
| `RomTrace.TestPlugin` | A pretend device plugin for the tests. Not shipped with the app.  |
| `J2534`           | Talks to J2534 cable drivers. Knows nothing about SSM, so it can be copied into other projects. See [src/J2534/README.md](https://github.com/walterstypula/RomTrace/blob/main/src/J2534/README.md). |
| `J2534.Tests`     | Tests for the J2534 library.                                           |

### Checking saving against real ROMs

Two tests in `RomTrace.RomEditor.Tests` check RomTrace against real ROMs. No real ROM is in this
repository, so the tests skip themselves unless two environment variables name folders that are
there, both outside the repository (it refuses a folder inside it, so real ROMs can't be
committed by accident):

- `ROMTRACE_REAL_ROMS`: a folder of ROM files (`.bin` or `.hex`). Subfolders are looked in too.
- `ROMTRACE_REAL_DEFS`: a folder of their ECU definitions, as RomTrace JSON, RomRaider XML or
  EcuFlash XML.

It never reads your settings or your `.romtrace` folder, and never changes anything in the two
folders: what it saves goes in a temporary folder, which it deletes.

In PowerShell, with made-up folders, for this one window only:

```
$env:ROMTRACE_REAL_ROMS = "D:\ExampleRoms"
$env:ROMTRACE_REAL_DEFS = "D:\ExampleDefs"
dotnet test tests/RomTrace.RomEditor.Tests -c Release --filter "FullyQualifiedName~RealRomTests" --logger "console;verbosity=detailed"
```

The detailed logger shows what was checked and what was skipped, by file name. As the report
names each file, first rename any file whose name says whose car it is (a customer's name, a
VIN).

For each original ROM, it checks that it opens, and that saved unchanged it's the same file byte
for byte. To check a change too, make one change to one value in RomRaider, save it as a new
file in the same folder, and write a file beside it named after it, with `.change.json` on the
end. Beside `example-tune.bin`, `example-tune.bin.change.json` (the names here are made up):

```json
{ "original": "example-original.bin", "table": "Example Base Timing", "part": "cells", "x": 3, "y": 5, "value": 14.5 }
```

- `original` is the ROM RomRaider started from, in the same folder.
- `table` is the table's name, exactly as written.
- `part` is `cells`, `xAxis` (the axis across the top) or `yAxis` (the one down the side). A
  2D table's axis is `xAxis`, though RomRaider's definitions call it the Y axis.
- `x` and `y` count from 1 at the top left, as RomTrace's grid shows the table (RomRaider can
  show a table turned round). A 2D table is one row, so it has `x` only, and a table of one
  value needs neither. An axis has only the one that counts along it.
- `value` is what was typed in RomRaider.

A ROM file with a `.change.json` beside it is one RomRaider saved; every other ROM file is an
original. The test makes the same change to the original in RomTrace, saves it, and checks
that only that value (and, on a 32-bit ECU with its checksums on, the checksums) changed, and
that the file is the same as RomRaider's byte for byte.

A ROM with no definition, a 32-bit one whose checksums were wrong when opened, or a file too
big to be a ROM is listed as skipped, with why. A ROM whose checksums are turned off, or whose
definition has no checksum table, is checked like any other. A ROM's line names its tables
whose min is the same as their max, and those with a value already outside their min and max,
if any: a definition may not mean those as limits, while RomTrace keeps values inside them.
The test fails if a change file
can't be used or its original was skipped, or if nothing at all was checked. With no change
file at all it can pass, but says that nothing was compared with RomRaider's. When the files
differ, the message says how many bytes, the first few, and whether they're inside the table.
Before blaming RomTrace, check the change file (the cell counted as RomTrace shows the table)
and whether RomRaider rounded the typed value to another stored value.

The second test checks finding the checksum table in the ROM itself. For each 32-bit ROM whose
RomRaider definition gives its checksum table, with good checksums, the table RomTrace finds
must be that one, with the same checksums. It also counts the ROMs with an EcuFlash definition
for which it found one table, none or more than one. It names ROMs only by their number in the
list, never by file name.

## Where to look in RomTrace.Core

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `SsmPacket.cs`              | Builds request packets and reads the ECU's responses.                |
| `IEcuConnection.cs`         | What every kind of cable can do: identify the ECU, read addresses.   |
| `SerialEcuConnection.cs`    | Sends packets through a COM port at 4800 baud.                       |
| `ICableFinder.cs`           | Finds one kind of cable. A kind that isn't for every computer implements it in its own project. |
| `Cable.cs`                  | One entry in the Cable list: its name, and how to connect through it. |
| `TimeLimitedEcuConnection.cs` | Gives up on a cable's driver that never comes back, so it can't stop everything else. |
| `SimulatedEcuConnection.cs` | A fake ECU for testing at your desk.                                 |
| `SimulatedDrive.cs`         | The fake ECU's pretend drives, second by second.                     |
| `SimulatedValues.cs`        | Matches a parameter to the pretend drive by its name, in its units.  |
| `ParameterDatabase.cs`      | Reads `logger.json` to find out what can be logged and where it is.  |
| `LoggableValue.cs`         | A value logger.json has, in one set of units, whatever the ECU.      |
| `ILogParameter.cs`          | Anything you can tick and log: an ECU parameter or a device value.   |
| `Parameter.cs`              | One value from the ECU, and how to turn raw bytes into a real number. |
| `DeviceParameter.cs`        | One value from an external device plugin.                           |
| `PluginLoader.cs`           | Loads device plugins from the plugin folders.                       |
| `ExpressionEvaluator.cs`    | Works out formulas from logger.json, like `32+9*(x-40)/5`.           |
| `LiveDataReader.cs`         | The background read loop. **Read this one first.**                   |

## Where to look in RomTrace.Session

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `LoggerSession.cs`          | Everything the app does (connect, tick, read, log), without the UI. |
| `UiMessages.cs`             | The commands the page sends, and the messages it gets back.          |
| `CsvLogging.cs`             | The open log file: starting and naming it, the rows written, closing it. |
| `CsvLogWriter.cs`           | Writes the CSV file while logging is on.                             |

## Where to look in RomTrace.RomEditor

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `RomSession.cs`             | What each ROM tab command does, without the UI. **Read this one first.** |
| `RomSession.CombinedTables.cs` | The same class: combined tables' recipes, checking, saving and removing them, and the typed values. |
| `RomSession.Compare.cs`     | The same class: opening a ROM to compare with, and copying from it.  |
| `RomSession.OtherCode.cs`   | The same class: the way for other code to edit and save the open ROM, and to hear when another is opened. |
| `RomToEdit.cs`              | What that other code gets, and what it gives back.                   |
| `RomEditRefusedException.cs` | Why the open ROM couldn't be edited or saved now.                   |
| `OpenTables.cs`             | The open tables, in the order of their tabs, and which is in front.  |
| `OpenTableTrace.cs`         | Follows the car across every open table, on the reader's thread.     |
| `AxisFollowing.cs`          | Says why the car can't be followed along a table's axis.             |
| `KnownLoggedValues.cs`      | Every value logger.json says can be logged, read again when it changes. |
| `TableMessages.cs`          | Builds the message for the table in front.                           |
| `RomMessages.cs`            | The ROM tab's commands, and the messages it gets back.               |
| `DefinitionModel.cs`        | A definition, from any format, as records.                           |
| `IRomDefinitionFormat.cs`   | What each format of definition file can do: say which files are its own, list their ROMs, read one. |
| `DefinitionChain.cs`        | Follows a ROM's definition to the ones it's based on.                |
| `RomDefinitionFinder.cs`    | Finds the definition whose ID is in the ROM, in any of the formats, and the ones it's based on. |
| `TableResolver.cs`          | Joins a ROM's tables with the ones they're based on.                 |
| `TableDefinition.cs`        | One table: where its cells and axes are, and how they're stored.     |
| `StorageType.cs`            | How a number is stored: uint8, int16, float and so on.               |
| `MessageText.cs`            | Cuts long text from a definition short, for messages.                |
| `Scaling.cs`                | Turns stored numbers into values, and back, with the definition's formulas. |
| `RomImage.cs`               | The ROM's bytes, as opened and as changed, with undo and redo, and the name of who changed each value last. |
| `SixteenBitRom.cs`          | A 16-bit ECU's ROM: its checksums are never checked or fixed.        |
| `ThirtyTwoBitRom.cs`        | A 32-bit ECU's ROM: its checksums are checked, and fixed on saving.  |
| `RomFiles.cs`               | Reading ROM files, the paths typed for them, and where to save.      |
| `ValueEditor.cs`            | Sets, adds, multiplies, steps and pastes values.                     |
| `ComparedRom.cs`            | A second ROM to compare with: which tables and values differ.        |
| `TableCopier.cs`            | Copies a table from that ROM, exactly or onto this table's axes.     |
| `TableInterpolation.cs`     | Works out a table's value between its cells.                         |
| `Recipes.cs`                | The recipes for combined tables, and reading and saving `table-stacks.json`. |
| `CombinedTableBuilder.cs`   | Checks a recipe made in the builder, and saves or removes one.       |
| `CombinedTable.cs`          | A combined table: a base table with its parts put together, worked out from the ROM. |
| `CombinedTableFinder.cs`    | Finds the combined tables a ROM has, lining up their parts, or why a recipe can't be made on it. |
| `TypedValues.cs`            | The values typed in above a combined table: their keys, and where each starts. |
| `CombinedTableText.cs`      | A combined table's boxes, "Shown at" line, hover text and description, for the page. |
| `ValueColours.cs`           | The colours of a table's values, blue (lowest) to red (highest).     |
| `SubaruChecksum.cs`         | Checks and fixes the checksums.                                      |
| `SubaruChecksumFinder.cs`   | Finds the checksum table in the ROM, when its definition doesn't say where it is. |
| `EcuKind.cs`                | Whether the ECU is 16-bit or 32-bit, from the definition's memModel. |
| `IFileDialogs.cs`           | The computer's Open, Save As and folder windows, where it has them. |

## Where to look in RomTrace.Trace

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `TableTrace.cs`             | Where live values put the car in a table, and the heat map.          |
| `KnockSettings.cs`          | Which values tell of knock and which are shown with it; the presets. |
| `KnockWatcher.cs`           | Tells from the knock values when the ECU has just heard knock.       |
| `KnockCollector.cs`         | Keeps each knock heard, with the values at the time.                 |
| `ValueKeys.cs`              | Tells a row's values apart, even two with the same name and units.   |
| `KnockEvent.cs`             | One knock: when, and the values at the time.                         |
| `LogRows.cs`                | The rows of one log, kept apart from the next log's.                 |
| `AxisPosition.cs`           | Where a value falls along an axis, between two of its labels.        |
| `UnitsMatch.cs`             | Whether a logged value's units are the ones a table uses.          |
| `LiveValue.cs`              | One live value: its parameter, units, and value.                     |

## Where to look in RomTrace.Replay

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `ReplaySession.cs`          | Everything replaying does, without the UI. **Read this one first.**  |
| `ReplayMessages.cs`         | The replay's commands, and the messages it sends back.               |
| `LogFolder.cs`              | The log folder: lists its logs, and reads one by its name, up to 10 MB at once. |
| `CsvLogReader.cs`           | Reads a CSV log, and finds which parameter each column is.           |
| `Replayer.cs`               | Plays a log: play, pause, speed and seek, with no clock of its own.  |
| `LogAnalyzer.cs`            | Finds the pulls, knocks and boost spikes in a whole log.             |
| `LogColumnRoles.cs`         | Works out which column of a log is engine speed, boost and so on.    |

## Where to look in RomTrace.Mcp

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `Program.cs`                | Reads the options and starts the server. **Read this one first.**    |
| `StartOptions.cs`           | The options it's started with.                                       |
| `Protocol/`                 | Reads the agent's messages, runs the tool asked for, and answers. Knows nothing of logs or ROMs. |
| `Tools/LogTools.cs`         | The tools for logs.                                                  |
| `Tools/LogOnTableTool.cs`   | The tool that shows a log on a ROM's table, cell by cell.            |
| `Tools/CellsUsed.cs`        | Adds up the rows, knocks and values in each cell of the table.       |
| `Tools/LogFiles.cs`         | Lists and reads the logs in the log folder, for the tools.           |
| `Tools/LogParts.cs`         | Finds the rows and columns of a log the agent asked for.             |
| `Tools/RomTools.cs`         | The tools that find, open and read ROMs.                             |
| `Tools/RomChangeTools.cs`   | The tools that change a ROM in memory, list the changes and close it. |
| `Tools/RomSaveTool.cs`      | The tool that saves a ROM, if the user allows it.                    |
| `AllowedFolders.cs`         | Says which paths the agent may use.                                  |
| `RomDrafts.cs`              | The copies that are open, with their changes.                        |
| `RomInRomTrace.cs`          | The ROM open in RomTrace, for as long as the user lets the agent work on it. |

## Where to look in RomTrace.AgentRom

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `TableChanger.cs`           | Changes a table, with every check a change must pass, and lists the changes. **Read this one first.** |
| `TableReader.cs`            | Lists a ROM's tables, and reads one.                                 |
| `TableShape.cs`             | A table's size and the full values of its axes, to place a log's rows on it. Only reads. |
| `RomSaver.cs`               | Saves a ROM as a new file, with the list of its changes beside it: the only one that writes files. |
| `AgentAccess.cs`            | The switch that lets an agent work on the ROM open in RomTrace, and the agent's only way to that ROM. |
| `AgentMessages.cs`          | That switch's command and message.                                   |
| `AgentLink.cs`              | RomTrace's end of the link, there only while the switch is on. It takes six requests and nothing else: five of the agent's tools, and one that only reads a table's shape, for seeing a log on it. |
| `AgentLinkClient.cs`        | The agent's end of it.                                               |
| `AgentLinkName.cs`, `LinkMessages.cs`, `LinkLines.cs` | Where the two ends meet, what they say, and how it's sent: one JSON object a line. |
| `NewFileName.cs`            | The rules for a new file's name.                                     |
| `RomDraft.cs`               | An open ROM, with its definition and its changes.                    |
| `RomAnswer.cs`              | What the answers about a ROM have in common.                         |
| `SharedValues.cs`           | Finds other tables in the same bytes as a change, and any that mean it must be refused. |
| `ChangeList.cs`             | Every change in a ROM, for the answer and the text file.             |
| `TablePart.cs`              | A table's cells or one of its axes, by the name the agent uses.      |
| `CellRange.cs`              | Which cells the agent asked for.                                     |
| `ToolArguments.cs`          | Reads what the agent sent with a tool.                               |
| `ToolException.cs`          | Why a tool was refused, in words for the agent.                      |
| `Answer.cs`                 | Puts together the answers, a part of a long list at a time.          |

## How the page and RomTrace talk

The page (`src/RomTrace.Web/wwwroot`) does nothing itself. `app.js` starts it, and each part of the
page has a JavaScript module of its own, like `parameters.js` and `gauges.js`. It sends what the user does to
RomTrace as JSON over a WebSocket, like `{ "type": "connect", "cable": "COM3" }`, and draws
whatever RomTrace sends back:

- a **state** message with everything on screen, whenever any of it changes,
- a **row** message for each row of live values,
- an **error** message when something goes wrong,
- a **romState** message for the ROM tab, with the open tables and which is in front, and a
  **romTable** message with the one in front (`rom.js` and `romTable.js`, with `romTabs.js`
  for the tabs and the user's place in each, `romTableSwitcher.js` for going to another one from
  the keyboard,
  `romGridDrawing.js` drawing the grid, `romValueBoxes.js` the boxes for typing values,
  `romTypedValues.js` the boxes for a combined table's typed values, `romGraph.js` its graphs,
  `romCompare.js` for comparing with another ROM, and `romCombinedBuilder.js` for making and
  changing combined tables). While the user is typing a value, `waitForTyping.js` holds back
  somebody else's change to the ROM, and draws it once the typing ends,
- a **romCombinedCheck** message answering the combined-table builder's check, for the page
  that asked (`romCombinedBuilder.js`),
- a **romCombinedDone** message saying whether saving or removing a combined table worked, for
  the page that asked (`romCombinedBuilder.js`),
- a **romTrace** message for each row of live (or replayed) values, showing where the car is
  in the table in front, and its heat map. One with no place and no values comes when another
  table comes to the front, a page connects, or a replay opens or closes (`romTrace.js`),
- a **romKnocks** message with the knock marks for the table in front, each time a table is drawn and
  when they change (`romTrace.js`),
- a **folderPicked** message with the answer from the folder window (`settings.js`),
- **replayState** messages for replaying logs (`replay.js`),
- a **logAnalysis** message with a whole log for the Analyze page (`analyze.js`),
- an **agentState** message saying whether an AI agent may work on the open ROM, and why if it
  stopped by itself (`agentSwitch.js`, with the switch and the line above the table),
- a **liveState** message saying how the open ROM's tables compare with a patched car's, and whether
  changes go to it (`romLive.js`, with `romLiveWriting.js` for sending changes and `romCarMark.js` for
  the mark on a table that differs),
- a **patchState** message with the patch the open ROM has, the tables one can be made for, and what
  still has to be checked by hand in its patch data file (`romPatch.js`),
- a **patchDraftOffer** message saying whether that file can be drafted from the open ROM, and with which ROM ID,
- a **patchDraftResult** message with the draft that was made, or why there's none (`romPatchDraft.js`, for
  both, and for the list of what to check).

`LoggerSession` handles the commands, one at a time. Commands whose type starts with `rom.`
go to `RomSession` instead, and those starting with `replay.` go to `ReplaySession`.
`agent.allow` goes to `AgentAccess`, through `AgentOnPages`, without waiting for any other command.
Those starting with `live.` go to `LiveTuner` or `StartFromCar`, through `LiveOnPages`.
Those starting with `patch.` go to `OpenRomPatch`, through `PatchOnPages`, and those starting with
`patchDraft.` to `OpenRomDraft`, through `DraftOnPages`.
`ClientHub` passes messages between them and every open page, so two tabs show the same thing.
`Program.cs` joins the three: live rows and replayed rows both go to `RomSession`.

Talking to the ECU is slow: each request takes 50-200 ms at 4800 baud. Fast polling (on by
default) sends the request once, and then the ECU keeps sending fresh answers by itself, so
only the answers use the wire. Even so:

- `LiveDataReader.RunAsync` runs the read loop on a background thread with `Task.Run`.
- Each row goes to `LoggerSession` on that thread. It writes the row to the CSV file, if
  logging is on, and sends it to the page and to `RomSession` for the trace. The log file has a lock, because commands can
  switch logging on and off while rows arrive.
- RomTrace reads whenever something is connected and ticked. When the ticks change, or the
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

RomTrace is inspired by Lumberjack, the SSM data logger in Nate Waddoups' C# SSM library
and utilities: [natewaddoups/SSM](https://github.com/natewaddoups/SSM) (also at
[LegacyNsfw/SSM](https://github.com/LegacyNsfw/SSM)). RomTrace is a new program, written
from scratch for .NET 10 with its own design, but Lumberjack's source was open for reference
while it was written. To be specific:

- No code from the SSM project is used here.
- The J2534 settings in `J2534EcuConnection.cs` (`P1Max` 2, `P3Min` 0, `P4Min` 0 and
  `Loopback` 1) are the ones the SSM project's J2534 library uses (in its
  `J2534/PassThruChannel.cs`).

The SSM project doesn't include a license.

### Parameter definitions: RomRaider

What RomTrace can log, and how, comes from [RomRaider](https://www.romraider.com)
([source](https://github.com/RomRaider/RomRaider)), the open-source Subaru tuning and logging
suite, licensed under the GPL, version 2 or later. Its logger definitions list each
parameter's address and formula, and which bit of the ECU's init data says the ECU supports
it. Newer definitions are maintained by the community in
[Merp/SubaruDefs](https://github.com/Merp/SubaruDefs).

None of that data is in this repo. You convert the definitions to `logger.json` yourself with
the LoggerXmlToJson tool, and the tests use `tests\RomTrace.Tests\TestData\sample-logger.json`, a
tiny hand-written file in the same format.

The ROM editor uses RomRaider's ECU definitions (`ecu_defs.xml` and the like): it reads them
straight from your folder, or you convert them with the RomDefsXmlToJson tool. Only the file
format is read from RomRaider (its element and attribute names); none of RomRaider's data
ships with RomTrace. The tests use a made-up ROM,
`tests\RomTrace.RomEditor.Tests\TestData\sample-rom-defs.json`, and made-up XML written inline
in `tests\RomTrace.Definitions.Tests\RomRaiderDefinitionFormatTests.cs`. How the checksums work,
and how the definitions are read, was checked against RomRaider's source; none of its code is
copied here.

Thanks to both projects, and to the RomRaider community, for the years of reverse-engineering
that made the SSM protocol and these definitions public.

### ECU definitions: EcuFlash

The ROM editor also reads EcuFlash's ECU definitions (EcuFlash is
[Tactrix](https://www.tactrix.com)'s flashing tool), straight from your folder. Only the file
format is read (its element and attribute names), learned from how definition files are
written; no code is copied from EcuFlash. No EcuFlash definitions or data are in this repo or
ship with RomTrace: the tests use made-up XML written inline in
`tests\RomTrace.Definitions.Tests\EcuFlashDefinitionFormatTests.cs`.

## Trademarks

RomTrace is an independent project. It isn't affiliated with or endorsed by Subaru
Corporation, RomRaider, EcuFlash or Tactrix. Their names are used only to say what RomTrace
works with, and any trademarks belong to their owners.

## Licence

Copyright (C) 2026 Waclaw Stypula.

RomTrace is free software, under the same licence as RomRaider: the GNU General Public
License, version 2 or (at your option) any later version. See [LICENSE](LICENSE). It comes
with no warranty.

The release packages also carry code from others (.NET, Serilog, and on Linux
Tmds.DBus.Protocol), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Serilog's licence, Apache 2.0, works
with version 3 of the GPL but not version 2, so a release package as a whole is under
version 3 or later. Each package carries that version's text too: `LICENSE-GPL-3.0.txt`,
kept in `packaging`.

.NET's own notices are in `packaging`, for the .NET version the packages carry (10.0.12).
When the .NET SDK is updated, replace them with the new version's, from the
`THIRD-PARTY-NOTICES` files in the dotnet/runtime and dotnet/aspnetcore repositories, and
change the version in THIRD-PARTY-NOTICES.txt.
