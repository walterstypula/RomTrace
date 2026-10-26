namespace SsmLogger.Web;

/// <summary>
/// Where SsmLogger's page is served. Program listens here, and ClientHub only takes
/// WebSockets from pages that were loaded from here.
/// </summary>
public static class SiteAddress
{
    public const int Port = 5280;

    public static readonly string Url = $"http://localhost:{Port}/";

    // A browser sends one of these as the Origin of a page loaded from SsmLogger.
    // (Origins have no "/" on the end.)
    public static readonly string[] Origins = [$"http://localhost:{Port}", $"http://127.0.0.1:{Port}"];
}
