using System.Text.Json;

namespace RomTrace.AgentRom;

/// <summary>
/// Reads what the agent gave a tool. Whatever is wrong is a <see cref="ToolException"/> saying
/// which argument it is and what it should be. One that's null counts as not given.
/// </summary>
public sealed class ToolArguments(JsonElement arguments)
{
    public string? Text(string name)
    {
        JsonElement? value = Find(name);
        return value is null ? null : TextIn(value.Value, $"\"{name}\" must be text.");
    }

    public string RequiredText(string name) => Text(name) ?? throw new ToolException($"\"{name}\" is needed.");

    /// <summary>
    /// A number, or null if it isn't given. Never infinity, which a huge number like 1e999
    /// would be read as.
    /// </summary>
    public double? Number(string name)
    {
        JsonElement? value = Find(name);
        if (value is null)
        {
            return null;
        }
        if (value.Value.ValueKind != JsonValueKind.Number || !value.Value.TryGetDouble(out double number) || !double.IsFinite(number))
        {
            throw new ToolException($"\"{name}\" must be a number.");
        }
        return number;
    }

    public double RequiredNumber(string name) => Number(name) ?? throw new ToolException($"\"{name}\" is needed.");

    /// <summary>
    /// A whole number from <paramref name="lowest"/> to <paramref name="highest"/>, or
    /// <paramref name="ifNotGiven"/>.
    /// </summary>
    public int WholeNumber(string name, int ifNotGiven, int lowest, int highest = int.MaxValue)
    {
        double? number = Number(name);
        if (number is null)
        {
            return ifNotGiven;
        }
        if (number != Math.Floor(number.Value) || number < lowest || number > highest)
        {
            string range = highest == int.MaxValue ? $"{lowest} or more" : $"from {lowest} to {highest}";
            throw new ToolException($"\"{name}\" must be a whole number, {range}.");
        }
        return (int)number.Value;
    }

    /// <summary>
    /// True or false; false if it isn't given.
    /// </summary>
    public bool YesOrNo(string name)
    {
        JsonElement? value = Find(name);
        return value?.ValueKind switch
        {
            null or JsonValueKind.False => false,
            JsonValueKind.True => true,
            _ => throw new ToolException($"\"{name}\" must be true or false."),
        };
    }

    /// <summary>
    /// A list of text, or null if it isn't given.
    /// </summary>
    public List<string>? TextList(string name)
    {
        JsonElement? value = Find(name);
        if (value is null)
        {
            return null;
        }

        string problem = $"\"{name}\" must be a list of text.";
        if (value.Value.ValueKind != JsonValueKind.Array)
        {
            throw new ToolException(problem);
        }
        var texts = new List<string>();
        foreach (JsonElement item in value.Value.EnumerateArray())
        {
            texts.Add(TextIn(item, problem));
        }
        return texts;
    }

    /// <summary>
    /// An argument that has others in it, or null if it isn't given.
    /// </summary>
    public ToolArguments? Parts(string name)
    {
        JsonElement? value = Find(name);
        if (value is null)
        {
            return null;
        }
        if (value.Value.ValueKind != JsonValueKind.Object)
        {
            throw new ToolException($"\"{name}\" must be an object.");
        }
        return new ToolArguments(value.Value);
    }

    private JsonElement? Find(string name)
    {
        bool isGiven = arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null;
        return isGiven ? value : null;
    }

    private static string TextIn(JsonElement value, string problem)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ToolException(problem);
        }
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException ex)
        {
            // It has half a character in it, like "\ud800".
            throw new ToolException(problem, ex);
        }
    }
}
