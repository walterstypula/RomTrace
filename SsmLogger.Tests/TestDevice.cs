using SsmLogger.PluginApi;

namespace SsmLogger.Tests;

/// <summary>
/// A stand-in external device for tests: GetLatestValue returns whatever the test says.
/// </summary>
internal sealed class TestDevice(Func<string, double?> getLatestValue) : IExternalDataSource
{
    public string Name => "Test Device";

    public IReadOnlyList<ExternalParameter> Parameters => [];

    public void Connect(string portName)
    {
    }

    public double? GetLatestValue(string parameterId) => getLatestValue(parameterId);

    public void Dispose()
    {
    }
}
