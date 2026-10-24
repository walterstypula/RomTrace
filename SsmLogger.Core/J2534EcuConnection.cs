using J2534;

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

    /// <param name="libraryPath">The cable's J2534 DLL. See <see cref="FindDevices"/>.</param>
    public J2534EcuConnection(string libraryPath)
    {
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
        _api.WriteMessage(channelId, Protocol.Iso9141, request, TimeoutMs);

        // Collect bytes until we have a whole SSM packet: 4 header bytes, then the number
        // of bytes in header[3], then a checksum. That's usually one J2534 message, but the
        // cable starts a new message if the ECU pauses part way through.
        var packet = new List<byte>();
        while (packet.Count < 4 || packet.Count < 4 + packet[3] + 1)
        {
            PassThruMsg message = _api.ReadMessage(channelId, TimeoutMs);
            if ((message.RxStatus & RxStatus.TxMsgType) != 0)
            {
                continue; // the echo of our own request
            }

            packet.AddRange(message.GetData());
        }

        return SsmPacket.ParseResponse(packet.ToArray(), request);
    }
}
