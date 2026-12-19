using RomTrace.PluginApi;

namespace RomTrace.TestPlugin;

/// <summary>
/// A pretend device for RomTrace's tests. After connecting, its one value always reads 42.5.
/// Two port names make it fail: NOWHERE when connecting, and UNPLUGGED when it's disposed.
/// Two more make it never come back: STUCK from connecting, and STUCKCLOSING from being disposed.
/// SLOW takes three seconds to connect.
/// </summary>
public sealed class FakeDevice : IExternalDataSource
{
    private string? _portName; // set by Connect

    public string Name => "Fake Device";

    public IReadOnlyList<ExternalParameter> Parameters { get; } = [new ExternalParameter("level", "Fake Level", "%", "0.0")];

    public void Connect(string portName)
    {
        if (portName == "NOWHERE")
        {
            throw new IOException("Nothing answered on NOWHERE.");
        }

        if (portName == "SLOW")
        {
            Thread.Sleep(3000);
        }

        if (portName == "STUCK")
        {
            Thread.Sleep(Timeout.Infinite);
        }

        _portName = portName;
    }

    public double? GetLatestValue(string parameterId) =>
        _portName is not null && parameterId == "level" ? 42.5 : null;

    public void Dispose()
    {
        // Like a USB adapter that was pulled out: closing its port fails.
        if (_portName == "UNPLUGGED")
        {
            throw new IOException("The port has gone.");
        }

        if (_portName == "STUCKCLOSING")
        {
            Thread.Sleep(Timeout.Infinite);
        }

        _portName = null;
    }
}

/// <summary>
/// RomTrace can't create this one: it has no constructor without parameters. The loader
/// should skip it and say why.
/// </summary>
public sealed class FakeDeviceWithoutDefaultConstructor(string setting) : IExternalDataSource
{
    public string Name => $"Fake Device ({setting})";

    public IReadOnlyList<ExternalParameter> Parameters => [];

    public void Connect(string portName)
    {
    }

    public double? GetLatestValue(string parameterId) => null;

    public void Dispose()
    {
    }
}
