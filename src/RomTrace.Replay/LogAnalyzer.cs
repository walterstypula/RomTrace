using System.Globalization;
using RomTrace.Trace;

namespace RomTrace.Replay;

/// <summary>
/// Goes through a log and finds the moments worth looking at: the pulls, the knocks, and any
/// boost spikes.
/// </summary>
public static class LogAnalyzer
{
    // A pull is the throttle held open while the engine speed climbs by at least this much, for
    // at least this long. That leaves out a quick overtake or a burst of throttle.
    private const double FullThrottlePercent = 80;
    private const double MinPullRpmRise = 1000;
    private static readonly TimeSpan MinPullLength = TimeSpan.FromSeconds(2);

    // Even a high gear climbs faster than this flat out. Slower is just driving up through the revs.
    private const double MinPullRpmPerSecond = 150;

    // Engine speed within this much of the lowest is still running flat, before the climb begins.
    private const double FlatRpmWobble = 50;

    // The engine speed wobbles a little from row to row, and that doesn't end a pull. A bigger
    // drop does: a gear change, or lifting off.
    private const double AllowedRpmDip = 150;

    // Knocks this close together are counted as one event, or a rattle would fill the list.
    private static readonly TimeSpan SameKnockGap = TimeSpan.FromSeconds(2);

    // A spike is boost peaking this far above where it settles a moment later. Looking only a
    // moment later means boost that slowly falls away as the revs rise doesn't count.
    private const double SpikePsi = 2;
    private const double SpikeKpa = 14;
    private const double SpikeBar = 0.14;
    private const double HectopascalsPerKilopascal = 10;
    private static readonly TimeSpan SettleFrom = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan SettleTo = TimeSpan.FromSeconds(1.5);

    public static LogAnalysisMessage Analyze(LoggedRun run, KnockSettings knockSettings)
    {
        List<AnalysisColumn> columns = ColumnsOf(run, knockSettings);
        AnalysisColumn? rpm = ColumnWithRole(columns, "rpm");
        AnalysisColumn? boost = ColumnWithRole(columns, "boost");
        AnalysisColumn? throttle = ColumnWithRole(columns, "throttle");
        AnalysisColumn? knock = ColumnWithRole(columns, "knock");

        var events = new List<LogEvent>();
        if (rpm is not null)
        {
            List<RowRange> pulls = FindPulls(run, rpm, throttle);
            for (int i = 0; i < pulls.Count; i++)
            {
                events.Add(PullEvent(run, pulls[i], i + 1, rpm, boost));
                if (boost is not null && BoostSpikeIn(run, pulls[i], rpm, boost) is LogEvent spike)
                {
                    events.Add(spike);
                }
            }
        }
        foreach (RowRange knockRows in FindKnocks(run, knockSettings))
        {
            events.Add(KnockEvent(run, knockRows, knock, rpm, boost));
        }

        return new LogAnalysisMessage(
            run.File,
            run.Times.Select(time => time.TotalMilliseconds).ToList(),
            columns,
            events.OrderBy(found => found.StartMs).ToList());
    }

    // The rows from First to Last, counting both.
    private readonly record struct RowRange(int First, int Last);

    private static List<AnalysisColumn> ColumnsOf(LoggedRun run, KnockSettings knockSettings)
    {
        var columns = new List<AnalysisColumn>();
        if (run.Rows.Count == 0)
        {
            return columns;
        }

        List<string> names = run.Rows[0].Select(value => value.Name).ToList();
        string[] roles = LogColumnRoles.Assign(names, knockSettings);
        for (int i = 0; i < names.Count; i++)
        {
            var values = new List<double?>(run.Rows.Count);
            foreach (IReadOnlyList<LiveValue> row in run.Rows)
            {
                values.Add(row[i].Number);
            }
            columns.Add(new AnalysisColumn(names[i], run.Rows[0][i].Units, roles[i], values));
        }
        return columns;
    }

    private static AnalysisColumn? ColumnWithRole(List<AnalysisColumn> columns, string role)
    {
        return columns.FirstOrDefault(column => column.Role == role);
    }

