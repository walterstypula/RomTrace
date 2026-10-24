using System.IO.Ports;

namespace SsmLogger.Core;

/// <summary>
/// Talks to the ECU through a serial (COM port) cable, such as a Tactrix OpenPort 1.3
/// or a generic KKL / VAG-COM cable.
/// </summary>
public sealed class SerialEcuConnection : IEcuConnection
{
    private readonly SerialPort _port;

    public SerialEcuConnection(string portName)
    {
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

    public void Dispose() => _port.Dispose();

    private byte[] SendRequest(byte[] request)
    {
        // Throw away anything left over from an earlier failed request, so we start in sync.
        _port.DiscardInBuffer();
        _port.Write(request, 0, request.Length);

        try
        {
            return SsmPacket.ReadResponse(_port.BaseStream, request);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException("The ECU did not answer. Check the cable and make sure the ignition is on.", ex);
        }
    }
}
