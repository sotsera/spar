using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Spar.Hosting;
using Spar.Notifications;
using Spar.Runtime;

namespace Spar.Tests.Notifications;

/// <summary>
/// The app's notifications on every OS (<c>docs/app-model.md</c> 3.26): the fields' rules, which C# and the page share;
/// what a click carries back, read strictly because any program of the user can send one; the toast activator's CLSID;
/// the order in which a refusal is chosen; and a click's place in the launch queue, after the page is ready.
/// </summary>
public sealed class NotificationTests
{
    public static TheoryData<string, Notification> Broken => new()
    {
        { "title is empty", new Notification("") },
        { "title is empty", new Notification("   ") },
        { "title has at most 256", new Notification(new string('t', 257)) },
        { "title is one line", new Notification("two\nlines") },
        { "body has at most 1024", new Notification("Title", new string('b', 1025)) },
        { "control character (U+0007)", new Notification("Title", "bell\a") },
        { "id has 1 to 64", new Notification("Title") { Id = "" } },
        { "id holds only", new Notification("Title") { Id = "a b" } },
        { "at most 3 buttons", new Notification("Title") { Buttons = [new("a", "A"), new("b", "B"), new("c", "C"), new("d", "D")] } },
        { "A button's id holds only", new Notification("Title") { Buttons = [new("a&b", "A")] } },
        { "label of button 'a' is empty", new Notification("Title") { Buttons = [new("a", "")] } },
        { "label of button 'a' has at most 64", new Notification("Title") { Buttons = [new("a", new string('l', 65))] } },
        { "Two of the notification's buttons have the id 'a'", new Notification("Title") { Buttons = [new("a", "A"), new("a", "B")] } },
    };

