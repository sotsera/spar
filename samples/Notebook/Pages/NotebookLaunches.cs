using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Spar;

namespace Notebook.Pages;

/// <summary>
/// What opens the Notebook from outside (Program.cs): a <c>spar-notebook:page/&lt;id&gt;</c> link opens that page in a
/// window of its own; a Markdown file the user opened with the Notebook becomes a page, opened the same way; and a
/// click on the notification a finished export shows opens the page, or with its button shows the file in its folder.
/// Links, files and clicks can come from any program of the user, so each names only a page to show: a page that does
/// not exist, a file that is too large or unreadable, or a click on a notification this run did not show opens nothing.
/// </summary>
public sealed partial class NotebookLaunches(
    IPageStore store, PageImporter importer, IWindows windows, IShell shell, ExportedFiles exported, INotifications notifications,
    ILogger<NotebookLaunches> logger)
{
    /// <summary>The scheme of the Notebook's links, which Program.cs declares.</summary>
    public const string Scheme = "spar-notebook";

    /// <summary>The button of an export's notification that shows the file in its folder.</summary>
    public const string ShowInFolder = "show";

    private const string ExportPrefix = "export-";

    /// <summary>A link or files, once the main window's page is ready.</summary>
    public async Task OpenAsync(OpenRequest request, CancellationToken cancellationToken)
    {
        if (request.Link is { } link)
        {
            if (PageIdOf(link) is { } id && await store.FindAsync(id, cancellationToken) is not null)
            {
                await ShowAsync(id, "a link", cancellationToken);
            }
            else
            {
                LinkIgnored(logger, link.OriginalString);
            }
        }

        foreach (var path in request.Files)
        {
            if (await ImportAsync(path, cancellationToken) is { PageId: { } pageId })
            {
                await ShowAsync(pageId, "a file", cancellationToken);
            }
        }
    }

    /// <summary>A click on one of the Notebook's notifications; Spar has brought the main window forward.</summary>
    public async Task ClickedAsync(NotificationActivation click, CancellationToken cancellationToken)
    {
        if (click.Id is not { } id || !id.StartsWith(ExportPrefix, StringComparison.Ordinal)
            || await store.FindAsync(id[ExportPrefix.Length..], cancellationToken) is not { } page)
        {
            ClickIgnored(logger, click.Id ?? "-");
            return;
        }

        // The file's grant lasts while the window it was chosen in is open: after a restart only the page is left.
        if (click.Button == ShowInFolder && exported.Find(page.Id) is { } file)
        {
            var shown = await shell.RevealAsync(file, cancellationToken);
            Revealed(logger, page.Id, shown.IsSuccess);
            return;
        }

        await ShowAsync(page.Id, click.IsFirstLaunch ? "a notification that started the app" : "a notification", cancellationToken);
    }

    /// <summary>After a page was exported: a notification whose click opens the page, and whose button shows the file.</summary>
    public async Task ExportedAsync(Page page, string fileName, CancellationToken cancellationToken)
    {
        // A notification's id holds at most 64 characters; a longer page id goes without one, and its click only brings
        // the Notebook forward.
        var id = ExportPrefix.Length + page.Id.Length <= 64 ? ExportPrefix + page.Id : null;
        var notification = new Notification($"Exported {page.Title}", fileName)
        {
            Id = id,
            Buttons = id is null ? [] : [new NotificationButton(ShowInFolder, "Show in folder")],
        };

        var shown = await notifications.ShowAsync(notification, cancellationToken);
        switch (shown)
        {
            case Success:
                NotificationShown(logger, page.Id);
                break;
            case NotificationError.NotAllowed error:
                NotificationNotShown(logger, page.Id, error.Reason);
                break;
            case NotificationError.Failed error:
                NotificationNotShown(logger, page.Id, error.Reason);
                break;
        }
    }

    /// <summary>The page a link names: <c>spar-notebook:page/&lt;id&gt;</c>, with an id pages can have; null otherwise.</summary>
    public static string? PageIdOf(Uri link)
    {
        if (!string.Equals(link.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var path = Uri.UnescapeDataString(link.AbsolutePath).TrimEnd('/');
        const string prefix = "page/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var id = path[prefix.Length..];
        return PageIds.IsValid(id) ? id : null;
    }

    private async Task<Imported?> ImportAsync(string path, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(path);
        try
        {
            var info = new FileInfo(path);
            if (info.Length > PageImporter.MaxBytes)
            {
                FileIgnored(logger, name, $"it is larger than {PageImporter.MaxBytes / 1024} KB");
                return null;
            }

            var markdown = await File.ReadAllTextAsync(path, cancellationToken);
            var imported = await importer.AddAsync(name, markdown, cancellationToken);
            if (imported.PageId is null)
            {
                FileIgnored(logger, name, imported.Problem ?? "it became no page");
            }

            return imported;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileIgnored(logger, name, exception.Message);
            return null;
        }
    }

    private async Task ShowAsync(string pageId, string from, CancellationToken cancellationToken)
    {
        var parameters = new JsonObject { ["id"] = pageId }.ToJsonString();
        var opened = await windows.OpenAsync("page", parameters, cancellationToken);
        switch (opened)
        {
            case IAppWindow:
                PageOpened(logger, pageId, from);
                break;
            case WindowOpenError.NotOpened error:
                PageNotOpened(logger, pageId, from, error.Reason);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Opened page {PageId} from {From}.")]
    private static partial void PageOpened(ILogger logger, string pageId, string from);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Page {PageId} from {From} was not opened: {Reason}")]
    private static partial void PageNotOpened(ILogger logger, string pageId, string from, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "A link that names no page was ignored: {Link}")]
    private static partial void LinkIgnored(ILogger logger, string link);

    [LoggerMessage(Level = LogLevel.Information, Message = "The file {Name} was not added: {Reason}.")]
    private static partial void FileIgnored(ILogger logger, string name, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "A click on notification {Id} names no page and was ignored.")]
    private static partial void ClickIgnored(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "The export of page {PageId} was shown in its folder: {Shown}.")]
    private static partial void Revealed(ILogger logger, string pageId, bool shown);

    [LoggerMessage(Level = LogLevel.Information, Message = "Notified the export of page {PageId}.")]
    private static partial void NotificationShown(ILogger logger, string pageId);

    [LoggerMessage(Level = LogLevel.Information, Message = "The export of page {PageId} was not notified: {Reason}")]
    private static partial void NotificationNotShown(ILogger logger, string pageId, string reason);
}