    // Without a throttle column, any good climb in engine speed counts.
    private static List<RowRange> FindPulls(LoggedRun run, AnalysisColumn rpm, AnalysisColumn? throttle)
    {
        var pulls = new List<RowRange>();
        int? first = null;  // where the pull being followed began, or null when there's none
        int peakRow = 0;    // the row with the highest engine speed so far in that pull
        double peak = 0;

        for (int i = 0; i < run.Rows.Count; i++)
        {
            double? reading = rpm.Values[i];
            double? opening = throttle?.Values[i];
            // A missed reading neither carries a pull on nor ends it.
            if (reading is null || (throttle is not null && opening is null))
            {
                continue;
            }

            double speed = reading.Value;
            // By here, opening can only be null if no throttle was logged.
            bool footDown = opening is null || opening.Value >= FullThrottlePercent;
            bool carriesOn = first is not null && footDown && speed >= peak - AllowedRpmDip;
            if (carriesOn)
            {
                if (speed > peak)
                {
                    peak = speed;
                    peakRow = i;
                }
                continue;
            }

            if (first is not null)
            {
                KeepIfAPull(run, rpm, first.Value, peakRow, pulls);
            }
            first = footDown ? i : null;
            peakRow = i;
            peak = speed;
        }
        if (first is not null)
        {
            KeepIfAPull(run, rpm, first.Value, peakRow, pulls);
        }
        return pulls;
    }

    // Keeps only the climb itself: from where the speed starts rising, up to its peak. Time spent
    // running flat before it, or held at the limiter after, isn't part of the pull.
    private static void KeepIfAPull(LoggedRun run, AnalysisColumn rpm, int first, int peakRow, List<RowRange> pulls)
    {
        var climb = new RowRange(WhereTheClimbBegins(rpm, first, peakRow), peakRow);
        double rise = Highest(rpm, climb) - Lowest(rpm, climb);
        TimeSpan length = run.Times[climb.Last] - run.Times[climb.First];

        bool climbedEnough = rise >= MinPullRpmRise;
        bool longEnough = length >= MinPullLength;
        bool fastEnough = rise / length.TotalSeconds >= MinPullRpmPerSecond;
        if (climbedEnough && longEnough && fastEnough)
        {
            pulls.Add(climb);
        }
    }

    // The last row, before the peak, where the speed was still down at its lowest.
    private static int WhereTheClimbBegins(AnalysisColumn rpm, int first, int peakRow)
    {
        double lowest = Lowest(rpm, new RowRange(first, peakRow));
        int begins = first;
        for (int i = first; i <= peakRow; i++)
        {
            if (rpm.Values[i] is double speed && speed <= lowest + FlatRpmWobble)
            {
                begins = i;
            }
        }
        return begins;
    }

    private static LogEvent PullEvent(LoggedRun run, RowRange pull, int number, AnalysisColumn rpm, AnalysisColumn? boost)
    {
        string detail = $"{Whole(Lowest(rpm, pull))} to {Whole(Highest(rpm, pull))} rpm";
        if (boost is not null && ValuesIn(boost, pull).Any())
        {
            detail += $", {OneDecimal(Highest(boost, pull))} {boost.Units}";
        }
        return new LogEvent("pull", $"Pull {number}", MsAt(run, pull.First), MsAt(run, pull.Last), detail);
    }

    private static LogEvent? BoostSpikeIn(LoggedRun run, RowRange pull, AnalysisColumn rpm, AnalysisColumn boost)
    {
        double? spikeSize = SpikeSizeFor(boost.Units);
        int? highestRow = HighestRow(boost, pull);
        if (spikeSize is null || highestRow is null)
        {
            return null;
        }

        int peakRow = highestRow.Value;
        double peak = Highest(boost, pull);

        var settled = new List<double>();
        for (int i = peakRow + 1; i <= pull.Last; i++)
        {
            TimeSpan afterPeak = run.Times[i] - run.Times[peakRow];
            if (afterPeak >= SettleFrom && afterPeak <= SettleTo && boost.Values[i] is double value)
            {
                settled.Add(value);
            }
        }
        if (settled.Count == 0 || peak - settled.Average() < spikeSize.Value)
        {
            return null;
        }

        string detail = $"{OneDecimal(peak)} {boost.Units}";
        if (rpm.Values[peakRow] is double speed)
        {
            detail += $" at {Whole(speed)} rpm";
        }
        detail += $", settling at {OneDecimal(settled.Average())}";
        return new LogEvent("boost", "Boost spike", MsAt(run, peakRow), MsAt(run, peakRow), detail);
    }

