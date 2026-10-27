using System.Runtime.InteropServices;
using System.Text;

namespace J2534;

/// <summary>
/// Calls into a J2534 "pass-thru" DLL: the driver that comes with cables like the Tactrix OpenPort 2.0.
/// </summary>
/// <remarks>
/// J2534 is a standard set of C functions that every cable maker implements in their own
/// DLL, so we can't use [DllImport] with a fixed file name. Instead we load the DLL at
/// runtime (NativeLibrary.Load), look up each function by name, and turn it into a C#
/// delegate we can call like a normal method.
///
/// Only the functions most programs need are here. Each call checks the result and throws
/// if the DLL reports an error. Use <see cref="PassThruDevice.FindInstalled"/> to find the DLL.
///
/// Watch out: most J2534 DLLs are 32-bit, and only a 32-bit program can load them.
/// </remarks>
public sealed class PassThruApi : IDisposable
{
    private const uint PassFilter = 1;
    private const uint SetConfigIoctl = 0x02;
    private const uint ClearRxBufferIoctl = 0x08;
    private const int ErrTimeout = 9;
    private const int ErrBufferEmpty = 16;

    // The C functions, as declared in the J2534 header file. "unsigned long" is 32 bits on Windows, so it's uint here.
    private delegate int PassThruOpenFn(IntPtr name, out uint deviceId);
    private delegate int PassThruCloseFn(uint deviceId);
    private delegate int PassThruConnectFn(uint deviceId, uint protocolId, uint flags, uint baudRate, out uint channelId);
    private delegate int PassThruDisconnectFn(uint channelId);
    private delegate int PassThruReadMsgsFn(uint channelId, ref PassThruMsg message, ref uint count, uint timeout);
    private delegate int PassThruWriteMsgsFn(uint channelId, ref PassThruMsg message, ref uint count, uint timeout);
    private delegate int PassThruStartMsgFilterFn(uint channelId, uint filterType, ref PassThruMsg mask, ref PassThruMsg pattern, IntPtr flowControl, out uint filterId);
    private delegate int PassThruIoctlFn(uint channelId, uint ioctlId, IntPtr input, IntPtr output);
    private delegate int PassThruIoctlSetConfigFn(uint channelId, uint ioctlId, ref SConfigList input, IntPtr output);
    private delegate int PassThruGetLastErrorFn([Out] byte[] description);

    private IntPtr _library;
    private readonly PassThruOpenFn _open;
    private readonly PassThruCloseFn _close;
    private readonly PassThruConnectFn _connect;
    private readonly PassThruDisconnectFn _disconnect;
    private readonly PassThruReadMsgsFn _readMsgs;
    private readonly PassThruWriteMsgsFn _writeMsgs;
    private readonly PassThruStartMsgFilterFn _startMsgFilter;
    private readonly PassThruIoctlFn _ioctl;
    private readonly PassThruIoctlSetConfigFn _ioctlSetConfig;
    private readonly PassThruGetLastErrorFn _getLastError;

    /// <exception cref="DllNotFoundException">The DLL is missing.</exception>
    /// <exception cref="BadImageFormatException">The DLL is 32-bit and this program is 64-bit, or the other way round.</exception>
    public PassThruApi(string libraryPath)
    {
        try
        {
            _library = NativeLibrary.Load(libraryPath);
        }
        catch (BadImageFormatException ex)
        {
            int bits = Environment.Is64BitProcess ? 64 : 32;
            throw new BadImageFormatException(
                $"{libraryPath} can't be loaded into this {bits}-bit program. It's probably a {96 - bits}-bit J2534 driver.", ex);
        }

        _open = GetFunction<PassThruOpenFn>("PassThruOpen");
        _close = GetFunction<PassThruCloseFn>("PassThruClose");
        _connect = GetFunction<PassThruConnectFn>("PassThruConnect");
        _disconnect = GetFunction<PassThruDisconnectFn>("PassThruDisconnect");
        _readMsgs = GetFunction<PassThruReadMsgsFn>("PassThruReadMsgs");
        _writeMsgs = GetFunction<PassThruWriteMsgsFn>("PassThruWriteMsgs");
        _startMsgFilter = GetFunction<PassThruStartMsgFilterFn>("PassThruStartMsgFilter");
        _ioctl = GetFunction<PassThruIoctlFn>("PassThruIoctl");
        _ioctlSetConfig = GetFunction<PassThruIoctlSetConfigFn>("PassThruIoctl");
        _getLastError = GetFunction<PassThruGetLastErrorFn>("PassThruGetLastError");
    }

