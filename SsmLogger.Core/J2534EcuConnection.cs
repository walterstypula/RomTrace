using System.Diagnostics;
using J2534;
using Microsoft.Extensions.Logging;

namespace SsmLogger.Core;

/// <summary>
/// Talks to the ECU through a J2534 pass-thru cable, such as a Tactrix OpenPort 2.0.
/// </summary>
/// <remarks>
/// SSM runs over J2534's ISO 9141 protocol at 4800 baud. The cable takes care of the
/// K-line timing: we hand it a whole request packet and it hands back whole messages.
/// The J2534 calls themselves live in the separate J2534 library.
/// </remarks>
public sealed class J2534EcuConnection : IEcuConnection
{
    private const int TimeoutMs = 1000;

    private readonly PassThruApi _api;
    private readonly uint? _deviceId;   // null if opening the device failed
    private readonly uint? _channelId;  // null if connecting failed

    // Bytes from the cable that aren't part of a whole packet yet. While fast polling, the ECU's
    // answers come one straight after another, so one message from the cable might hold the
    // end of one answer and the start of the next. The start is kept here for the next read.
    private readonly List<byte> _unread = [];

    private byte[]? _fastPollRequest;   // the request the ECU keeps answering; null unless fast polling
    private int _fastPollAddressCount;

    private readonly ILogger? _packetLogger; // null unless the caller wants packets logged

    /// <param name="libraryPath">The cable's J2534 DLL. See <see cref="FindDevices"/>.</param>
    /// <param name="packetLogger">Where to write every packet sent and received, or null for nowhere.</param>
    public J2534EcuConnection(string libraryPath, ILogger? packetLogger = null)
    {
        _packetLogger = packetLogger;
        _api = new PassThruApi(libraryPath);
        try
        {
            _deviceId = _api.Open();
            uint channelId = _api.Connect(_deviceId.Value, Protocol.Iso9141, ConnectFlags.Iso9141NoChecksum, baudRate: 4800);
            _channelId = channelId;

            // Settings that suit SSM on the OpenPort 2.0:
            // - P1Max 2 (1 ms): a longer gap between bytes from the ECU ends the message.
            // - P3Min and P4Min 0: don't add any delays of our own.
            // - Loopback 1: echo our requests back, like a serial cable does. SendRequest skips them.
            _api.SetConfig(channelId,
            [
                new SConfig(ConfigParameter.P1Max, 2),
                new SConfig(ConfigParameter.P3Min, 0),
                new SConfig(ConfigParameter.P4Min, 0),
                new SConfig(ConfigParameter.Loopback, 1),
            ]);

            _api.StartPassAllFilter(channelId, Protocol.Iso9141);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// The installed J2534 cables that can talk SSM (which needs the ISO 9141 protocol).
    /// </summary>
    public static List<PassThruDevice> FindDevices()
    {
        return PassThruDevice.FindInstalled().Where(device => device.Protocols.Contains("ISO9141")).ToList();
    }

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
        uint channelId = _channelId!.Value;
        byte[] request = SsmPacket.CreateFastPollRequest(addresses);

        // Throw away anything left over from an earlier failed request, so we start in sync.
        _api.ClearRxBuffer(channelId);
        _unread.Clear();
        LogPacket("Sent", request);
        _api.WriteMessage(channelId, Protocol.Iso9141, request, TimeoutMs);

        _fastPollRequest = request;
        _fastPollAddressCount = addresses.Count;
    }

    public byte[] ReadNextFastPoll()
    {
        byte[] request = _fastPollRequest ?? throw new InvalidOperationException("Call StartFastPolling first.");

        byte[] response = SsmPacket.ParseResponse(ReadPacket(), request);
        if (response.Length != _fastPollAddressCount)
        {
            throw new InvalidDataException($"Asked for {_fastPollAddressCount} bytes but the ECU sent {response.Length}.");
        }

        return response;
    }

    public void StopFastPolling()
    {
        uint channelId = _channelId!.Value;
        _fastPollRequest = null;
        byte[] stop = SsmPacket.CreateStopFastPolling();
        LogPacket("Sent", stop);
        _api.WriteMessage(channelId, Protocol.Iso9141, stop, TimeoutMs);

        // Throw away the rest of the answer the ECU was part way through, and our own echo,
        // until nothing arrives for 100 ms. Give up after 2 seconds, whatever happens.
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(2))
        {
            try
            {
                _api.ReadMessage(channelId, 100);
            }
            catch (TimeoutException)
            {
                break; // the line is quiet
            }
        }

        _unread.Clear();
    }

    public void Dispose()
    {
        if (_channelId is uint channelId)
        {
            _api.Disconnect(channelId);
        }

        if (_deviceId is uint deviceId)
        {
            _api.Close(deviceId);
        }

        _api.Dispose();
    }

    private byte[] SendRequest(byte[] request)
    {
        uint channelId = _channelId!.Value;

        // Throw away anything left over from an earlier failed request, so we start in sync.
        _api.ClearRxBuffer(channelId);
        _unread.Clear();
        LogPacket("Sent", request);
        _api.WriteMessage(channelId, Protocol.Iso9141, request, TimeoutMs);

        return SsmPacket.ParseResponse(ReadPacket(), request);
    }

    /// <summary>
    /// The next whole SSM packet from the ECU: 4 header bytes, then the number of bytes in
    /// header[3], then a checksum. That's usually one J2534 message, but the cable starts a
    /// new message if the ECU pauses part way through.
    /// </summary>
    private byte[] ReadPacket()
    {
        uint channelId = _channelId!.Value;
        while (true)
        {
            // Anything after the packet stays in _unread for next time.
            byte[]? packet = SsmPacket.TakePacket(_unread);
            if (packet is not null)
            {
                LogPacket("Received", packet);
                return packet;
            }

            PassThruMsg message = _api.ReadMessage(channelId, TimeoutMs);
            if ((message.RxStatus & RxStatus.TxMsgType) != 0)
            {
                continue; // the echo of our own request
            }

            _unread.AddRange(message.GetData());
        }
    }

    private void LogPacket(string sentOrReceived, byte[] packet)
    {
        _packetLogger?.LogDebug("{SentOrReceived} {Packet}", sentOrReceived, SsmPacket.ToHex(packet));
    }
}
