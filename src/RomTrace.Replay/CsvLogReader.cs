using System.Globalization;
using System.Text;
using RomTrace.Core;
using RomTrace.Trace;

namespace RomTrace.Replay;

/// <summary>
/// Reads a CSV log that RomTrace wrote, so it can be played again.
/// </summary>
/// <remarks>
/// The file starts with a header: "Time", "Elapsed (ms)", then one column for each value, named
/// like "Engine Speed (rpm)". The header doesn't say which logger parameter each column is, so
/// that's looked up by name and units, so old logs can be read too. Two parameters can have the
/// same of both, so a column can be unsure: its values then have the IDs of all it could be.
///
/// An old log with a value written with a thousands comma ("1,234") and no quotes can't be
/// read: its rows have one value too many.
/// </remarks>
public static class CsvLogReader
{
    private const string ElapsedHeading = "Elapsed (ms)";

    /// <param name="file">the file's name, for messages</param>
    /// <param name="known">every value that can be logged, whatever the ECU, to tell which parameter each column is</param>
    /// <param name="keepTexts">false to keep only the numbers, for a caller that never shows the text, to use less memory</param>
    public static LoggedRun Read(string file, TextReader reader, IReadOnlyList<LoggableValue> known, bool keepTexts = true)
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
            columns.Add(ColumnFor(headings[i], known));
        }

        var times = new List<TimeSpan>();
        var rows = new List<IReadOnlyList<LiveValue>>();
        int wrongSizeLines = 0;
        string? line;
        while ((line = ReadCompleteLine(reader)) is not null)
        {
            List<string> fields = SplitLine(line);
            // A line with the wrong number of fields, or without its time, is skipped: it's
            // damaged, and its values would land in the wrong columns.
            if (fields.Count != headings.Count)
            {
                wrongSizeLines++;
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

        // Say why, rather than show a log with nothing in it.
        if (rows.Count == 0 && wrongSizeLines > 0)
        {
            throw new InvalidDataException(
                $"None of {file}'s rows can be read: each has a different number of values from its header. " +
                "A log from an older RomTrace that wrote numbers like 1,234 has rows like that.");
        }

        return new LoggedRun(file, times, rows);
    }

    /// <summary>
    /// How long a log runs: the time of its last complete row. Only the end of the file is read,
    /// so it's quick even for a long log. Null if there are no rows yet, or the last isn't a row.
    /// </summary>
    public static TimeSpan? LengthOf(Stream file)
    {
        // Far longer than a row, so the end of the file has the whole of the last one.
        const int BytesFromTheEnd = 8192;
        // Read once: a log being written grows meanwhile.
        long fileLength = file.Length;
        long start = Math.Max(0, fileLength - BytesFromTheEnd);
        file.Seek(start, SeekOrigin.Begin);
        byte[] bytes = new byte[fileLength - start];
        file.ReadExactly(bytes);
        string end = Encoding.UTF8.GetString(bytes);

        // Only the lines that end in a line break are whole. Anything after the last one is a row
        // still being written, so it doesn't count yet, just as when the log is read.
        int lastBreak = end.LastIndexOf('\n');
        if (lastBreak < 0)
        {
            return null;
        }
        string[] lines = end.Substring(0, lastBreak).Split('\n');

        // The last line that isn't blank. When the part read starts part way into the file, its
        // first line is only the end of a row, so it's left out.
        int firstWholeLine = start > 0 ? 1 : 0;
        for (int i = lines.Length - 1; i >= firstWholeLine; i--)
        {
            string line = lines[i].TrimEnd('\r'); // a Windows line break is \r\n
            if (line.Length == 0)
            {
                continue;
            }
            List<string> fields = SplitLine(line);
            if (fields.Count >= 2 && long.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long elapsed))
            {
                return TimeSpan.FromMilliseconds(elapsed);
            }
            return null; // the header: a log with no rows yet
        }
        return null;
    }

    // A column's heading, like "Engine Speed (rpm)", as its parameter's ID, name and units.
    // A value from a device has no ID.
    private static LiveValue ColumnFor(string heading, IReadOnlyList<LoggableValue> known)
    {
        string name = heading;
        string units = "";
        int unitsStart = heading.LastIndexOf(" (", StringComparison.Ordinal);
        if (unitsStart > 0 && heading.EndsWith(')'))
        {
            name = heading.Substring(0, unitsStart);
            units = heading.Substring(unitsStart + 2, heading.Length - unitsStart - 3);
        }

        List<string> ids = IdsFor(name, units, known);
        string id = ids.Count == 0 ? "" : ids[0];
        var column = new LiveValue(id, name, units, Text: "", Number: null);
        if (ids.Count > 1)
        {
            column = column with { OtherIds = ids.Skip(1).ToList() };
        }
        return column;
    }

    // The IDs of the parameters a column of this name and units could be. None for a device's.
    private static List<string> IdsFor(string name, string units, IReadOnlyList<LoggableValue> known)
    {
        var ofThatName = new List<string>();
        var inThoseUnits = new List<string>();
        foreach (LoggableValue value in known)
        {
            if (!string.Equals(value.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            // One parameter is listed once for each of its units.
            if (!ofThatName.Contains(value.Id))
            {
                ofThatName.Add(value.Id);
            }
            bool sameUnits = string.Equals(value.Units, units, StringComparison.OrdinalIgnoreCase);
            if (sameUnits && !inThoseUnits.Contains(value.Id))
            {
                inThoseUnits.Add(value.Id);
            }
        }

        // With an old log, the units may be written differently in logger.json by now. Then the
        // name is all there is to go by.
        return inThoseUnits.Count > 0 ? inThoseUnits : ofThatName;
    }

    // The next line, or null at the end of the file. A last line with no line break after it
    // counts as no line: it's still being written, or the power went part way through it, so a
    // value in it may be only partly there ("13" of "1350").
    private static string? ReadCompleteLine(TextReader reader)
    {
        var line = new StringBuilder();
        int c;
        while ((c = reader.Read()) != -1)
        {
            if (c == '\n')
            {
                return line.ToString().TrimEnd('\r'); // a Windows line break is \r\n
            }
            line.Append((char)c);
        }
        return null;
    }

    // The value as a number, or null for an empty field or one that isn't a number. A format
    // like "#,##0" writes thousands with commas, so those are allowed.
    private static double? NumberIn(string text)
    {
        if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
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
