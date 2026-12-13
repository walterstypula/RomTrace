using System.Text;

namespace RomTrace.Mcp.Protocol;

/// <summary>
/// One line the agent app sent.
/// </summary>
/// <param name="Text">the line, or "" if it was too long to keep</param>
/// <param name="TooLong">true if it was longer than a message may be, so it was passed over</param>
public sealed record IncomingLine(string Text, bool TooLong);

/// <summary>
/// Reads messages from the agent app: one on each line, in UTF-8.
/// </summary>
public sealed class MessageReader
{
    /// <summary>
    /// The longest line that's read, in bytes. The messages are small; without a limit, a line
    /// that never ends would fill the memory.
    /// </summary>
    public const int MaxLineBytes = 1024 * 1024;

    private readonly BufferedStream _input;

    public MessageReader(Stream input)
    {
        _input = new BufferedStream(input, 64 * 1024);
    }

    /// <summary>
    /// Waits for the next line. Null when there are no more.
    /// </summary>
    public IncomingLine? Read()
    {
        var line = new MemoryStream();
        bool tooLong = false;

        int next = _input.ReadByte();
        if (next == -1)
        {
            return null;
        }
        while (next != -1 && next != '\n')
        {
            if (line.Length < MaxLineBytes)
            {
                line.WriteByte((byte)next);
            }
            else
            {
                // Still read to its end, so the next message starts in the right place.
                tooLong = true;
            }
            next = _input.ReadByte();
        }

        if (tooLong)
        {
            return new IncomingLine("", TooLong: true);
        }
        return new IncomingLine(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length), TooLong: false);
    }
}
