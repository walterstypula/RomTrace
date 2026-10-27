namespace J2534;

// Numbers from the J2534-1 version 04.04 standard (j2534_v0404.h).

/// <summary>
/// Protocol IDs for <see cref="PassThruApi.Connect"/> and <see cref="PassThruMsg.ProtocolId"/>.
/// </summary>
public static class Protocol
{
    public const uint J1850Vpw = 1;
    public const uint J1850Pwm = 2;
    public const uint Iso9141 = 3;
    public const uint Iso14230 = 4;
    public const uint Can = 5;
    public const uint Iso15765 = 6;
}

/// <summary>
/// Flags for <see cref="PassThruApi.Connect"/>.
/// </summary>
public static class ConnectFlags
{
    public const uint None = 0;

    /// <summary>ISO 9141 / 14230: the driver doesn't add or check a checksum. You handle it.</summary>
    public const uint Iso9141NoChecksum = 0x200;
}

/// <summary>
/// Bits in <see cref="PassThruMsg.RxStatus"/>.
/// </summary>
public static class RxStatus
{
    /// <summary>This "received" message is one of your own, echoed back because Loopback is on.</summary>
    public const uint TxMsgType = 0x01;
}

/// <summary>
/// Settings for <see cref="PassThruApi.SetConfig"/>.
/// </summary>
public static class ConfigParameter
{
    public const uint DataRate = 0x01;
    public const uint Loopback = 0x03;
    public const uint P1Max = 0x07;
    public const uint P3Min = 0x0A;
    public const uint P4Min = 0x0C;
}