    /// <summary>
    /// Opens the cable. Returns the device ID to pass to <see cref="Connect"/> and <see cref="Close"/>.
    /// </summary>
    public uint Open()
    {
        Check(_open(IntPtr.Zero, out uint deviceId), "PassThruOpen");
        return deviceId;
    }

    /// <summary>
    /// Opens a channel that talks one protocol. Returns the channel ID the other methods need.
    /// </summary>
    /// <param name="protocolId">See <see cref="Protocol"/>.</param>
    /// <param name="flags">See <see cref="ConnectFlags"/>.</param>
    public uint Connect(uint deviceId, uint protocolId, uint flags, uint baudRate)
    {
        Check(_connect(deviceId, protocolId, flags, baudRate, out uint channelId), "PassThruConnect");
        return channelId;
    }

    // Disconnect and Close ignore errors: they're only used when shutting down,
    // and the cable may already have been unplugged.
    public void Disconnect(uint channelId) => _disconnect(channelId);

    public void Close(uint deviceId) => _close(deviceId);

    /// <summary>
    /// Changes channel settings, such as timing. See <see cref="ConfigParameter"/>.
    /// </summary>
    public void SetConfig(uint channelId, SConfig[] settings)
    {
        // The DLL reads the settings array through a raw pointer, so pin the array
        // (stop the garbage collector from moving it) until the call returns.
        GCHandle pinned = GCHandle.Alloc(settings, GCHandleType.Pinned);
        try
        {
            var list = new SConfigList { NumOfParams = (uint)settings.Length, ConfigPtr = pinned.AddrOfPinnedObject() };
            Check(_ioctlSetConfig(channelId, SetConfigIoctl, ref list, IntPtr.Zero), "PassThruIoctl(SET_CONFIG)");
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>
    /// A new channel ignores everything it receives until a filter lets it through.
    /// This filter lets every message through.
    /// </summary>
    public void StartPassAllFilter(uint channelId, uint protocolId)
    {
        // Mask 0x00 and pattern 0x00: (byte AND 0x00) always equals 0x00, so everything matches.
        PassThruMsg mask = PassThruMsg.Create(protocolId, [0x00]);
        PassThruMsg pattern = PassThruMsg.Create(protocolId, [0x00]);
        Check(_startMsgFilter(channelId, PassFilter, ref mask, ref pattern, IntPtr.Zero, out _), "PassThruStartMsgFilter");
    }

    /// <summary>
    /// Throws away everything received so far that hasn't been read yet.
    /// </summary>
    public void ClearRxBuffer(uint channelId)
    {
        Check(_ioctl(channelId, ClearRxBufferIoctl, IntPtr.Zero, IntPtr.Zero), "PassThruIoctl(CLEAR_RX_BUFFER)");
    }

    public void WriteMessage(uint channelId, uint protocolId, byte[] data, int timeoutMs)
    {
        PassThruMsg message = PassThruMsg.Create(protocolId, data);
        uint count = 1;
        Check(_writeMsgs(channelId, ref message, ref count, (uint)timeoutMs), "PassThruWriteMsgs");
    }

    /// <summary>
    /// Waits up to <paramref name="timeoutMs"/> for one message.
    /// </summary>
    /// <exception cref="TimeoutException">Nothing arrived in time.</exception>
    public PassThruMsg ReadMessage(uint channelId, int timeoutMs)
    {
        PassThruMsg message = PassThruMsg.Create(0, []);
        uint count = 1;
        int status = _readMsgs(channelId, ref message, ref count, (uint)timeoutMs);

        if (count == 0 || status is ErrTimeout or ErrBufferEmpty)
        {
            throw new TimeoutException("Nothing was received in time. Check the cable and make sure the ignition is on.");
        }

        Check(status, "PassThruReadMsgs");
        return message;
    }

    public void Dispose()
    {
        if (_library != IntPtr.Zero)
        {
            NativeLibrary.Free(_library);
            _library = IntPtr.Zero;
        }
    }

    private T GetFunction<T>(string name) where T : Delegate
    {
        IntPtr address = NativeLibrary.GetExport(_library, name);
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private void Check(int status, string function)
    {
        if (status != 0)
        {
            throw new IOException($"{function} failed with J2534 error {status}: {GetLastError()}");
        }
    }

    private string GetLastError()
    {
        byte[] buffer = new byte[80]; // J2534 error descriptions are at most 80 characters
        _getLastError(buffer);
        int length = Array.IndexOf(buffer, (byte)0);
        return Encoding.ASCII.GetString(buffer, 0, length < 0 ? buffer.Length : length);
    }
}
