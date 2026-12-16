using System.Text;
using System.Text.Json.Nodes;

namespace RomTrace.AgentRom;

/// <summary>
/// Sends and reads the link's messages: JSON objects, one on each line. What comes in can be
/// anything, so nothing here believes it, or keeps more of it than one message may hold.
/// </summary>
internal sealed class LinkLines(Stream stream)
{
    /// <summary>
    /// The longest line, in bytes, not counting the line break. Without a limit, a line that never
    /// ends would fill the memory.
    /// </summary>
    public const int MaxLineBytes = 1024 * 1024;

    private readonly byte[] _buffer = new byte[16 * 1024];
    private int _next;      // the first byte in the buffer not given out yet
    private int _end;       // just after the last one

    /// <summary>
    /// A message as the bytes of a line, ready to send.
    /// </summary>
    /// <exception cref="InvalidDataException">it's longer than a line may be</exception>
    public static byte[] ToLine(JsonObject message)
    {
        // Written this way, text in the message never has a real line break in it.
        byte[] line = Encoding.UTF8.GetBytes(message.ToJsonString() + "\n");
        if (line.Length - 1 > MaxLineBytes)
        {
            throw new InvalidDataException("That message is longer than 1 MB.");
        }
        return line;
    }

    public async Task SendAsync(byte[] line, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(line, cancellationToken);
    }

    /// <summary>
    /// Waits for the next line, and gives its bytes. Null if the other end has gone, even in the
    /// middle of a line.
    /// </summary>
    /// <exception cref="InvalidDataException">the line is too long, so nothing after it can be read either</exception>
    public async Task<byte[]?> ReadAsync(CancellationToken cancellationToken)
    {
        using var line = new MemoryStream();
        while (true)
        {
            if (_next == _end)
            {
                _next = 0;
                _end = 0; // so that a read that's cancelled leaves nothing to give out twice
                _end = await stream.ReadAsync(_buffer, cancellationToken);
                if (_end == 0)
                {
                    return null;
                }
            }

            int lineBreak = Array.IndexOf(_buffer, (byte)'\n', _next, _end - _next);
            int partEnd = lineBreak == -1 ? _end : lineBreak;
            if (line.Length + partEnd - _next > MaxLineBytes)
            {
                throw new InvalidDataException("A line longer than 1 MB came.");
            }
            line.Write(_buffer, _next, partEnd - _next);
            _next = partEnd;

            if (lineBreak != -1)
            {
                _next++; // past the line break
                return line.ToArray();
            }
        }
    }
}
