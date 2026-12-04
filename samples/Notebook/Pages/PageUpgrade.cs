using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spar;

namespace Notebook.Pages;

/// <summary>
/// Brings the pages an older Notebook left up to this version, once per upgrade (<c>spar.OnUpgrade</c> in
/// <c>Program.cs</c>; docs/app-model.md 3.23).
/// </summary>
public static class PageUpgrade
{
    private const string Fence = "---";

    private static readonly AppVersion FrontMatter = new(2, 0, 0);

    private static readonly Action<ILogger, int, string, Exception?> Upgraded = LoggerMessage.Define<int, string>(
        LogLevel.Information,
        new EventId(1, "PagesUpgraded"),
        "Gave {Count} pages from before 2.0 a front matter ({Pages})");

    /// <summary>
    /// Before 2.0 a page was a plain Markdown file; 2.0 keeps its title, revision and last change in a front matter.
    /// Each plain file becomes a page: its title is its first <c># </c> heading, or its file name; its revision 1; its last
    /// change the file's. A file that already has a front matter is left as it is, so a run cut short finishes at the
    /// next start, and one whose title has no letter or digit stays as it was (the store's log names it).
    /// </summary>
    public static async ValueTask RunAsync(AppVersion from, AppVersion to, IServiceProvider services)
    {
        if (from >= FrontMatter)
        {
            return;
        }

        var folder = Path.Combine(services.GetRequiredService<SparFolders>().Data, "pages");
        if (!Directory.Exists(folder))
        {
            return;
        }

        var store = services.GetRequiredService<IPageStore>();
        var upgraded = new List<string>();
        foreach (var file in Directory.GetFiles(folder, "*.md"))
        {
            var id = await UpgradeAsync(store, folder, file);
            if (id is not null)
            {
                upgraded.Add(id);
            }
        }

        if (upgraded.Count > 0)
        {
            var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(PageUpgrade).FullName!);
            Upgraded(logger, upgraded.Count, string.Join(", ", upgraded), null);
        }
    }

    /// <summary>One plain file made a page; its new id, or null when it was left as it was.</summary>
    private static async Task<string?> UpgradeAsync(IPageStore store, string folder, string file)
    {
        var markdown = await File.ReadAllTextAsync(file);
        if (markdown.StartsWith(Fence, StringComparison.Ordinal))
        {
            return null;
        }

        var title = TitleOf(markdown, file);
        var id = PageIds.FromTitle(title);
        if (!PageIds.IsValid(id))
        {
            return null;
        }

        var target = Path.Combine(folder, id + ".md");
        var name = Path.GetFileName(file);

        // Another file at the page's path: not this one, which a file system that ignores case also finds there.
        var taken = name != id + ".md" && File.Exists(target) && await File.ReadAllTextAsync(target) != markdown;
        if (taken)
        {
            // An earlier run wrote this page and stopped before removing the plain file; otherwise the title is taken.
            if (await store.FindAsync(id, CancellationToken.None) is { } existing && existing.Markdown == markdown)
            {
                File.Delete(file);
                return null;
            }

            id = FreeId(folder, id);
            target = Path.Combine(folder, id + ".md");
        }

        var updated = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
        await store.WriteAsync(new Page(id, title, markdown, updated, Revision: 1), CancellationToken.None);
        await RemovePlainFileAsync(file, name, id, target);
        return id;
    }

    /// <summary>
    /// The plain file is gone once the page is written, unless it was the page's own file: the same name, or on a file
    /// system that ignores case, one that differs only in case, which the page now replaced. A replaced file keeps its
    /// old name on Windows, so it is renamed to the page's id, which the store reads it by.
    /// </summary>
    private static async Task RemovePlainFileAsync(string file, string name, string id, string target)
    {
        if (name == id + ".md" || !File.Exists(file))
        {
            return;
        }

        var replaced = (await File.ReadAllTextAsync(file)).StartsWith(Fence, StringComparison.Ordinal);
        if (!replaced)
        {
            File.Delete(file);
            return;
        }

        var staged = target + ".renaming";
        File.Move(file, staged);
        File.Move(staged, target);
    }

    /// <summary>The title a plain file shows: its first level-one heading, or its file name.</summary>
    private static string TitleOf(string markdown, string file)
    {
        foreach (var line in markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.StartsWith("# ", StringComparison.Ordinal) && line[2..].Trim() is { Length: > 0 } heading)
            {
                return heading;
            }
        }

        return Path.GetFileNameWithoutExtension(file).Trim();
    }

    /// <summary>The first id after <paramref name="id"/> with no page: <c>ideas-2</c>, <c>ideas-3</c>, and so on.</summary>
    private static string FreeId(string folder, string id)
    {
        for (var n = 2; ; n++)
        {
            var candidate = $"{id}-{n}";
            if (!File.Exists(Path.Combine(folder, candidate + ".md")))
            {
                return candidate;
            }
        }
    }
}
