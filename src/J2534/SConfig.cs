using System.Runtime.InteropServices;

namespace J2534;

/// <summary>
/// One setting for <see cref="PassThruApi.SetConfig"/>. Matches SCONFIG in the J2534 header file.
/// </summary>
/// <param name="Parameter">See <see cref="ConfigParameter"/>.</param>
[StructLayout(LayoutKind.Sequential)]
public record struct SConfig(uint Parameter, uint Value);

/// <summary>
/// Matches SCONFIG_LIST in the J2534 header file: a count and a pointer to an array of SConfig.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SConfigList
{
    public uint NumOfParams;
    public IntPtr ConfigPtr;
}
