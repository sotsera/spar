namespace Notebook.Pages;

/// <summary>
/// Markdown that becomes a page, titled after its file's name: a title already taken gets a number. Shared by the
/// import of files the user chose or dropped, and by a file "Open with" handed to the Notebook.
/// </summary>
public sealed class PageImporter(IPageStore store, PageChanges changes, TimeProvider time)
{
    /// <summary>The largest Markdown file a page takes: 1 MiB, far more than a page of notes.</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>Adds the page; the result names the page it became, or why it did not.</summary>
    public async Task<Imported> AddAsync(string fileName, string markdown, CancellationToken cancellationToken)
    {
        var title = await FreeTitleAsync(Path.GetFileNameWithoutExtension(fileName).Trim(), cancellationToken);
        if (title is null)
        {
            return new Imported(fileName, null, "Its name has no letter or digit to title a page with.");
        }

        var page = new Page(PageIds.FromTitle(title), title, markdown, time.GetUtcNow(), Revision: 1);
        await store.WriteAsync(page, cancellationToken);
        changes.Publish(new PageChange(page.Id, PageChangeKind.Created, page.Revision));
        return new Imported(fileName, page.Id, null);
    }

    /// <summary>The title, or the title with the first number that makes it free; null for one that names no page.</summary>
    private async Task<string?> FreeTitleAsync(string title, CancellationToken cancellationToken)
    {
        if (PageIds.FromTitle(title).Length == 0)
        {
            return null;
        }

        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? title : $"{title} ({n})";
            if (await store.FindAsync(PageIds.FromTitle(candidate), cancellationToken) is null)
            {
                return candidate;
            }
        }
    }
}
