namespace RomTrace.Web;

/// <summary>
/// The headers sent with the page and everything it loads (scripts, style sheets, images).
/// </summary>
internal static class PageHeaders
{
    public static void Add(IHeaderDictionary headers)
    {
        // Make the browser check for a newer page, script and style sheet every time (a quick "not
        // changed" answer when they haven't). Otherwise, after an update, it can mix the new page
        // with an old style sheet it kept.
        headers.CacheControl = "no-cache";

        // Another site mustn't show RomTrace's page inside its own: it could then trick the user
        // into clicking RomTrace's buttons. Both headers say so, for new browsers and old.
        headers.ContentSecurityPolicy = "frame-ancestors 'none'";
        headers.XFrameOptions = "DENY";
    }
}
