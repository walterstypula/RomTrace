using System.Globalization;
using System.Text.Json.Nodes;
using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// What every tool's answer does the same way: numbers, and long lists given a part at a time.
/// </summary>
public static class Answer
{
    /// <summary>
    /// The argument that says where to start in a long list.
    /// </summary>
    public static readonly ToolArgument From = new("from", "integer",
        "Which one to start at, counting from 1. To get the rest of a long list, give the \"next\" from the answer before.");

    /// <summary>
    /// A number with up to 7 significant digits: what a ROM's values can hold, without the long
    /// tails that working them out leaves (0.30000000000000004). Null if it isn't a number.
    /// </summary>
    public static JsonNode? Number(double? number)
    {
        if (number is null || !double.IsFinite(number.Value))
        {
            return null;
        }
        double rounded = double.Parse(number.Value.ToString("G7", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        // A tiny negative number can round to -0, which would only puzzle the reader.
        return JsonValue.Create(rounded == 0 ? 0 : rounded);
    }

    /// <summary>
    /// The same number, to put in a sentence.
    /// </summary>
    public static string NumberText(double number) => Number(number)?.ToJsonString() ?? "not a number";

    /// <summary>
    /// A time in a log, in whole milliseconds. All its digits are kept: a long log has times of
    /// more than 7.
    /// </summary>
    public static long Milliseconds(double ms) => (long)Math.Round(ms);

    /// <summary>
    /// Adds part of a list to an answer, with how many there are and where the next part starts.
    /// </summary>
    /// <param name="from">which item to start at, counting from 1</param>
    /// <param name="most">how many items to give at most</param>
    public static void AddPage<T>(JsonObject answer, string name, IReadOnlyList<T> items, int from, int most, Func<T, JsonNode?> describe)
    {
        var page = new JsonArray();
        foreach (T item in items.Skip(from - 1).Take(most))
        {
            page.Add(describe(item));
        }

        answer["total"] = items.Count;
        answer[name] = page;
        int next = from + page.Count;
        if (page.Count > 0 && next <= items.Count)
        {
            answer["next"] = next;
        }
    }

    public static JsonArray TextArray(IEnumerable<string> texts)
    {
        var array = new JsonArray();
        foreach (string text in texts)
        {
            array.Add(text);
        }
        return array;
    }
}
