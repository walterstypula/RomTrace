using SsmLogger.Core;
using SsmLogger.PluginApi;

namespace SsmLogger.Tests;

public class DeviceParameterTests
{
    private static readonly ExternalParameter TestAfr = new("afr", "Test AFR", "AFR", "0.00");

    [Fact]
    public void ReadLatestValue_ReturnsTheDevicesReading()
    {
        var parameter = new DeviceParameter(new TestDevice(id => id == "afr" ? 14.7 : null), TestAfr);

        Assert.Equal(14.7, parameter.ReadLatestValue());
    }

    [Fact]
    public void ReadLatestValue_NoReading_IsNaN()
    {
        var parameter = new DeviceParameter(new TestDevice(_ => null), TestAfr);

        Assert.True(double.IsNaN(parameter.ReadLatestValue()));
    }

    [Fact]
    public void ReadLatestValue_DeviceThrows_IsNaN()
    {
        // A broken plugin mustn't stop the log.
        var parameter = new DeviceParameter(new TestDevice(_ => throw new InvalidOperationException()), TestAfr);

        Assert.True(double.IsNaN(parameter.ReadLatestValue()));
    }

    [Fact]
    public void FormatValue_UsesTheDevicesFormat_AndNaNIsBlank()
    {
        var parameter = new DeviceParameter(new TestDevice(_ => null), TestAfr);

        Assert.Equal("14.70", parameter.FormatValue(14.7));
        Assert.Equal("", parameter.FormatValue(double.NaN));
    }

    [Fact]
    public void ToString_SaysWhichDeviceItsFrom()
    {
        var parameter = new DeviceParameter(new TestDevice(_ => null), TestAfr);

        Assert.Equal("Test AFR", parameter.Name);
        Assert.Equal("Test AFR (AFR)", parameter.DisplayName);
        Assert.Equal("Test AFR (AFR) - Test Device", parameter.ToString());
    }
}
