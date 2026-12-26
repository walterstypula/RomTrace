using System.Xml;
using System.Xml.Linq;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Xml;

/// <summary>
/// Reads an XML definition file safely: one that's too big or nested too deep is refused, and
/// nothing it names is fetched. The biggest size is the caller's, as it depends on the format.
/// </summary>
public static class DefinitionXmlFile
{
    // The most levels one element is read inside another. A real file has a ROM, a table, an
    // axis, a scaling and its values, only a few levels. A file nested far deeper is refused
    // before it's loaded: loading it would take minutes, and reading tables inside tables that
    // deep could run out of stack.
    private const int DeepestNesting = 32;

    /// <summary>
    /// A reader for the file, from where the stream is.
    /// </summary>
    /// <remarks>
    /// Some files start with a DOCTYPE line, which the XML reader refuses unless told to skip it.
    /// Nothing a file names is ever fetched, from the disk or the internet. The character limit
    /// stops a huge file from filling the memory. Every character takes at least one byte, so a
    /// file small enough to be read never reaches it, and a file too big gets the plainer
    /// "too big" message first.
    /// </remarks>
    public static XmlReader CreateReader(Stream stream, long largestFileBytes) =>
        XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = largestFileBytes,
        });

    /// <summary>
    /// The whole file, for reading a ROM's tables: from <paramref name="documentsByFile"/> if
    /// it's been read already, otherwise read now and kept there.
    /// </summary>
    /// <exception cref="RomDefinitionException">the file can't be read</exception>
    public static XDocument DocumentForChain(string file, Dictionary<string, XDocument> documentsByFile, long largestFileBytes)
    {
        if (documentsByFile.TryGetValue(file, out XDocument? document))
        {
            return document;
        }

        try
        {
            document = LoadDocument(file, largestFileBytes);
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
    public static XDocument LoadDocument(string file, long largestFileBytes)
    {
        using FileStream stream = File.OpenRead(file);

        // The nesting is checked in a quick first pass, before the file is loaded: loading a
        // very deeply nested file takes far longer than reading through it.
        CheckSizeAndNesting(stream, largestFileBytes, stopAfterRomId: false);

        using XmlReader reader = CreateReader(stream, largestFileBytes);
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    /// <summary>
    /// Checks the file's size, then reads through it, without keeping any of it, to check how
    /// deep it's nested. The stream is left at the start of the file again.
    /// </summary>
    /// <param name="stopAfterRomId">true to stop at the end of &lt;romid&gt;, when only that is going to be read</param>
    /// <exception cref="XmlException">
    /// the file is too big, an element is more than <see cref="DeepestNesting"/> levels down, or
    /// the file isn't XML
    /// </exception>
    public static void CheckSizeAndNesting(FileStream stream, long largestFileBytes, bool stopAfterRomId)
    {
        if (stream.Length > largestFileBytes)
        {
            throw new XmlException($"it's over {largestFileBytes / (1024 * 1024)} MB, too big for a definition file.");
        }

        using XmlReader reader = CreateReader(stream, largestFileBytes);
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.Depth > DeepestNesting)
            {
                throw new XmlException($"it's nested more than {DeepestNesting} levels deep, deeper than any definition file.");
            }

            bool atRomIdEnd = reader.NodeType == XmlNodeType.EndElement || reader.IsEmptyElement;
            if (stopAfterRomId && atRomIdEnd && IsRomIdElement(reader))
            {
                break;
            }
        }
        stream.Position = 0;
    }

    /// <summary>
    /// True when the reader is on &lt;romid&gt; or &lt;/romid&gt; just inside the file's first element.
    /// </summary>
    public static bool IsRomIdElement(XmlReader reader) => reader.Depth == 1 && reader.LocalName == "romid";

    /// <summary>
    /// True for the ways reading a file can fail that mean the file is the problem, not RomTrace:
    /// it's gone or locked, it isn't XML, or it's in an encoding .NET doesn't have.
    /// </summary>
    public static bool IsReadProblem(Exception ex) =>
        ex is XmlException or IOException or UnauthorizedAccessException;
}
