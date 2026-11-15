// Packs a folder into a .zip (for Windows) or a .tar.gz (for macOS and Linux).
//
// Usage:
//   dotnet run Pack.cs -- <folder> <output.zip or output.tar.gz> [<program>...]
// Everything goes inside a folder with the same name as <folder>, so unpacking makes one
// folder. Each <program> is a file name in the folder, like RomTrace, to mark as runnable in
// a .tar.gz.
//
// Why not the packing that's built in: Windows files have no "runnable" mark, so a tar made
// on Windows would leave the programs unrunnable on a Mac or Linux until the user typed
// chmod +x. And Windows PowerShell's own zip writes names with \, which unzip programs on
// other systems can get wrong. This writes both the same way on any computer.

using System.Formats.Tar;
using System.IO.Compression;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: dotnet run Pack.cs -- <folder> <output.zip or output.tar.gz> [<program>...]");
    return 1;
}

string folder = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);
string topFolder = Path.GetFileName(folder);
var programs = new HashSet<string>(args.Skip(2));

// In name order, so the same files always make the same package.
string[] files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
Array.Sort(files, StringComparer.Ordinal);

if (output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
{
    WriteZip();
}
else if (output.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
{
    int programsFound = WriteTarGz();
    // A program name that matched no file is a mistake: say so, rather than make a package
    // whose program can't be run.
    if (programsFound != programs.Count)
    {
        Console.Error.WriteLine($"Only {programsFound} of the {programs.Count} programs named were in {folder}.");
        return 1;
    }
}
else
{
    Console.Error.WriteLine($"Don't know how to make {output}: it must end in .zip or .tar.gz.");
    return 1;
}
return 0;

// The name a file has in the package. Packages always use /, whichever computer made them.
string NameInPackage(string path) =>
    topFolder + "/" + Path.GetRelativePath(folder, path).Replace('\\', '/');

void WriteZip()
{
    using ZipArchive zip = ZipFile.Open(output, ZipArchiveMode.Create);
    foreach (string path in files)
    {
        zip.CreateEntryFromFile(path, NameInPackage(path), CompressionLevel.Optimal);
    }
}

// Gives how many of the programs it marked runnable.
int WriteTarGz()
{
    // rwxr-xr-x for programs, rw-r--r-- for everything else: the usual on macOS and Linux.
    const UnixFileMode Runnable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
    const UnixFileMode Readable = UnixFileMode.UserRead | UnixFileMode.UserWrite
        | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    using FileStream file = File.Create(output);
    using var gzip = new GZipStream(file, CompressionLevel.Optimal);
    using var tar = new TarWriter(gzip, TarEntryFormat.Pax);

    int programsFound = 0;
    foreach (string path in files)
    {
        bool isProgram = programs.Contains(Path.GetRelativePath(folder, path).Replace('\\', '/'));
        if (isProgram)
        {
            programsFound++;
        }

        var entry = new PaxTarEntry(TarEntryType.RegularFile, NameInPackage(path))
        {
            Mode = isProgram ? Runnable : Readable,
            ModificationTime = File.GetLastWriteTimeUtc(path),
        };
        using FileStream content = File.OpenRead(path);
        entry.DataStream = content;
        tar.WriteEntry(entry);
    }
    return programsFound;
}
