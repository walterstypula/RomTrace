using System.Globalization;
using SsmLogger.Core;

namespace SsmLogger.Session;

/// <summary>
/// Writes log rows to a CSV file, which opens in Excel or any log viewer.
/// </summary>
public sealed class CsvLogWriter : IDisposable
{
    private readonly TextWriter _writer;
    private readonly IReadOnlyList<ILogParameter> _parameters;
    private TimeSpan? _firstRowElapsed;

    public CsvLogWriter(string path, IReadOnlyList<ILogParameter> parameters)
        // AutoFlush writes every line to disk straight away, so the file is still
        // good if the laptop loses power in the car.
        : this(new StreamWriter(path) { AutoFlush = true }, parameters)
    {
    }

    /// <summary>
    /// Writes to any writer, and disposes it when done. Tests use this to write somewhere that fails.
    /// </summary>
    public CsvLogWriter(TextWriter writer, IReadOnlyList<ILogParameter> parameters)
    {
        _parameters = parameters;
        _writer = writer;

        var header = new List<string> { "Time", "Elapsed (ms)" };
        header.AddRange(parameters.Select(p => Escape(p.DisplayName)));
        try
        {
            _writer.WriteLine(string.Join(",", header));
        }
        catch
        {
            // Nobody gets this CsvLogWriter to dispose, so close the file here, or it stays
            // open (and locked) until the garbage collector gets to it.
            _writer.Dispose();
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
            fields.Add(_parameters[i].FormatValue(row.Values[i]));
        }

        _writer.WriteLine(string.Join(",", fields));
    }

    public void Dispose() => _writer.Dispose();

    // In CSV, text containing a comma or a quote has to be wrapped in quotes.
    private static string Escape(string text)
    {
        if (text.Contains(',') || text.Contains('"'))
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }
}
