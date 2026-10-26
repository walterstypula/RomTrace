using System.Diagnostics;
using System.Net;
using SsmLogger.Core;
using SsmLogger.Web;

// SsmLogger runs as a small web server on this computer, and its UI is a web page:
// wwwroot\index.html and app.js. The page and the server talk over a WebSocket (ClientHub).
// Only this computer can reach it: it listens on 127.0.0.1, and checks every request's Host
// (appsettings.json) and every WebSocket's Origin (ClientHub).

string url = SiteAddress.Url;

var session = new LoggerSession(AppSettings.SettingsPath);

// wwwroot and appsettings.json are found next to SsmLogger itself, so it can be started from any folder.
WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, SiteAddress.Port));
builder.Services.AddSingleton(session);
builder.Services.AddSingleton<ClientHub>();

WebApplication app = builder.Build();
app.UseDefaultFiles(); // "/" serves index.html
app.UseStaticFiles();
app.UseWebSockets();
app.Map("/ws", (HttpContext context, ClientHub hub) => hub.AcceptAsync(context));

try
{
    await app.StartAsync();
}
catch (IOException)
{
    // The port is taken, almost certainly by SsmLogger itself. Show that one instead.
    Console.WriteLine($"SsmLogger is already running. Opening {url}");
    OpenBrowser(url);
    session.Dispose();
    return;
}

session.QuitRequested += app.Lifetime.StopApplication;
Console.WriteLine($"SsmLogger is running at {url} (Ctrl+C or Quit on the page stops it).");
if (!args.Contains("--no-browser"))
{
    OpenBrowser(url);
}

await app.WaitForShutdownAsync();
session.Dispose(); // closes the log file and disconnects everything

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
