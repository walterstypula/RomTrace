using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Xml;

/// <summary>
/// Reads the texts and numbers in a definition file's elements. A number that can't be used is
/// noted as a problem, with the line it's on.
/// </summary>
public static class DefinitionElements
{
    /// <summary>
    /// The trimmed text of the first child element with this name, like
    /// &lt;xmlid&gt;MADE0001&lt;/xmlid&gt;, or null if there isn't one.
    /// </summary>
    public static string? ChildText(XElement parent, string name) => parent.Element(name)?.Value.Trim();

    /// <summary>
    /// The attribute as a whole number, or null if the element doesn't have it, or if it's
    /// there but isn't a whole number. Then a problem is noted.
    /// </summary>
    /// <param name="shortenValue">true to cut a very long value short in the problem</param>
    public static int? WholeNumber(XElement element, string name, string file, FirstProblem problem, bool shortenValue)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is null)
        {
            return null;
        }
        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            return value;
        }

        // A size read wrongly would put the table's cells over the wrong bytes, so it's never
        // guessed at or passed over: the table is left out.
        string shownValue = shortenValue ? MessageText.Shorten(text) : text;
        problem.Note(AtLine(element, file, $"{name}=\"{shownValue}\" isn't a whole number."));
        return null;
    }

    /// <summary>
    /// A scaling's min or max: the attribute as a number, like "0.5" or ".5", or null if the
    /// element doesn't have it, or if it's there but isn't a number, or is infinity or NaN.
    /// Then a problem is noted.
    /// </summary>
    /// <param name="shortenValue">true to cut a very long value short in the problem</param>
    public static double? Limit(XElement element, string name, string file, FirstProblem problem, bool shortenValue)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is null)
        {
            return null;
        }

        string shownValue = shortenValue ? MessageText.Shorten(text) : text;
        if (!TryReadNumber(text, out double value))
        {
            // Dropping a limit would let a value be set past it, so a limit that can't be read
            // is never passed over: the table is left out.
            problem.Note(AtLine(element, file, $"{name}=\"{shownValue}\" isn't a number."));
            return null;
        }
        if (!double.IsFinite(value))
        {
            // "1e999" reads as infinity. A limit of infinity, or NaN, isn't a limit, and the
            // table couldn't be saved again, so it's left out too.
            problem.Note(AtLine(element, file, $"{name}=\"{shownValue}\" isn't a number RomTrace can use."));
            return null;
        }
        return value;
    }

    public static bool TryReadNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// A problem with where it is, like "line 12 of defs.xml: ...". Only the file's name is
    /// given, not its folder.
    /// </summary>
    public static string AtLine(XElement element, string file, string problem) =>
        $"line {LineOf(element)} of {Path.GetFileName(file)}: {problem}";

    /// <summary>
    /// The line the element starts on, or 0 if the file was read without line numbers.
    /// </summary>
    public static int LineOf(XElement element) => element is IXmlLineInfo lineInfo ? lineInfo.LineNumber : 0;

    public static bool AllBlank(List<string> texts)
    {
        foreach (string text in texts)
        {
            if (text.Length > 0)
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>
/// The first reason found that a table or axis can't be used. Later ones are dropped, as one
/// reason is enough to leave it out.
/// </summary>
public sealed class FirstProblem
{
    public string? Text { get; private set; }

    public void Note(string problem)
    {
        Text ??= problem;
    }
}
