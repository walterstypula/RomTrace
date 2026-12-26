using System.Xml;
using System.Xml.Linq;
using RomTrace.Definitions.Xml;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.RomRaider;

/// <summary>
/// Reads RomRaider's ECU definition files: XML, usually one big file with many ROMs, where a
/// ROM names the base it builds on and gives only the tables it adds or changes.
/// </summary>
/// <remarks>
/// The file looks like this:
/// <code>
/// &lt;roms&gt;
///   &lt;rom base="..."&gt; &lt;romid&gt; &lt;xmlid&gt;...&lt;/xmlid&gt; ... &lt;/romid&gt; &lt;table name="..." storageaddress="..."/&gt; ... &lt;/rom&gt;
/// &lt;/roms&gt;
/// </code>
/// A file can also hold just one &lt;rom&gt;, without &lt;roms&gt; around it, as long as it names
/// a base: a single &lt;rom&gt; with no base is the other XML format's.
///
/// Anything in the file the editor doesn't use is skipped.
/// </remarks>
public sealed class RomRaiderDefinitionFormat : IRomDefinitionFormat
{
    // The biggest file read. Real definition files are tens of megabytes. The limit is this
    // low because RomTrace runs as a 32-bit program on Windows, with under 2 GB of memory to
    // use, and a loaded file takes several times its size on disk.
    private const long LargestFileBytes = 150L * 1024 * 1024;

    private readonly long _largestFileBytes;

    public RomRaiderDefinitionFormat()
        : this(LargestFileBytes)
    {
    }

    /// <param name="largestFileBytes">the biggest file read; smaller in tests, so they needn't write a huge file</param>
    internal RomRaiderDefinitionFormat(long largestFileBytes)
    {
        _largestFileBytes = largestFileBytes;
    }

    public string Name => "RomRaider";

    public bool IsThisFormat(string file)
    {
        if (!string.Equals(Path.GetExtension(file), ".xml", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            using FileStream stream = File.OpenRead(file);
            using XmlReader reader = DefinitionXmlFile.CreateReader(stream, _largestFileBytes);
            reader.MoveToContent();
            return IsRomRaiderRoot(reader.LocalName, reader.GetAttribute("base"));
        }
        catch (Exception ex) when (DefinitionXmlFile.IsReadProblem(ex))
        {
            // An .xml file whose start can't be read is taken as this format's, so that it's
            // named to the user as a file that couldn't be read, rather than passed over quietly.
            return true;
        }
    }

    public FileRoms ReadRomIds(string file)
    {
        XDocument document;
        try
        {
            document = DefinitionXmlFile.LoadDocument(file, _largestFileBytes);
        }
        catch (Exception ex) when (DefinitionXmlFile.IsReadProblem(ex))
        {
            // A broken file is skipped, the same as a file without the ROM wanted.
            return new FileRoms([], DefinitionFileProblem.Describe(ex));
        }

        XElement? root = document.Root;
        if (root is null || !IsRomRaiderRoot(root.Name.LocalName, root.Attribute("base")?.Value))
        {
            return new FileRoms([], "it isn't a RomRaider definition file.");
        }

        var romIds = new List<DefinitionRomId>();
        foreach (XElement rom in RomElements(document))
        {
            XElement? romId = rom.Element("romid");
            if (romId is not null)
            {
                romIds.Add(RomRaiderElements.ReadRomId(romId));
            }
        }
        return new FileRoms(romIds, null);
    }

    public IReadOnlyList<DefinitionRom> LoadChain(string file, string xmlId, Func<string, string?> fileWithRom)
    {
        // One file often holds a ROM and several of its bases, so each file is read only once.
        var documentsByFile = new Dictionary<string, XDocument>();

        XDocument currentDocument = DefinitionXmlFile.DocumentForChain(file, documentsByFile, _largestFileBytes);
        string currentFile = file;
        XElement romElement = RomElementIn(currentDocument, xmlId)
            ?? throw new RomDefinitionException($"{Path.GetFileName(file)} has no ROM {xmlId}.");
        DefinitionRom rom = RomRaiderElements.ReadRom(romElement, file);

        // A base is looked for first in the file of the ROM that builds on it, then in the file
        // fileWithRom gives. currentDocument moves along with the chain, so each base is first
        // looked for beside the ROM before it.
        return DefinitionChain.Walk(rom, baseId =>
        {
            XElement? baseElement = RomElementIn(currentDocument, baseId);
            if (baseElement is null)
            {
                string? otherFile = fileWithRom(baseId);
                if (otherFile is null)
                {
                    return null;
                }
                currentDocument = DefinitionXmlFile.DocumentForChain(otherFile, documentsByFile, _largestFileBytes);
                currentFile = otherFile;
                baseElement = RomElementIn(currentDocument, baseId);
            }
            return baseElement is null ? null : RomRaiderElements.ReadRom(baseElement, currentFile);
        });
    }

    /// <summary>
    /// True for the first element of a RomRaider file: &lt;roms&gt;, or a single &lt;rom&gt;
    /// that names a base. A single &lt;rom&gt; with no base is the other XML format's.
    /// </summary>
    private static bool IsRomRaiderRoot(string name, string? baseAttribute)
    {
        if (name == "roms")
        {
            return true;
        }
        return name == "rom" && baseAttribute is not null;
    }

    /// <summary>
    /// Every &lt;rom&gt; in the file: those inside &lt;roms&gt;, or the file's one &lt;rom&gt;.
    /// </summary>
    private static List<XElement> RomElements(XDocument document)
    {
        XElement? root = document.Root;
        if (root is null)
        {
            return [];
        }
        if (root.Name.LocalName == "rom")
        {
            return [root];
        }
        if (root.Name.LocalName == "roms")
        {
            return root.Elements("rom").ToList();
        }
        return [];
    }

    // The first <rom> whose <romid> has this <xmlid>, or null.
    private static XElement? RomElementIn(XDocument document, string xmlId)
    {
        foreach (XElement rom in RomElements(document))
        {
            string? romXmlId = rom.Element("romid")?.Element("xmlid")?.Value.Trim();
            if (DefinitionChain.SameId(romXmlId, xmlId))
            {
                return rom;
            }
        }
        return null;
    }
}