    [Fact]
    public void A_notification_at_every_limit_passes()
    {
        var notification = new Notification(new string('t', 256), "first line\nsecond line" + new string('b', 1001))
        {
            Id = new string('i', 64),
            Buttons = [new("open", new string('l', 64)), new("snooze.10-min_x", "Snooze"), new("c", "C")],
        };

        Assert.Null(NotificationRules.Problem(notification));
        Assert.Null(NotificationRules.Problem(new Notification("Title only")));
    }

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_field_that_breaks_a_rule_is_named(string expected, Notification notification)
    {
        var exception = Assert.Throws<ArgumentException>(() => NotificationRules.Check(notification));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, "")]
    [InlineData("backup-done", null, "id=backup-done")]
    [InlineData("backup-done", "open", "id=backup-done&button=open")]
    [InlineData(null, "open", "button=open")]
    public void What_a_click_carries_reads_back_as_written(string? id, string? button, string written)
    {
        Assert.Equal(written, NotificationArguments.Write(id, button));
        Assert.Equal((id, button), NotificationArguments.Read(written));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("id")]
    [InlineData("=x")]
    [InlineData("id=")]
    [InlineData("id=a b")]
    [InlineData("id=a&id=b")]
    [InlineData("button=b&id=a")]
    [InlineData("id=a&button=b&button=c")]
    [InlineData("id=a&other=b")]
    [InlineData("id=a&")]
    [InlineData("--spar-link sqltool:x")]
    public void A_click_whose_arguments_spar_did_not_write_is_dropped(string? arguments)
    {
        Assert.Null(NotificationArguments.Read(arguments));
    }

    [Fact]
    public void A_click_longer_than_two_ids_is_dropped_unread()
    {
        var longest = NotificationArguments.Write(new string('i', 64), new string('b', 64));

        Assert.Equal(NotificationArguments.MaxLength, longest.Length);
        Assert.NotNull(NotificationArguments.Read(longest));
        Assert.Null(NotificationArguments.Read(longest + "x"));
    }

    [Fact]
    public void The_activator_s_clsid_is_rfc_9562_s_version_5_uuid_of_the_app_id()
    {
        // RFC 9562's own example (appendix A.4): "www.example.com" in the DNS namespace.
        var dns = new Guid("6ba7b810-9dad-11d1-80b4-00c04fd430c8");
        Assert.Equal(new Guid("2ed6657d-e927-568b-95e1-2665a8aea6a2"), ToastActivatorId.NameBased(dns, "www.example.com"));

        // Every package and every version of an app name the same class: the value never changes.
        var clsid = ToastActivatorId.For("com.example.SqlTool");
        Assert.Equal(new Guid("1d7fdc65-1e4f-5b2d-9ec0-c1f30cea7cd5"), clsid);
        Assert.Equal(clsid, ToastActivatorId.For("com.example.SqlTool"));
        Assert.NotEqual(clsid, ToastActivatorId.For("com.example.SqlTool.Development"));
    }

    [Fact]
    public async Task An_undeclared_app_is_refused_before_the_host_is_asked()
    {
        var native = new RecordingNotifications();

        var undeclared = await new SparNotifications(new NotificationsDeclaration(false), native)
            .ShowAsync(new Notification("Backup done"), TestContext.Current.CancellationToken);
        var noHost = await new SparNotifications(new NotificationsDeclaration(true))
            .ShowAsync(new Notification("Backup done"), TestContext.Current.CancellationToken);
        native.Unavailable = "a black-box test's moved folders";
        var unavailable = await new SparNotifications(new NotificationsDeclaration(true), native)
            .ShowAsync(new Notification("Backup done"), TestContext.Current.CancellationToken);

        Assert.Equal("NotAllowed", Describe(undeclared));
        Assert.Equal("Failed", Describe(noHost));
        Assert.Equal("NotAllowed: a black-box test's moved folders", Describe(unavailable));
        Assert.Empty(native.Shown);
    }

    [Fact]
    public async Task A_declared_app_s_notification_reaches_the_host_after_its_fields_are_checked()
    {
        var native = new RecordingNotifications();
        var notifications = new SparNotifications(new NotificationsDeclaration(true), native);

        var shown = await notifications.ShowAsync(new Notification("Backup done") { Id = "backup" }, TestContext.Current.CancellationToken);
        await notifications.RemoveAsync("backup", TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            notifications.ShowAsync(new Notification("Backup done") { Id = "no spaces" }, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => notifications.RemoveAsync("", TestContext.Current.CancellationToken));

        Assert.Equal("Success", Describe(shown));
        Assert.Equal(["show backup", "remove backup"], native.Shown);
    }

    [Fact]
    public async Task The_page_s_commands_read_the_documented_shape_and_answer_the_declared_errors()
    {
        var native = new RecordingNotifications();
        var declared = Services(new SparNotifications(new NotificationsDeclaration(true), native));
        var undeclared = Services(new SparNotifications(new NotificationsDeclaration(false), native));

        var shown = await Run(declared, NotificationCommands.Show, """{"title":"Done","body":"Two\nlines","id":"export","buttons":[{"id":"open","label":"Open"}]}""");
        var removed = await Run(declared, NotificationCommands.Remove, """{"id":"export"}""");
        var refused = await Run(undeclared, NotificationCommands.Show, """{"title":"Done"}""");

        Assert.Equal((SparOutcomeKind.Value, SparOutcomeKind.Value), (shown.Kind, removed.Kind));
        Assert.Equal(["show export", "remove export"], native.Shown);
        Assert.Equal(SparOutcomeKind.Error, refused.Kind);
        Assert.Equal(
            """{"code":"notAllowed","reason":"the app does not declare spar.Notifications() in Program.cs"}""",
            System.Text.Encoding.UTF8.GetString(refused.Payload.Span));
    }

    [Theory]
    [InlineData(NotificationCommands.Show, "")]
    [InlineData(NotificationCommands.Show, "[]")]
    [InlineData(NotificationCommands.Show, """{"body":"no title"}""")]
    [InlineData(NotificationCommands.Show, """{"title":7}""")]
    [InlineData(NotificationCommands.Show, """{"title":"Done","buttons":[{"id":"a"}]}""")]
    [InlineData(NotificationCommands.Show, """{"title":"Done","id":"has space"}""")]
    [InlineData(NotificationCommands.Show, """{"title":"Done","buttons":[{"id":"a","label":"A"},{"id":"b","label":"B"},{"id":"c","label":"C"},{"id":"d","label":"D"}]}""")]
    [InlineData(NotificationCommands.Remove, "{}")]
    [InlineData(NotificationCommands.Remove, """{"id":""}""")]
    [InlineData(NotificationCommands.Remove, """{"id":"a/b"}""")]
    public async Task A_request_of_another_shape_is_an_invalid_request_and_reaches_no_host(string command, string request)
    {
        var native = new RecordingNotifications();

        var outcome = await Run(Services(new SparNotifications(new NotificationsDeclaration(true), native)), command, request);

        Assert.Equal(("rejected", "invalid-request"), (outcome.Failure?.Kind, outcome.Failure?.Code));
        Assert.Empty(native.Shown);
    }

    [Fact]
    public async Task A_click_waits_for_the_page_and_keeps_its_place_among_the_launches()
    {
        var seen = new List<string>();
        var queue = new RelaunchQueue(
            (relaunch, _, _) => Add(seen, $"relaunch {relaunch.Arguments[0]}"),
            NullLogger.Instance,
            notificationHandler: (click, _, _) => Add(seen, $"click {click.Id}/{click.Button} first={click.IsFirstLaunch}"));
        queue.Start(new ServiceCollection().BuildServiceProvider());

        queue.AddNotification(new NotificationActivation("backup", null, isFirstLaunch: true));
        Assert.True(queue.TryAdd(new Relaunch(["--recipe"], Environment.CurrentDirectory)));
        var handled = new TaskCompletionSource();
        Assert.True(queue.AddNotification(new NotificationActivation("backup", "open", isFirstLaunch: false), handled));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(seen);

        queue.PageReady();
        await handled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await queue.StopAsync();

        Assert.Equal(["click backup/ first=True", "relaunch --recipe", "click backup/open first=False"], seen);
        Assert.False(queue.AddNotification(new NotificationActivation("late", null, isFirstLaunch: false)));
    }

    [Fact]
    public async Task Without_a_notification_handler_or_with_a_failing_one_the_next_launch_still_runs()
    {
        var seen = new List<string>();
        var none = new RelaunchQueue((_, _, _) => Add(seen, "relaunch"), NullLogger.Instance);
        var failing = new RelaunchQueue(
            (_, _, _) => Add(seen, "relaunch"), NullLogger.Instance, notificationHandler: (_, _, _) => throw new InvalidOperationException("bad"));

        foreach (var queue in new[] { none, failing })
        {
            queue.Start(new ServiceCollection().BuildServiceProvider());
            queue.PageReady();
            queue.AddNotification(new NotificationActivation("a", null, isFirstLaunch: false));
            var handled = new TaskCompletionSource();
            queue.TryAdd(new Relaunch(["x"], Environment.CurrentDirectory), handled);
            await handled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await queue.StopAsync();
        }

        Assert.Equal(["relaunch", "relaunch"], seen);
    }

    private static string Describe(Result<NotificationError> result) => result switch
    {
        Success => "Success",
        NotificationError.NotAllowed refused when refused.Reason == "a black-box test's moved folders" => "NotAllowed: " + refused.Reason,
        NotificationError.NotAllowed => "NotAllowed",
        NotificationError.Failed => "Failed",
    };

    private static ServiceProvider Services(INotifications notifications) =>
        new ServiceCollection().AddSingleton(notifications).BuildServiceProvider();

    private static ValueTask<SparOutcome> Run(IServiceProvider services, string command, string request) =>
        NotificationCommands.InvokeAsync(services, command, System.Text.Encoding.UTF8.GetBytes(request), TestContext.Current.CancellationToken);

    private static ValueTask Add(List<string> seen, string entry)
    {
        lock (seen)
        {
            seen.Add(entry);
        }

        return ValueTask.CompletedTask;
    }

    private sealed class RecordingNotifications : INativeNotifications
    {
        public string? Unavailable { get; set; }

        public List<string> Shown { get; } = [];

        public Task<Result<NotificationError>> ShowAsync(Notification notification, CancellationToken cancellationToken)
        {
            Shown.Add("show " + notification.Id);
            return Task.FromResult<Result<NotificationError>>(Result.Success);
        }

        public Task RemoveAsync(string id, CancellationToken cancellationToken)
        {
            Shown.Add("remove " + id);
            return Task.CompletedTask;
        }
    }
}
