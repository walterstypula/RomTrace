using System.Globalization;
using System.Text;
using RomTrace.Trace;

namespace RomTrace.Replay;

/// <summary>
/// Reads a CSV log that RomTrace wrote, so it can be played again.
/// </summary>
/// <remarks>
/// The file starts with a header: "Time", "Elapsed (ms)", then one column for each value, named
/// like "Engine Speed (rpm)". The header doesn't say which logger parameter each column is, so
/// that's looked up by name. Any log RomTrace has written can be read this way, old ones too.
/// </remarks>
public static class CsvLogReader
{
    private const string ElapsedHeading = "Elapsed (ms)";

    /// <param name="file">the file's name, for messages</param>
    /// <param name="idsByName">each logger parameter's ID by its name, e.g. "Engine Speed" to "P8"</param>
    /// <param name="keepTexts">false to keep only the numbers, for a caller that never shows the text, to use less memory</param>
    public static LoggedRun Read(string file, TextReader reader, IReadOnlyDictionary<string, string> idsByName, bool keepTexts = true)
    {
        string header = reader.ReadLine() ?? throw new InvalidDataException($"{file} is empty.");
        List<string> headings = SplitLine(header);
        if (headings.Count < 2 || headings[1] != ElapsedHeading)
        {
            throw new InvalidDataException($"{file} isn't a RomTrace log: its second column isn't \"{ElapsedHeading}\".");
        }

        var columns = new List<LiveValue>(); // a value for each column, with no reading yet
        for (int i = 2; i < headings.Count; i++)
        {
            columns.Add(ColumnFor(headings[i], idsByName));
        }

        var times = new List<TimeSpan>();
        var rows = new List<IReadOnlyList<LiveValue>>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            List<string> fields = SplitLine(line);
            // A line that's short of fields, or without its time, is skipped: the last line of
            // a log cut off when the power went, say.
            if (fields.Count < headings.Count)
            {
                continue;
            }
            if (!long.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long elapsed))
            {
                continue;
            }

            var values = new List<LiveValue>();
            for (int i = 0; i < columns.Count; i++)
            {
                string text = fields[i + 2];
                values.Add(columns[i] with { Text = keepTexts ? text : "", Number = NumberIn(text) });
            }
            times.Add(TimeSpan.FromMilliseconds(elapsed));
            rows.Add(values);
        }

        return new LoggedRun(file, times, rows);
    }

    // A column's heading, like "Engine Speed (rpm)", as its parameter's ID, name and units.
    // A value from a device has no ID.
    private static LiveValue ColumnFor(string heading, IReadOnlyDictionary<string, string> idsByName)
    {
        string name = heading;
        string units = "";
        int unitsStart = heading.LastIndexOf(" (", StringComparison.Ordinal);
        if (unitsStart > 0 && heading.EndsWith(')'))
        {
            name = heading.Substring(0, unitsStart);
            units = heading.Substring(unitsStart + 2, heading.Length - unitsStart - 3);
        }

        string id = "";
        if (idsByName.TryGetValue(name, out string? found))
        {
            id = found;
        }
        return new LiveValue(id, name, units, Text: "", Number: null);
    }

    // The value as a number, or null for an empty field or one that isn't a number.
    private static double? NumberIn(string text)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
        {
            return number;
        }
        return null;
    }

    // Splits a CSV line into its fields. A field in quotes can have commas in it, and two
    // quotes in a row ("") stand for one quote.
    private static List<string> SplitLine(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++; // the second quote is used up too
                }
                else if (c == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }
        fields.Add(field.ToString());
        return fields;
    }
}
