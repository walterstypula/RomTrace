using System.Xml;
using System.Xml.Linq;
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
    // Some files start with a DOCTYPE line, which the XML reader refuses unless told to skip it.
    // Nothing a file names is ever fetched, from the disk or the internet. The character limit
    // stops a huge file from filling the memory. Every character takes at least one byte, so a
    // file small enough to be read never reaches it, and a file too big gets the plainer
    // "too big" message first.
    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        MaxCharactersInDocument = LargestFileBytes,
    };

    // The biggest file read. Real definition files are tens of megabytes. The limit is this
    // low because RomTrace runs as a 32-bit program on Windows, with under 2 GB of memory to
    // use, and a loaded file takes several times its size on disk.
    private const long LargestFileBytes = 150L * 1024 * 1024;

    // The most levels one element is read inside another. A real file has a ROM, a table, an
    // axis and a scaling, only a few levels. A file nested far deeper is refused before it's
    // loaded: loading it would take minutes, and reading tables inside tables that deep could
    // run out of stack.
    private const int DeepestNesting = 32;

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
            using XmlReader reader = XmlReader.Create(stream, ReaderSettings);
            reader.MoveToContent();
            return IsRomRaiderRoot(reader.LocalName, reader.GetAttribute("base"));
        }
        catch (Exception ex) when (IsReadProblem(ex))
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
            document = LoadDocument(file);
        }
        catch (Exception ex) when (IsReadProblem(ex))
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

        XDocument currentDocument = DocumentForChain(file, documentsByFile);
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
                currentDocument = DocumentForChain(otherFile, documentsByFile);
                currentFile = otherFile;
                baseElement = RomElementIn(currentDocument, baseId);
            }
            return baseElement is null ? null : RomRaiderElements.ReadRom(baseElement, currentFile);
        });
    }

    /// <summary>
    /// The whole file, for reading a ROM's tables: from <paramref name="documentsByFile"/> if
    /// it's been read already, otherwise read now and kept there.
    /// </summary>
    /// <exception cref="RomDefinitionException">the file can't be read</exception>
    private XDocument DocumentForChain(string file, Dictionary<string, XDocument> documentsByFile)
    {
        if (documentsByFile.TryGetValue(file, out XDocument? document))
        {
            return document;
        }

        try
        {
            document = LoadDocument(file);
        }
        catch (Exception ex) when (IsReadProblem(ex))
        {
            throw new RomDefinitionException($"Couldn't read {Path.GetFileName(file)}: {DefinitionFileProblem.Describe(ex)}");
        }
        documentsByFile[file] = document;
        return document;
    }

    /// <summary>
    /// The whole file. Line numbers are kept, so a value that can't be read can be pointed out.
    /// </summary>
    /// <exception cref="XmlException">it isn't XML, or it's too big or nested too deep</exception>
    private XDocument LoadDocument(string file)
    {
        using FileStream stream = File.OpenRead(file);
        if (stream.Length > _largestFileBytes)
        {
            throw new XmlException($"it's over {_largestFileBytes / (1024 * 1024)} MB, too big for a definition file.");
        }

        // The nesting is checked in a quick first pass, before the file is loaded: loading a
        // very deeply nested file takes far longer than reading through it.
        CheckNesting(stream);
        stream.Position = 0;

        using XmlReader reader = XmlReader.Create(stream, ReaderSettings);
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    /// <summary>
    /// Reads through the whole file, without keeping any of it, to check how deep it's nested.
    /// </summary>
    /// <exception cref="XmlException">
    /// an element is more than <see cref="DeepestNesting"/> levels down, or the file isn't XML
    /// </exception>
    private static void CheckNesting(Stream stream)
    {
        using XmlReader reader = XmlReader.Create(stream, ReaderSettings);
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.Depth > DeepestNesting)
            {
                throw new XmlException($"it's nested more than {DeepestNesting} levels deep, deeper than any definition file.");
            }
        }
    }

    // The ways reading a file can fail that mean the file is the problem, not RomTrace: it's
    // gone or locked, it isn't XML, or it's in an encoding .NET doesn't have.
    private static bool IsReadProblem(Exception ex) =>
        ex is XmlException or IOException or UnauthorizedAccessException;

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
