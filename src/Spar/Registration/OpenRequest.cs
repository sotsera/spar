namespace Spar;

/// <summary>
/// A link or files that opened the app (<c>docs/app-model.md</c> 3.24): from a web page, an email, Explorer or the
/// file manager. Spar checked only that the link's scheme is one the app declares and that each file existed; what
/// the link asks for and what the files hold are untrusted, and the app's to check.
/// </summary>
public sealed record OpenRequest
{
    internal OpenRequest(Uri? link, IReadOnlyList<string> files, bool isFirstLaunch)
    {
        Link = link;
        Files = files;
        IsFirstLaunch = isFirstLaunch;
    }

    /// <summary>The link, such as <c>sqltool:recipe/nightly</c>, when a link opened the app; null for files.</summary>
    public Uri? Link { get; }

    /// <summary>The files' full paths, when files opened the app; empty for a link.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>Whether this launch started the app, rather than reaching the app already running.</summary>
    public bool IsFirstLaunch { get; }
}
