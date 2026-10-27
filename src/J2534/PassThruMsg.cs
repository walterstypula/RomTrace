using System.Runtime.InteropServices;

namespace J2534;

/// <summary>
/// One message to or from the cable. Matches PASSTHRU_MSG in the J2534 header file.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct PassThruMsg
{
    public uint ProtocolId;
    public uint RxStatus;       // see the RxStatus class
    public uint TxFlags;
    public uint Timestamp;
    public uint DataSize;       // how many bytes of Data are used
    public uint ExtraDataIndex;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4128)]
    public byte[] Data;

    public static PassThruMsg Create(uint protocolId, ReadOnlySpan<byte> data)
    {
        var message = new PassThruMsg { ProtocolId = protocolId, DataSize = (uint)data.Length, Data = new byte[4128] };
        data.CopyTo(message.Data);
        return message;
    }

    /// <summary>
    /// The bytes of Data that are actually used.
    /// </summary>
    public readonly ReadOnlySpan<byte> GetData() => Data.AsSpan(0, (int)DataSize);
}
