namespace RomTrace.Mcp.Protocol;

/// <summary>
/// A tool couldn't do what was asked. The message is sent to the agent as it is, so it must say
/// in plain words what's wrong and what to do about it.
/// </summary>
public sealed class ToolException : Exception
{
    public ToolException(string message)
        : base(message)
    {
    }

    public ToolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
