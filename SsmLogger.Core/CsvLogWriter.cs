using System.Globalization;

namespace SsmLogger.Core;

/// <summary>
/// Writes log rows to a CSV file, which opens in Excel or any log viewer.
/// </summary>
public sealed class CsvLogWriter : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly IReadOnlyList<ILogParameter> _parameters;
    private TimeSpan? _firstRowElapsed;

    public CsvLogWriter(string path, IReadOnlyList<ILogParameter> parameters)
    {
        _parameters = parameters;

        // AutoFlush writes every line to disk straight away, so the file is still
        // good if the laptop loses power in the car.
        _writer = new StreamWriter(path) { AutoFlush = true };

        var header = new List<string> { "Time", "Elapsed (ms)" };
        header.AddRange(parameters.Select(p => Escape(p.DisplayName)));
        _writer.WriteLine(string.Join(",", header));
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
