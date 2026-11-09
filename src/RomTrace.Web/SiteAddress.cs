namespace RomTrace.Web;

/// <summary>
/// Where RomTrace's page is served. RomTrace listens here, and only takes WebSockets from
/// pages that were loaded from here.
/// </summary>
public static class SiteAddress
{
    public const int Port = 5280;

    public static readonly string Url = $"http://localhost:{Port}/";

    // A browser sends one of these as the Origin of a page loaded from RomTrace.
    // (Origins have no "/" on the end.)
    public static readonly string[] Origins = [$"http://localhost:{Port}", $"http://127.0.0.1:{Port}"];
}
