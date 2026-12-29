using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Connections;
#if LINUX_FILE_WINDOWS
using RomTrace.Dialogs.Linux;
#endif
using RomTrace.AgentRom;
using RomTrace.Cables.J2534;
using RomTrace.Core;
using RomTrace.Definitions.EcuFlash;
using RomTrace.Definitions.Json;
using RomTrace.Definitions.RomRaider;
using RomTrace.Dialogs.Mac;
using RomTrace.Dialogs.Windows;
using RomTrace.LiveTuning;
using RomTrace.PatchDataFinder;
using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;
using RomTrace.Settings;
using RomTrace.Web;
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Logging;

// RomTrace runs as a small web server on this computer, and its UI is a web page in wwwroot.
// The page and the server talk over a WebSocket.
// Only this computer can reach it: it listens on 127.0.0.1, and checks every request's Host
// and every WebSocket's Origin.

string url = SiteAddress.Url;

// RomTrace's own log, for working out what went wrong: a file a day in .romtrace\applicationlogs,
// kept for two weeks. The rest of RomTrace only knows the standard ILogger; Serilog is plugged in here.
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug() // only raw packets are logged at Debug, and those are off unless the user asks for them
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning) // ASP.NET Core's own messages: only problems
    // A second RomTrace finds the port taken, and the host logs that as a long error. It isn't
    // one (see the catch below), and any other failure to start still ends up in the log as a crash.
    .MinimumLevel.Override("Microsoft.Extensions.Hosting.Internal.Host", LogEventLevel.Fatal)
    .WriteTo.Console(restrictedToMinimumLevel: LogEventLevel.Information)
    .WriteTo.File(
        Path.Combine(AppSettings.ApplicationLogsFolder, "romtrace-.log"), // Serilog adds the date: romtrace-20261025.log
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14,
        shared: true) // a second RomTrace, started while this one runs, can write to the same file
    .CreateLogger();

// Anything that would crash RomTrace goes in the log before it closes.
AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
{
    Log.Fatal(e.ExceptionObject as Exception, "RomTrace crashed");
    Log.CloseAndFlush();
};

Log.Information("RomTrace starting");
using var loggerFactory = new SerilogLoggerFactory(Log.Logger);
// The kinds of cable offered besides serial ports and the simulator.
List<ICableFinder> cableFinders = [new J2534CableFinder()];
// Compares the open ROM's tables with the copies a patched ECU has, reading those between the
// rows of live values.
var liveTuner = new LiveTuner();
var session = new LoggerSession(AppSettings.SettingsPath, loggerFactory, cableFinders, liveTuner);

// The ROM tab. It uses the definition folder in the logger's settings, as it is at the time,
// so a change in the Settings window counts straight away. The user's own combined tables, if
// any, are in the configuration folder. Which values say the ECU heard knock, and whether to
// ignore a definition's min and max, are in the settings too. logger.json says which values can
// be logged, so a table can say why it can't follow the car.
IFileDialogs? fileDialogs = PickFileDialogs(loggerFactory.CreateLogger("RomTrace.FileWindows"));
// The formats of ECU definition file that are read. When a ROM is in files of more than one,
// the one earlier in the list is used.
var jsonDefinitions = new JsonDefinitionFormat();
List<IRomDefinitionFormat> definitionFormats = [jsonDefinitions, new RomRaiderDefinitionFormat(), new EcuFlashDefinitionFormat()];
var romSession = new RomSession(
    () => AppSettings.ExpandPath(session.Settings.RomDefinitionFolder),
    definitionFormats,
    fileDialogs,
    loggerFactory,
    Path.Combine(AppSettings.ConfigFolder, Recipes.FileName),
    () => session.Settings.Knock,
    writeDefinitionAsJson: jsonDefinitions.Write,
    ignoreDefinitionLimits: () => session.Settings.IgnoreDefinitionLimits,
    loggerDefinitionsPath: () => session.Settings.FindDefinitionsFile());

// Replaying logs on the ROM tab, from the logger's log folder. logger.json tells which value is
// which in a log.
using var replaySession = new ReplaySession(
    () => AppSettings.ExpandPath(session.Settings.LogFolder),
    () => session.Settings.FindDefinitionsFile(),
    loggerFactory,
    () => session.Settings.Knock);

// Every row of live values also goes to the ROM tab, to show where the car is in the open
// table. While logs are being replayed, the table follows them instead, but live rows are
// still watched for knock, so none heard while replaying is lost. (A row read just as a
// replay opens can still be shown. It's one row, and can add at most one heat map hit.)
session.RowShown += row =>
{
    if (replaySession.IsOpen)
    {
        romSession.WatchLiveValues(row);
    }
    else
    {
        romSession.ShowLiveValues(row);
    }
};
replaySession.RowReplayed += romSession.ShowReplayedValues;
replaySession.LogsChanged += romSession.UseReplayedLogs;
session.SettingsSaved += romSession.KnockSettingsChanged;
// Not waited for: it queues behind any ROM command running (an Open window can be up for
// minutes), and the logger mustn't be held up by that. It never throws.
session.SettingsSaved += () => _ = romSession.SettingsChangedAsync();

