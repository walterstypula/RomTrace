using System.IO.Ports;
using Microsoft.Extensions.Logging;

namespace SsmLogger.Core;

/// <summary>
/// Talks to the ECU through a serial (COM port) cable, such as a Tactrix OpenPort 1.3
/// or a generic KKL / VAG-COM cable.
/// </summary>
public sealed class SerialEcuConnection : IEcuConnection
{
    private readonly SerialPort _port;
    private byte[]? _fastPollRequest;   // the request the ECU keeps answering; null unless fast polling
    private int _fastPollAddressCount;
    private readonly ILogger? _packetLogger; // null unless the caller wants packets logged

    /// <param name="packetLogger">Where to write every packet sent and received, or null for nowhere.</param>
    public SerialEcuConnection(string portName, ILogger? packetLogger = null)
    {
        _packetLogger = packetLogger;
        // SSM always runs at 4800 baud, 8 data bits, no parity, 1 stop bit.
        _port = new SerialPort(portName, 4800, Parity.None, 8, StopBits.One)
        {
            ReadTimeout = 1000,
            WriteTimeout = 1000,
        };
        _port.Open();
    }

    public static string[] GetPortNames() => SerialPort.GetPortNames();

    public EcuInfo ReadEcuInfo()
    {
        byte[] response = SendRequest(SsmPacket.CreateEcuInitRequest());
        return EcuInfo.FromInitResponse(response);
    }

    public byte[] ReadAddresses(IReadOnlyList<int> addresses)
    {
        // One request can only hold so many addresses, so a long list is split into several requests.
        var values = new List<byte>(addresses.Count);
        foreach (int[] chunk in addresses.Chunk(SsmPacket.MaxAddressesPerRequest))
        {
            byte[] response = SendRequest(SsmPacket.CreateReadAddressesRequest(chunk));
            if (response.Length != chunk.Length)
            {
                throw new InvalidDataException($"Asked for {chunk.Length} bytes but the ECU sent {response.Length}.");
            }
            values.AddRange(response);
        }

        return values.ToArray();
    }

    public void StartFastPolling(IReadOnlyList<int> addresses)
    {
        byte[] request = SsmPacket.CreateFastPollRequest(addresses);

        // Throw away anything left over from an earlier failed request, so we start in sync.
        _port.DiscardInBuffer();
        LogPacket("Sent", request);
        _port.Write(request, 0, request.Length);
        try
        {
            SsmPacket.ReadEcho(_port.BaseStream, request);
        }
        catch (TimeoutException ex)
        {
            throw EcuDidNotAnswer(ex);
        }

        _fastPollRequest = request;
        _fastPollAddressCount = addresses.Count;
    }

    public byte[] ReadNextFastPoll()
    {
        byte[] request = _fastPollRequest ?? throw new InvalidOperationException("Call StartFastPolling first.");

        // No echo this time: we didn't send anything. The ECU just sent its next answer.
        byte[] response;
        try
        {
            response = SsmPacket.ReadResponseWithoutEcho(_port.BaseStream, request);
        }
        catch (TimeoutException ex)
        {
            throw EcuDidNotAnswer(ex);
        }

        LogPacket("Received data", response);

        if (response.Length != _fastPollAddressCount)
        {
            throw new InvalidDataException($"Asked for {_fastPollAddressCount} bytes but the ECU sent {response.Length}.");
        }

        return response;
    }

    public void StopFastPolling()
    {
        _fastPollRequest = null;
        _packetLogger?.LogDebug("Sent a line break, to stop fast polling");

        // Interrupt the ECU with a "break": the line held low for about 20 ms, the time ten
        // bytes take at 4800 baud (each byte is 10 bits on the wire, about 2 ms). Bytes can't
        // do quite the same, because each one ends with the line going high again. This is what RomRaider does with a serial cable.
        _port.BreakState = true;
        Thread.Sleep(20);
        _port.BreakState = false;

        // Throw away the rest of the answer the ECU was part way through (and any junk the
        // break itself left), until the line has been quiet for a moment. (Give up after a second, whatever happens.)
        for (int i = 0; i < 10; i++)
        {
            Thread.Sleep(100);
            if (_port.BytesToRead == 0)
            {
                return;
            }

            _port.DiscardInBuffer();
        }
    }

    public void Dispose() => _port.Dispose();

    private byte[] SendRequest(byte[] request)
    {
        // Throw away anything left over from an earlier failed request, so we start in sync.
        _port.DiscardInBuffer();
        LogPacket("Sent", request);
        _port.Write(request, 0, request.Length);

        byte[] response;
        try
        {
            response = SsmPacket.ReadResponse(_port.BaseStream, request);
        }
        catch (TimeoutException ex)
        {
            throw EcuDidNotAnswer(ex);
        }

        LogPacket("Received data", response);
        return response;
    }

    // Only the data from the ECU's answers is logged: SsmPacket reads and checks the rest.
    private void LogPacket(string sentOrReceived, byte[] bytes)
    {
        _packetLogger?.LogDebug("{SentOrReceived} {Packet}", sentOrReceived, SsmPacket.ToHex(bytes));
    }

    // A timeout, saying in plain words what it usually means.
    private static TimeoutException EcuDidNotAnswer(TimeoutException ex) =>
        new("The ECU did not answer. Check the cable and make sure the ignition is on.", ex);
}
