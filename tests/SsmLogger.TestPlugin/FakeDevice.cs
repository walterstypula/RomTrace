using SsmLogger.PluginApi;

namespace SsmLogger.TestPlugin;

/// <summary>
/// A pretend device for SsmLogger's tests. After connecting, its one value always reads 42.5.
/// Two port names make it fail: NOWHERE when connecting, and UNPLUGGED when it's disposed.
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

        _portName = null;
    }
}

/// <summary>
/// SsmLogger can't create this one: it has no constructor without parameters. The loader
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