// Lets an AI agent work on the open ROM, while the user's switch for that is on. Its program is
// given the same settings folder, so it finds the same link.
var agentAccess = new AgentAccess(romSession);
string version = typeof(ClientHub).Assembly.GetName().Version?.ToString() ?? "";
var agentLink = new AgentLink(agentAccess, AgentLinkName.For(AppSettings.ConfigFolder), version, loggerFactory);

// wwwroot and appsettings.json are found next to RomTrace itself, so it can be started from any folder.
WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
// Only answer requests that name this computer. A web page on another site that has pointed
// its own address at 127.0.0.1 then can't read RomTrace's page. Set here, not in
// appsettings.json, so it holds even if that file goes missing.
builder.Configuration["AllowedHosts"] = "localhost;127.0.0.1";
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, SiteAddress.Port));
builder.Services.AddSerilog(); // ASP.NET Core's own log goes to the same place
builder.Services.AddSingleton(session);
builder.Services.AddSingleton(romSession);
builder.Services.AddSingleton(replaySession);
builder.Services.AddSingleton<ClientHub>();

WebApplication app = builder.Build();
app.UseDefaultFiles(); // "/" serves index.html
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context => PageHeaders.Add(context.Context.Response.Headers),
});
app.UseWebSockets();
app.Map("/ws", (HttpContext context, ClientHub hub) => hub.AcceptAsync(context));
// All before any page can connect, so before a ROM can be opened: live tuning and the patch only hear of ROMs from then on.
_ = new AgentOnPages(agentAccess, app.Services.GetRequiredService<ClientHub>());
_ = new LiveOnPages(liveTuner, session, romSession, app.Services.GetRequiredService<ClientHub>());
string patchDataFolder = Path.Combine(AppSettings.ConfigFolder, "patch-data");
var openRomPatch = new OpenRomPatch(romSession, new RomPatcher(patchDataFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
_ = new PatchOnPages(openRomPatch, app.Services.GetRequiredService<ClientHub>());
_ = new DraftOnPages(new OpenRomDraft(romSession, patchDataFolder), openRomPatch, session, app.Services.GetRequiredService<ClientHub>());

try
{
    await app.StartAsync();
}
catch (IOException ex) when (ex.InnerException is AddressInUseException)
{
    // The port is taken, most likely by RomTrace itself. Show that one instead. (Any other
    // failure to start goes on up, and is logged as a crash.)
    Console.WriteLine($"Port {SiteAddress.Port} is in use, most likely by RomTrace, which is already running. Opening {url}");
    Log.Information("Port {Port} is in use, most likely by RomTrace already running, so this one just opened its page", SiteAddress.Port);
    OpenBrowser(url);
    session.Dispose();
    Log.CloseAndFlush();
    return;
}

session.QuitRequested += app.Lifetime.StopApplication;
Console.WriteLine($"RomTrace is running at {url} (Ctrl+C or Quit on the page stops it).");
if (!args.Contains("--no-browser"))
{
    OpenBrowser(url);
}

await app.WaitForShutdownAsync();
await agentLink.CloseAsync();
session.Dispose(); // closes the log file and disconnects everything
Log.Information("RomTrace stopped");
Log.CloseAndFlush(); // makes sure the last lines reach the file

static void OpenBrowser(string url)
{
    try
    {
        // On macOS and Linux, .NET hands this to "open" or "xdg-open".
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Couldn't open a browser ({ex.Message}). Open {url} yourself.");
    }
}

// The computer's own windows for picking a file or folder, or null where there are none to show.
// Then the page asks for the path to be typed instead, so nothing extra has to be installed.
static IFileDialogs? PickFileDialogs(Microsoft.Extensions.Logging.ILogger logger)
{
    if (OperatingSystem.IsWindows())
    {
        return new WindowsFileDialogs();
    }
    if (OperatingSystem.IsMacOS())
    {
        return MacFileDialogs.IfAvailable(logger);
    }
    if (OperatingSystem.IsLinux())
    {
#if LINUX_FILE_WINDOWS
        // Only a desktop with a file chooser portal has them.
        return LinuxFileDialogs.IfAvailable(logger);
#else
        // A copy built for Windows or macOS leaves the Linux windows out, so say why there are none.
        logger.LogInformation("No file windows, so paths are typed instead: this copy of RomTrace wasn't built for Linux.");
        return null;
#endif
    }
    return null;
}
