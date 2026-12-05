using Microsoft.Extensions.DependencyInjection;
using Spar;
using Spar.Testing;

namespace WireShapes.Tests;

/// <summary>
/// The app's notifications under the test host (<c>docs/app-model.md</c> 3.26): <c>INotifications</c> reaches
/// <c>app.Notifications</c>, which shows nothing on the machine and keeps what a person would see; a later notification
/// with the same id replaces the shown one and <c>RemoveAsync</c> takes it away; a click, on the body or a button,
/// reaches <c>spar.OnNotification</c> in order with the other launches; a run that may show none answers
/// <c>NotAllowed</c>.
/// </summary>
public sealed class NotificationTests
{
    [Fact]
    public async Task Shown_notifications_are_kept_as_a_person_would_see_them()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: TestContext.Current.CancellationToken);
        var notifications = app.Services.GetRequiredService<INotifications>();
        var cancellationToken = TestContext.Current.CancellationToken;

        var shown = await notifications.ShowAsync(new Notification("Export started") { Id = "export" }, cancellationToken);
        await notifications.ShowAsync(new Notification("Export finished", "12 tables") { Id = "export" }, cancellationToken);
        await notifications.ShowAsync(new Notification("Backup done") { Id = "backup" }, cancellationToken);
        await notifications.ShowAsync(new Notification("No id"), cancellationToken);
        await notifications.RemoveAsync("backup", cancellationToken);

        Assert.True(shown.IsSuccess);
        Assert.Equal(["Export started", "Export finished", "Backup done", "No id"], app.Notifications.Shown.Select(n => n.Title));
        Assert.Equal(["Export finished", "No id"], app.Notifications.Current.Select(n => n.Title));
    }

    [Fact]
    public async Task A_click_reaches_the_handler_in_order_and_takes_the_notification_away()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: TestContext.Current.CancellationToken);
        var notifications = app.Services.GetRequiredService<INotifications>();
        var cancellationToken = TestContext.Current.CancellationToken;
        await notifications.ShowAsync(
            new Notification("Export finished") { Id = "export", Buttons = [new("open", "Open"), new("folder", "Show folder")] },
            cancellationToken);
        await notifications.ShowAsync(new Notification("No id"), cancellationToken);

        await app.Notifications.ClickAsync("export", "folder", cancellationToken);
        await app.RelaunchAsync(["--recipe"], cancellationToken: cancellationToken);
        await app.Notifications.ClickAsync(null, cancellationToken: cancellationToken);

        Assert.Equal(
            ["click export/folder first=False", "relaunch --recipe", "click -/- first=False"],
            app.Services.GetRequiredService<Launches>().Seen);
        Assert.Empty(app.Notifications.Current);
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Notifications.ClickAsync("export", cancellationToken: cancellationToken));
    }

    [Fact]
    public async Task A_button_the_notification_does_not_have_cannot_be_clicked()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        await app.Services.GetRequiredService<INotifications>().ShowAsync(new Notification("Done") { Id = "done" }, cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => app.Notifications.ClickAsync("done", "open", cancellationToken));

        Assert.Contains("has no button 'open'", exception.Message, StringComparison.Ordinal);
        Assert.Empty(app.Services.GetRequiredService<Launches>().Seen);
    }

    [Fact]
    public async Task A_run_that_may_show_none_answers_not_allowed()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: TestContext.Current.CancellationToken);
        app.Notifications.Unavailable("a black-box run");

        var shown = await app.Services.GetRequiredService<INotifications>()
            .ShowAsync(new Notification("Done"), TestContext.Current.CancellationToken);

        Assert.Equal("a black-box run", shown switch
        {
            Success => "shown",
            NotificationError.NotAllowed refused => refused.Reason,
            NotificationError.Failed failed => "failed: " + failed.Reason,
        });
        Assert.Empty(app.Notifications.Shown);
    }
}