    // The first row with the highest value, or null if the column has no values in these rows.
    private static int? HighestRow(AnalysisColumn column, RowRange rows)
    {
        int? highestRow = null;
        double highest = double.MinValue;
        for (int i = rows.First; i <= rows.Last; i++)
        {
            if (column.Values[i] is double value && value > highest)
            {
                highest = value;
                highestRow = i;
            }
        }
        return highestRow;
    }

    // How big a spike is depends on the units boost was logged in. Only the first word counts,
    // as units can go on to say what the pressure is measured against. For units it doesn't
    // know, null: it's better to say nothing than to guess.
    private static double? SpikeSizeFor(string units)
    {
        string firstWord = units.Split(' ')[0];
        return firstWord.ToLowerInvariant() switch
        {
            "psi" => SpikePsi,
            "kpa" => SpikeKpa,
            "hpa" => SpikeKpa * HectopascalsPerKilopascal,
            "bar" => SpikeBar,
            _ => null,
        };
    }

    private static List<RowRange> FindKnocks(LoggedRun run, KnockSettings knockSettings)
    {
        var knocks = new List<RowRange>();
        var watcher = new KnockWatcher();
        for (int i = 0; i < run.Rows.Count; i++)
        {
            if (!watcher.HeardKnock(run.Rows[i], knockSettings))
            {
                continue;
            }

            bool sameAsLast = knocks.Count > 0 && run.Times[i] - run.Times[knocks[^1].Last] <= SameKnockGap;
            if (sameAsLast)
            {
                knocks[^1] = knocks[^1] with { Last = i };
            }
            else
            {
                knocks.Add(new RowRange(i, i));
            }
        }
        return knocks;
    }

    private static LogEvent KnockEvent(LoggedRun run, RowRange knockRows, AnalysisColumn? knockColumn, AnalysisColumn? rpm, AnalysisColumn? boost)
    {
        var conditions = new List<string>();
        if (rpm?.Values[knockRows.First] is double speed)
        {
            conditions.Add($"{Whole(speed)} rpm");
        }
        if (boost?.Values[knockRows.First] is double pressure)
        {
            conditions.Add($"{OneDecimal(pressure)} {boost.Units}");
        }

        string detail = "";
        if (knockColumn is not null && ColumnFellAt(knockColumn, knockRows))
        {
            detail = $"{TwoDecimals(Lowest(knockColumn, knockRows))} {knockColumn.Units} ";
        }
        if (conditions.Count > 0)
        {
            detail += "at " + string.Join(", ", conditions);
        }
        return new LogEvent("knock", "Knock", MsAt(run, knockRows.First), MsAt(run, knockRows.Last), detail.Trim());
    }

    // Knock can be heard from another value, like a count going up. Then the correction hasn't
    // moved, and its number would only say nothing happened.
    private static bool ColumnFellAt(AnalysisColumn column, RowRange rows)
    {
        // The last number before the knock, going back over any missed readings.
        double? before = null;
        for (int i = rows.First - 1; i >= 0 && before is null; i--)
        {
            before = column.Values[i];
        }
        if (before is null)
        {
            return false;
        }

        foreach (double value in ValuesIn(column, rows))
        {
            if (value < before.Value)
            {
                return true;
            }
        }
        return false;
    }

    private static double MsAt(LoggedRun run, int row) => run.Times[row].TotalMilliseconds;

    private static double Highest(AnalysisColumn column, RowRange rows) => ValuesIn(column, rows).DefaultIfEmpty(0).Max();

    private static double Lowest(AnalysisColumn column, RowRange rows) => ValuesIn(column, rows).DefaultIfEmpty(0).Min();

    private static IEnumerable<double> ValuesIn(AnalysisColumn column, RowRange rows)
    {
        for (int i = rows.First; i <= rows.Last; i++)
        {
            if (column.Values[i] is double value)
            {
                yield return value;
            }
        }
    }

    private static string Whole(double value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string OneDecimal(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    private static string TwoDecimals(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
