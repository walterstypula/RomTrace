using System.Text.Json;

namespace SsmLogger.RomEditor;

/// <summary>
/// A recipe for a combined table: what the ECU really uses, made from two tables that are
/// stored apart. Its values are base + advance × IAM.
/// </summary>
/// <remarks>
/// Base and Advance each list table names to try, in order: the first one the ROM has is used.
/// Different definitions call the same table by different names.
/// </remarks>
/// <param name="Name">what the combined table is called in the list, e.g. "Total Timing Cruise"</param>
public sealed record TableStack(string Name, List<string> Base, List<string> Advance);

/// <summary>
/// The combined tables there can be: the built-in ones, and the user's own from
/// table-stacks.json.
/// </summary>
/// <remarks>
/// The file looks like this:
/// <code>
/// {
///   "stacks": [
///     { "name": "My Total Timing", "base": ["My Base Timing"], "advance": ["My Advance"] }
///   ]
/// }
/// </code>
/// A recipe in the file with the same name as a built-in one is used instead of it.
/// </remarks>
public static class TableStacks
{
    public const string FileName = "table-stacks.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Subaru's timing: the base timing, plus the most the ECU adds when there's no knock,
    /// which it scales by the IAM.
    /// </summary>
    public static readonly IReadOnlyList<TableStack> BuiltIn =
    [
        new("Total Timing Cruise",
            ["Base Timing Primary Cruise"],
            ["Knock Correction Advance Max Cruise", "Knock Correction Advance Max Primary Cruise (IAM)"]),
        new("Total Timing Non-Cruise",
            ["Base Timing Primary Non-Cruise"],
            ["Knock Correction Advance Max Non-Cruise", "Knock Correction Advance Max Primary Non-Cruise (IAM)"]),
    ];

    /// <summary>
    /// The built-in recipes, and the ones in <paramref name="path"/> if it's given and there.
    /// </summary>
    /// <exception cref="InvalidDataException">The file isn't as it should be.</exception>
    public static List<TableStack> Load(string? path)
    {
        var stacks = new List<TableStack>(BuiltIn);
        if (path is null || !File.Exists(path))
        {
            return stacks;
        }

        StacksFile? file;
        try
        {
            file = JsonSerializer.Deserialize<StacksFile>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} isn't written right: {ex.Message}");
        }

        foreach (TableStack? stack in file?.Stacks ?? [])
        {
            // Read from JSON, so anything can be missing, whatever the types say.
            if (stack is null || string.IsNullOrWhiteSpace(stack.Name) || IsEmpty(stack.Base) || IsEmpty(stack.Advance))
            {
                throw new InvalidDataException($"Each combined table in {path} needs a name, and the names of its base and advance tables.");
            }

            stacks.RemoveAll(s => s.Name == stack.Name);
            stacks.Add(stack);
        }
        return stacks;
    }

    private static bool IsEmpty(List<string>? names) => names is null || names.Count == 0;

    private sealed record StacksFile(List<TableStack?>? Stacks);
}
