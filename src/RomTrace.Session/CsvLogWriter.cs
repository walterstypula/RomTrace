using System.Globalization;
using RomTrace.Core;

namespace RomTrace.Session;

/// <summary>
/// Writes log rows to a CSV file, which opens in Excel or any log viewer.
/// </summary>
public sealed class CsvLogWriter : IDisposable
{
    private readonly TextWriter _writer;
    private readonly IReadOnlyList<ILogParameter> _parameters;
    private TimeSpan? _firstRowElapsed;

    /// <summary>
    /// Makes a new CSV file at <paramref name="path"/> and writes its header. Returns null if a
    /// file with that name is already there: that file is left exactly as it was.
    /// </summary>
    public static CsvLogWriter? CreateNew(string path, IReadOnlyList<ILogParameter> parameters)
    {
        FileStream stream;
        try
        {
            // CreateNew fails if the file is there, rather than emptying it. Checking first isn't
            // enough on its own: another program could make the file between the check and this.
            stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
        catch (IOException) when (File.Exists(path))
        {
            return null;
        }

        StreamWriter writer;
        try
        {
            // The same text encoding as a StreamWriter opened by path: UTF-8, with no byte order mark.
            // AutoFlush hands every line to the operating system straight away, so a crash loses
            // nothing. A power cut can still lose the last moments, which the system hadn't yet
            // put on the disk; reading the log skips a last line that was cut off.
            writer = new StreamWriter(stream) { AutoFlush = true };
        }
        catch
        {
            // Nobody else has the file yet, so close it here, or it stays open (and locked).
            stream.Dispose();
            DeleteWithoutFailing(path);
            throw;
        }

        try
        {
            return new CsvLogWriter(writer, parameters);
        }
        catch
        {
            // The constructor has already closed the file. It's empty, or holds part of a header.
            DeleteWithoutFailing(path);
            throw;
        }
    }

    // Removes a file this writer has just made and couldn't set up, so no empty log is left behind.
    // We made it a moment ago, so it's ours to delete. If deleting fails, the error that got us
    // here matters more, so this one is ignored and an empty file is left.
    private static void DeleteWithoutFailing(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Writes to any writer, and disposes it when done. Tests use this to write somewhere that fails.
    /// </summary>
    public CsvLogWriter(TextWriter writer, IReadOnlyList<ILogParameter> parameters)
    {
        _parameters = parameters;
        _writer = writer;

        try
        {
            var header = new List<string> { "Time", "Elapsed (ms)" };
            header.AddRange(parameters.Select(p => Escape(p.DisplayName)));
            _writer.WriteLine(string.Join(",", header));
        }
        catch
        {
            // Nobody gets this CsvLogWriter to dispose, so close the file here, or it stays
            // open (and locked) until the garbage collector gets to it.
            try
            {
                _writer.Dispose();
            }
            catch
            {
                // Closing can fail too, for the same reason the header did. The header's error is
                // the one that says what went wrong, so it's the one passed on below.
            }

            throw;
        }
    }

    public void Write(LogRow row)
    {
        // Elapsed time in the file starts at 0, even if logging was switched on part way through reading.
        _firstRowElapsed ??= row.Elapsed;
        TimeSpan elapsed = row.Elapsed - _firstRowElapsed.Value;

        var fields = new List<string>
        {
            row.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
            ((long)elapsed.TotalMilliseconds).ToString(CultureInfo.InvariantCulture),
        };

        for (int i = 0; i < _parameters.Count; i++)
        {
            // A format like "#,##0" puts a comma in the value, so values are escaped too.
            fields.Add(Escape(_parameters[i].FormatValue(row.Values[i])));
        }

        _writer.WriteLine(string.Join(",", fields));
    }

    public void Dispose() => _writer.Dispose();

    // In CSV, text containing a comma or a quote has to be wrapped in quotes. A line break would
    // start a new row, so it becomes a space.
    private static string Escape(string text)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ');
        if (text.Contains(',') || text.Contains('"'))
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }
}
