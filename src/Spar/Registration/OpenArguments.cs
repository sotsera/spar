namespace Spar.Hosting;

/// <summary>What a launch with Spar's own arguments asks for: the requests to hand to the app, and how many items were dropped.</summary>
internal sealed record OpenLaunch(IReadOnlyList<OpenRequest> Requests, int Ignored);

/// <summary>
/// Spar's own arguments, which the packages register for links and files (<c>docs/app-model.md</c> 3.24):
/// <c>--spar-link &lt;link&gt;</c> and <c>--spar-file &lt;path&gt;</c>, one per launch, on Windows, and
/// <c>--spar-open &lt;link or file URI&gt;…</c> on Linux. They come first, and a launch that has them carries nothing
/// else for the app. Any process can start the app with any arguments, so a link whose scheme the app does not
/// declare, and a file that does not exist, are dropped here; the rest is the app's to check.
/// </summary>
internal static class OpenArguments
{
    public const string Link = "--spar-link";
    public const string File = "--spar-file";
    public const string Open = "--spar-open";

    /// <summary>
    /// What a toast's COM activator starts the app with on Windows when a click finds it not running
    /// (<c>-ToastActivated -Embedding</c>): the click itself arrives through COM, so the launch carries nothing for the app.
    /// </summary>
    public const string ToastActivated = ToastActivatorId.Argument;

    /// <summary>
    /// What D-Bus starts the app with on Linux when a click on a notification inside a Flatpak finds it not running
    /// (the Flatpak's exported <c>&lt;app id&gt;.service</c>): the click itself arrives through D-Bus, so the launch
    /// carries nothing for the app. The Flatpak's build step writes the same text.
    /// </summary>
    public const string DBusActivated = "--spar-dbus-activated";

    /// <summary>The requests of a launch with Spar's arguments; null when the arguments are the app's own.</summary>
    public static OpenLaunch? Read(IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyList<string> schemes, bool isFirstLaunch)
    {
        if (arguments.Count == 0 || arguments[0] is not (Link or File or Open or ToastActivated or DBusActivated))
        {
            return null;
        }

        if (arguments[0] is ToastActivated or DBusActivated)
        {
            return new OpenLaunch([], 0);
        }

        var flag = arguments[0];
        var items = arguments.Count - 1;
        if (flag != Open && items != 1)
        {
            // The packages pass exactly one link or path; anything else did not come from them.
            return new OpenLaunch([], items);
        }

        var requests = new List<OpenRequest>();
        var files = new List<string>();
        var ignored = 0;
        for (var i = 1; i < arguments.Count; i++)
        {
            var item = arguments[i];
            var accepted = flag switch
            {
                Link => TryLink(item, schemes, isFirstLaunch, requests),
                File => TryFile(item, workingDirectory, files),
                _ => LocalPath(item) is { } path
                    ? TryFile(path, workingDirectory, files)
                    : TryLink(item, schemes, isFirstLaunch, requests),
            };
            if (!accepted)
            {
                ignored++;
            }
        }

        if (files.Count > 0)
        {
            requests.Add(new OpenRequest(null, files, isFirstLaunch));
        }

        return new OpenLaunch(requests, ignored);
    }

    private static bool TryLink(string item, IReadOnlyList<string> schemes, bool isFirstLaunch, List<OpenRequest> requests)
    {
        // Uri lower-cases the scheme, as the declarations are.
        if (!Uri.TryCreate(item, UriKind.Absolute, out var link) || !schemes.Contains(link.Scheme))
        {
            return false;
        }

        requests.Add(new OpenRequest(link, [], isFirstLaunch));
        return true;
    }

    private static bool TryFile(string item, string workingDirectory, List<string> files)
    {
        string path;
        try
        {
            path = Path.GetFullPath(item, workingDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (!System.IO.File.Exists(path))
        {
            return false;
        }

        files.Add(path);
        return true;
    }

    /// <summary>
    /// The path a Linux item names: a local <c>file:</c> URI, as the desktop file's <c>%U</c> passes files, or a
    /// path given by hand; null for anything else, which can only be a link.
    /// </summary>
    private static string? LocalPath(string item)
    {
        if (item.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            var local = Uri.TryCreate(item, UriKind.Absolute, out var uri) && uri.IsFile && (uri.Host.Length == 0 || uri.IsLoopback);
            return local ? uri!.LocalPath : null;
        }

        if (Path.IsPathRooted(item))
        {
            return item;
        }

        // A relative path has no scheme, and is resolved against the launch's folder; "sqltool:recipe/nightly" has one.
        return item.Contains(':', StringComparison.Ordinal) ? null : item;
    }
}
