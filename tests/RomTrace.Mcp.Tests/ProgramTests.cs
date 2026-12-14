using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// The built program, started as an agent's app starts it.
/// </summary>
public sealed class ProgramTests : IDisposable
{
    private readonly TestFolders _folders = new();

    public void Dispose() => _folders.Dispose();

    [Fact]
    public async Task TheRealProgram_AnswersOnlyWithMessages_AndEndsWhenItsInputDoes()
    {
        var plainUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = plainUtf8,
            StandardOutputEncoding = plainUtf8,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "RomTrace.Mcp.dll"));
        start.ArgumentList.Add("--settings");
        start.ArgumentList.Add(_folders.SettingsPath);

        using Process process = Process.Start(start)!;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(
                """
                {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}
                {"jsonrpc":"2.0","method":"notifications/initialized"}
                {"jsonrpc":"2.0","id":2,"method":"tools/list"}

                """);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);

            Assert.Equal("", await errors);
            Assert.Equal(0, process.ExitCode);
            string text = await output;
            Assert.DoesNotContain('\r', text);
            Assert.EndsWith("\n", text);
            List<JsonElement> answers = text.Split('\n')[..^1].Select(line => JsonElement.Parse(line)).ToList();
            Assert.Equal([1, 2], answers.Select(answer => answer.GetProperty("id").GetInt32()));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }

    [Fact]
    public void TheProgram_HasNoWayToReachACar()
    {
        // Everything that goes with the program is in this file, however it got there.
        string parts = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "RomTrace.Mcp.deps.json"));

        Assert.Contains("RomTrace.Replay/", parts);
        Assert.Contains("RomTrace.AgentRom/", parts); // so what it uses is checked here too
        Assert.DoesNotContain("RomTrace.Web/", parts);
        Assert.DoesNotContain("RomTrace.Session/", parts);
        Assert.DoesNotContain("RomTrace.Cables", parts);
        Assert.DoesNotContain("J2534", parts);
    }
}
