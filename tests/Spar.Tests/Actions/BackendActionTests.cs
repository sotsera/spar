using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Spar.Actions;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Tests.Actions;

/// <summary>
/// C# actions (<c>docs/app-model.md</c> 6.4; decision "M3e's decide-first questions", item 4): <c>spar.Action</c>
/// checks its id, label and shortcut, and a duplicate id, a tray item's included, fails at once naming both; the page's
/// <c>spar.runAction</c> runs the action with its service from a scope of its own and answers once it ended; an
/// unknown id or a malformed request is <c>invalid-request</c>, the action's exception <c>failed</c>, its own
/// cancellation <c>cancelled</c>; a window with an allow-list runs only the actions it names.
/// </summary>
public sealed class BackendActionTests
{
    [Fact]
    public async Task The_page_runs_an_action_with_its_service_from_a_scope_of_its_own()
    {
        var builder = new SparBuilder([]);
        builder.Services.AddScoped<Counter>();
        builder.Services.AddSingleton<Seen>();
        builder.Action<Counter>("count", "Count", counter => counter.Add());
        builder.Action<Counter>("countLater", "Count later", async (counter, token) =>
        {
            await Task.Delay(10, token);
            counter.Add();
        });
        await using var services = builder.Services.BuildServiceProvider();

        var first = await Run(services, """{"id":"count"}""");
        var second = await Run(services, """{"id":"countLater"}""");

        Assert.Equal([SparOutcomeKind.Value, SparOutcomeKind.Value], [first.Kind, second.Kind]);
        var seen = services.GetRequiredService<Seen>();
        Assert.Equal(2, seen.Counters.Count);
        Assert.NotSame(seen.Counters[0], seen.Counters[1]);
    }

    [Theory]
    [InlineData("""{"id":"nothing"}""")]
    [InlineData("""{"id":3}""")]
    [InlineData("""{}""")]
    [InlineData("not json")]
    public async Task An_unknown_id_or_a_malformed_request_is_refused(string request)
    {
        var builder = new SparBuilder([]);
        builder.Action<Seen>("count", "Count", _ => { });
        await using var services = builder.Services.BuildServiceProvider();

        var refused = await Run(services, request);

        Assert.Equal(("rejected", "invalid-request"), (refused.Failure?.Kind, refused.Failure?.Code));
    }

    [Fact]
    public async Task The_actions_exception_is_failed_and_its_own_cancellation_cancelled()
    {
        var builder = new SparBuilder([]);
        builder.Services.AddSingleton<Seen>();
        builder.Action<Seen>("broken", "Broken", _ => throw new InvalidOperationException("no clock"));
        builder.Action<Seen>("slow", "Slow", (_, token) => Task.Delay(Timeout.Infinite, token));
        await using var services = builder.Services.BuildServiceProvider();
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var failed = await Run(services, """{"id":"broken"}""");
        var running = Run(services, """{"id":"slow"}""", cancellationToken: cancelled.Token);
        await cancelled.CancelAsync();
        var stopped = await running;

        Assert.Equal(("failed", "InvalidOperationException: no clock"), (failed.Failure?.Kind, failed.Failure?.Detail));
        Assert.Equal("cancelled", stopped.Failure?.Kind);
    }

    [Fact]
    public async Task A_window_with_an_allow_list_runs_only_the_actions_it_names()
    {
        var builder = new SparBuilder([]);
        builder.Services.AddSingleton<Seen>();
        builder.Action<Seen>("pause", "Pause", _ => { });
        builder.Action<Seen>("reset", "Reset", _ => { });
        builder.Window("settings", w => w.Route("/settings").Commands(c => c.AllowActions("pause")));
        var typo = new SparBuilder([]);
        typo.Window("settings", w => w.Route("/settings").Commands(c => c.AllowActions("paused")));
        builder.ResolveWindows(EmptyCatalog());
        await using var services = builder.Services.BuildServiceProvider();
        var settings = new HostWindow(TimeProvider.System, null) { Name = "settings", Access = builder.WindowKinds["settings"].Access };

        var allowed = await Run(services, """{"id":"pause"}""", settings);
        var refused = await Run(services, """{"id":"reset"}""", settings);

        Assert.Equal(SparOutcomeKind.Value, allowed.Kind);
        Assert.Equal(("rejected", "forbidden-command", "window 'settings' may not run the action 'reset'"), (refused.Failure?.Kind, refused.Failure?.Code, refused.Failure?.Detail));
        Assert.Contains("the action 'paused'", Assert.Throws<InvalidOperationException>(() => typo.ResolveWindows(EmptyCatalog())).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_id_declared_twice_fails_at_once_naming_both_and_a_tray_items_counts()
    {
        var builder = new SparBuilder([]);
        builder.Action<Seen>("pause", "Pause monitoring", _ => { });
        builder.Actions.AddTrayItem("open", "Open the window");

        var twice = Assert.Throws<InvalidOperationException>(() => builder.Action<Seen>("pause", "Pause the clock", _ => { }));
        var tray = Assert.Throws<InvalidOperationException>(() => builder.Actions.AddTrayItem("pause", "Pause"));
        var action = Assert.Throws<InvalidOperationException>(() => builder.Action<Seen>("open", "Open", _ => { }));

        Assert.Equal("The action 'pause' (\"Pause the clock\") is declared twice; the first is \"Pause monitoring\". Give each action and tray item its own id.", twice.Message);
        Assert.Contains("already declared, by \"Pause monitoring\"", tray.Message, StringComparison.Ordinal);
        Assert.Contains("the first is \"Open the window\"", action.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Pause", "Pause")]
    [InlineData("pause-it", "Pause")]
    [InlineData("", "Pause")]
    [InlineData("pause", "")]
    [InlineData("pause", "Two\nlines")]
    public void An_id_or_a_label_that_breaks_the_rules_throws(string id, string label)
    {
        var builder = new SparBuilder([]);

        Assert.Throws<ArgumentException>(() => builder.Action<Seen>(id, label, _ => { }));
    }

    [Fact]
    public void A_shortcut_is_one_for_every_OS_or_one_per_OS_and_never_empty()
    {
        Shortcut same = "Ctrl+Shift+P";
        var perOs = new Shortcut(Windows: "Ctrl+Y", Linux: "Ctrl+Shift+Z");
        var builder = new SparBuilder([]);

        Assert.Equal("Ctrl+Shift+P", same.ForThisOs);
        Assert.Equal(OperatingSystem.IsWindows() ? "Ctrl+Y" : "Ctrl+Shift+Z", perOs.ForThisOs);
        Assert.Throws<ArgumentException>(() => builder.Action<Seen>("pause", "Pause", _ => { }, new Shortcut()));
        Assert.Throws<ArgumentException>(() => builder.Action<Seen>("pause", "Pause", _ => { }, " "));
    }

    private static ValueTask<SparOutcome> Run(IServiceProvider services, string request, HostWindow? window = null, CancellationToken? cancellationToken = null) =>
        ActionCommands.InvokeAsync(services, window, Encoding.UTF8.GetBytes(request), cancellationToken ?? TestContext.Current.CancellationToken);

    private static SparCatalog EmptyCatalog() => new("0000000000000000", [], _ => { });

    private sealed class Seen
    {
        public List<Counter> Counters { get; } = [];
    }

    private sealed class Counter(Seen seen)
    {
        public void Add() => seen.Counters.Add(this);
    }
}
