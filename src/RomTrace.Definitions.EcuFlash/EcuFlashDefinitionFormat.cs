using System.Xml;
using System.Xml.Linq;
using RomTrace.Definitions.Xml;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.EcuFlash;

/// <summary>
/// Reads EcuFlash's ECU definition files: XML, one file per ROM, which includes a shared base
/// file by its ID and gives only the tables it adds or changes.
/// </summary>
/// <remarks>
/// A file looks like this:
/// <code>
/// &lt;rom&gt;
///   &lt;romid&gt; &lt;xmlid&gt;...&lt;/xmlid&gt; ... &lt;/romid&gt;
///   &lt;include&gt;...&lt;/include&gt;
///   &lt;scaling name="..." .../&gt; ...
///   &lt;table name="..." address="..."/&gt; ...
/// &lt;/rom&gt;
/// </code>
/// A single &lt;rom&gt; that names a base in a base="..." attribute, or a file of many ROMs
/// in &lt;roms&gt;, is the other XML format's.
///
/// Anything in the file the editor doesn't use is skipped.
/// </remarks>
public sealed class EcuFlashDefinitionFormat : IRomDefinitionFormat
{
    // The biggest file read. These files hold one ROM each, and real ones are well under a
    // megabyte, so 32 MB leaves plenty of room. It's kept that low because RomTrace runs as a
    // 32-bit program on Windows, with under 2 GB of memory, and a loaded file takes several
    // times its size on disk.
    private const long LargestFileBytes = 32L * 1024 * 1024;

    private readonly long _largestFileBytes;

    public EcuFlashDefinitionFormat()
        : this(LargestFileBytes)
    {
    }

    /// <param name="largestFileBytes">the biggest file read; smaller in tests, so they needn't write a huge file</param>
    internal EcuFlashDefinitionFormat(long largestFileBytes)
    {
        _largestFileBytes = largestFileBytes;
    }

    public string Name => "EcuFlash";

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
            return IsEcuFlashRoot(reader.LocalName, reader.GetAttribute("base"));
        }
        catch (Exception ex) when (DefinitionXmlFile.IsReadProblem(ex))
        {
            // An .xml file whose start can't be read is taken as this format's, so that it's
            // named to the user as a file that couldn't be read, rather than passed over quietly.
            return true;
        }
    }

    /// <summary>
    /// The ROM's ID. Only the start of the file is read, up to the end of &lt;romid&gt;, as a
    /// folder of definitions can hold a thousand of these files.
    /// </summary>
    public FileRoms ReadRomIds(string file)
    {
        try
        {
            using FileStream stream = File.OpenRead(file);
            DefinitionXmlFile.CheckSizeAndNesting(stream, _largestFileBytes, stopAfterRomId: true);

            using XmlReader reader = DefinitionXmlFile.CreateReader(stream, _largestFileBytes);
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element || !IsEcuFlashRoot(reader.LocalName, reader.GetAttribute("base")))
            {
                return new FileRoms([], "it isn't an EcuFlash definition file.");
            }
            if (!MoveToRomId(reader))
            {
                return new FileRoms([], "it has no <romid>, so it can't be matched to a ROM.");
            }

            // Only <romid> itself is read: reading on past its end would read, and could fail on,
            // the rest of the file.
            using XmlReader romIdReader = reader.ReadSubtree();
            XElement romId = XElement.Load(romIdReader);
            return new FileRoms([EcuFlashElements.ReadRomId(romId)], null);
        }
        catch (Exception ex) when (DefinitionXmlFile.IsReadProblem(ex))
        {
            // A broken file is skipped, the same as a file without the ROM wanted.
            return new FileRoms([], DefinitionFileProblem.Describe(ex));
        }
    }

    public IReadOnlyList<DefinitionRom> LoadChain(string file, string xmlId, Func<string, string?> fileWithRom)
    {
        // A base file is included by many ROMs, and could be met twice in a chain that goes
        // wrong, so each file is read only once.
        var documentsByFile = new Dictionary<string, XDocument>();

        XDocument document = DefinitionXmlFile.DocumentForChain(file, documentsByFile, _largestFileBytes);
        XElement romElement = RomElementIn(document, xmlId)
            ?? throw new RomDefinitionException($"{Path.GetFileName(file)} has no ROM {MessageText.Shorten(xmlId)}.");
        var romsInChain = new List<RomInFile> { new(romElement, file) };

        // First the files of the chain are found, following each <include>. The tables are read
        // after, as a scaling is looked for in the ROM's own file first, even for a base's table:
        // so every file in the chain must be known before any table is read. The walk is used
        // only for its checks (a base that isn't found, a loop): what it returns is dropped, as
        // romsInChain is filled as it goes, with the same ROMs in the same order.
        DefinitionChain.Walk(EcuFlashElements.ReadRomHeader(romElement, file), baseId =>
        {
            string? baseFile = fileWithRom(baseId);
            if (baseFile is null)
            {
                return null;
            }
            XDocument baseDocument = DefinitionXmlFile.DocumentForChain(baseFile, documentsByFile, _largestFileBytes);
            XElement? baseElement = RomElementIn(baseDocument, baseId);
            if (baseElement is null)
            {
                return null;
            }
            romsInChain.Add(new RomInFile(baseElement, baseFile));
            return EcuFlashElements.ReadRomHeader(baseElement, baseFile);
        });

        // The last base is read first, as a ROM can place an axis by the name its base gives it.
        NamedScalings scalings = NamedScalings.From(romsInChain);
        var chain = new List<DefinitionRom>();
        for (int i = romsInChain.Count - 1; i >= 0; i--)
        {
            RomInFile rom = romsInChain[i];
            chain.Insert(0, EcuFlashElements.ReadRom(rom.Element, rom.File, scalings, bases: chain));
        }
        return chain;
    }

    /// <summary>
    /// Reads on to the ROM's &lt;romid&gt;, just inside the first element. False if there isn't one.
    /// </summary>
    private static bool MoveToRomId(XmlReader reader)
    {
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && DefinitionXmlFile.IsRomIdElement(reader))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// True for the first element of an EcuFlash file: a single &lt;rom&gt; with no base
    /// attribute. One with a base attribute is the other XML format's.
    /// </summary>
    private static bool IsEcuFlashRoot(string name, string? baseAttribute) => name == "rom" && baseAttribute is null;

    // The file's <rom>, if its <romid> has this <xmlid>, or null.
    private static XElement? RomElementIn(XDocument document, string xmlId)
    {
        XElement? rom = document.Root;
        if (rom is null || !IsEcuFlashRoot(rom.Name.LocalName, rom.Attribute("base")?.Value))
        {
            return null;
        }

        string? romXmlId = rom.Element("romid")?.Element("xmlid")?.Value.Trim();
        return DefinitionChain.SameId(romXmlId, xmlId) ? rom : null;
    }
}

/// <summary>
/// A &lt;rom&gt; element and the file it's in.
/// </summary>
internal sealed record RomInFile(XElement Element, string File);
