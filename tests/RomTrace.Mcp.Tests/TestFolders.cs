using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using RomTrace.AgentRom;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// Made-up logs, ROMs, definitions and settings, in a temporary folder of their own. Nothing
/// here uses the settings or the logs of whoever runs the tests.
/// </summary>
public sealed class TestFolders : IDisposable
{
    private readonly string _parent;

    public TestFolders()
    {
        // As a full path, as the temporary folder can be given with a short name in it.
        _parent = Path.GetFullPath(Directory.CreateTempSubdirectory("RomTraceMcp").FullName);
        Logs = MakeFolder("logs");
        Roms = MakeFolder("roms");
        Definitions = MakeFolder("defs");
        Outside = MakeFolder("outside");
        LoggerDefinitions = MakeFolder("logger");
        SettingsPath = Path.Combine(_parent, "settings.json");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "made-up-defs.json"), Path.Combine(Definitions, "made-up.json"));
        WriteSettings(Logs);
    }

    public string Logs { get; }
    public string Roms { get; }
    public string Definitions { get; }

    /// <summary>Where logger.json would be. It isn't there until a test writes it.</summary>
    public string LoggerDefinitions { get; }

    /// <summary>A folder the agent isn't allowed to read.</summary>
    public string Outside { get; }

    public string SettingsPath { get; }

    /// <summary>The link a RomTrace with these settings would have. Never the user's own.</summary>
    public string LinkName => AgentLinkName.For(_parent);

    public void Dispose() => Directory.Delete(_parent, recursive: true);

    public string MakeFolder(string name) => Directory.CreateDirectory(Path.Combine(_parent, name)).FullName;

    public void WriteSettings(string logFolder, bool ignoreDefinitionLimits = false)
    {
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(
            new { logFolder, romDefinitionFolder = Definitions, definitionFolders = new[] { LoggerDefinitions }, ignoreDefinitionLimits }));
    }

    /// <summary>
    /// Writes a made-up logger.json with engine speed and engine load, and gives its full path.
    /// </summary>
    public string WriteLoggerJson(string loadUnits = "g/rev")
    {
        string path = Path.Combine(LoggerDefinitions, "logger.json");
        File.WriteAllText(path, $$"""
            {
              "formatVersion": 1,
              "protocols": [{
                "id": "SSM", "baud": 4800,
                "parameters": [
                  { "id": "P901", "name": "Engine Speed", "ecuByteIndex": 9, "ecuBit": 1, "addresses": ["0x000101"],
                    "conversions": [{ "units": "rpm", "expression": "x", "format": "0" }] },
                  { "id": "P902", "name": "Engine Load", "ecuByteIndex": 9, "ecuBit": 2, "addresses": ["0x000102"],
                    "conversions": [{ "units": "{{loadUnits}}", "expression": "x", "format": "0.00" }] }
                ]
              }]
            }
            """);
        return path;
    }

    /// <summary>
    /// Changes some of the made-up definitions' text.
    /// </summary>
    public void ChangeDefinitions(string old, string changed)
    {
        string path = Path.Combine(Definitions, "made-up.json");
        string text = File.ReadAllText(path);
        Assert.Contains(old, text);
        File.WriteAllText(path, text.Replace(old, changed));
    }

    public void MakeDefinitions16Bit() => ChangeDefinitions("SH7058", "68HC16Y5");

    /// <summary>
    /// Makes a link to a folder, of the kind Windows lets anyone make.
    /// </summary>
    public static void MakeJunction(string junction, string target)
    {
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{target}\"")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        using var process = System.Diagnostics.Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>
    /// Writes a ROM, and gives its full path.
    /// </summary>
    /// <param name="name">its path in <see cref="Roms"/>, or a full path</param>
    public string WriteRom(string name, byte[]? bytes = null)
    {
        string path = Path.Combine(Roms, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes ?? RomBytes());
        return path;
    }

    /// <summary>
    /// A made-up 16 KB ROM to go with TestData\made-up-defs.json, with good checksums.
    /// </summary>
    public static byte[] RomBytes()
    {
        var bytes = new byte[16 * 1024];
        Encoding.ASCII.GetBytes("MADEUP01").CopyTo(bytes, 0x10);

        // Sample Timing: loads 0.5, 1.1 and 1.5, and 1000 and 2000 rpm. Its cells are stored 20 to
        // 70, which are 0 to 25 degrees.
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE0), 0.5f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE4), 1.1f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE8), 1.5f);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF0), 500);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF2), 1000);
        byte[] timing = [20, 30, 40, 50, 60, 70];
        timing.CopyTo(bytes, 0x100);

        // Sample Timing Trim: 1/0, which isn't a number, and 1/3.
        bytes[0x111] = 3;

        // Sample Switch: on.
        bytes[0x1A1] = 1;

        // Big Map: each cell is its row's number, from 0.
        for (int i = 0; i < 2500; i++)
        {
            bytes[0x1000 + i] = (byte)(i / 50);
        }

        // Checksum Fix: one entry, covering only Sample Timing's row of cells and what's round it.
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x300), 0x100);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x304), 0x108);
        uint sum = unchecked(BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(0x100)) + BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(0x104)));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x308), unchecked(0x5AA5A55A - sum));
        return bytes;
    }

    /// <summary>
    /// Writes a log with a row every 100 ms: a gentle drive, then a 4 second pull from 3,000 to
    /// 6,900 rpm with a knock in it, then a gentle drive again.
    /// </summary>
    public string WriteLog(string name = "pull.csv")
    {
        var lines = new List<string>
        {
            "Time,Elapsed (ms),Battery Voltage (V),Engine Speed (rpm),Throttle Opening Angle (%),Manifold Relative Pressure (psi),Feedback Knock Correction (degrees)",
        };
        for (int i = 0; i < 60; i++)
        {
            bool inPull = i is >= 10 and < 50;
            double rpm = inPull ? 3000 + (i - 10) * 100 : 2500;
            double boost = inPull ? 10 : -8;
            // The top boost is in one row only, and comes again later, so a test can tell the first.
            if (i is 23 or 37)
            {
                boost = 15.5;
            }
            string knock = i is 31 or 32 ? "-2.8" : "0";
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"2026-01-01 10:00:00.000,{i * 100},14.1,{rpm},{(inPull ? 100 : 15)},{boost},{knock}"));
        }
        File.WriteAllLines(Path.Combine(Logs, name), lines);
        return name;
    }
}
