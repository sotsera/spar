using System.Collections.Concurrent;
using Spar;

namespace SqlTool.CopyJobs;

/// <summary>
/// The notification a finished recipe shows, and what a click on it does (Program.cs). A click carries only the ids
/// the notification was shown with, so the recipe each one names is kept here.
/// </summary>
public sealed class CopyNotices(INotifications notifications, RecipeQueue queue)
{
    private readonly ConcurrentDictionary<string, string> _recipes = new();

    public async Task FinishedAsync(Guid jobId, string recipe, long rows, CancellationToken cancellationToken)
    {
        // An id holds letters, digits, '.', '_' and '-'; a later notification with the same id replaces this one.
        var id = $"copy-{jobId:N}";
        _recipes[id] = recipe;
        var shown = await notifications.ShowAsync(
            new Notification($"Copy finished: {Path.GetFileNameWithoutExtension(recipe)}", $"{rows:N0} rows copied.")
            {
                Id = id,
                Buttons = [new NotificationButton("again", "Run again")],
            },
            cancellationToken);

        switch (shown)
        {
            case Success:
                break;
            case NotificationError.NotAllowed or NotificationError.Failed:
                // Nothing will be clicked: the copies view still lists the job.
                _recipes.TryRemove(id, out _);
                break;
        }
    }

    /// <summary>A click, once the page is ready; Spar has already brought the main window forward.</summary>
    public void Clicked(NotificationActivation click)
    {
        // Any program of the user can send a click, and one that starts the tool finds nothing kept: only ids shown by
        // this run count.
        if (click.Id is { } id && _recipes.TryRemove(id, out var recipe) && click.Button == "again")
        {
            queue.TryAdd(recipe);
        }
    }
}
