using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Spar.Hosting;

namespace Spar.Tests.Registration;

/// <summary>
/// Spar's own arguments for links and files (<c>docs/app-model.md</c> 3.24): the app's own arguments are not
/// Spar's; a link with a declared scheme and a file that exists become requests, one per link and one for the files;
/// anything else is counted as dropped. The queue hands them to the open handler once the main window's page is
/// ready, in order with the relaunches.
/// </summary>
public sealed class OpenArgumentsTests : IDisposable
{
    private static readonly string[] Schemes = ["sqltool", "sql-tool.beta"];

    private readonly string _folder = Directory.CreateTempSubdirectory("spar-open Äpp-").FullName;

    /// <summary>
    /// Launches whose arguments are the app's own. Theories take their arrays from data members: the NativeAOT lane
    /// refuses a <c>params</c> theory parameter (xUnit1064).
    /// </summary>
    public static TheoryData<string[]> AppsOwn =>
    [
        Array.Empty<string>(),
        new[] { "--recipe", "nightly.sqlrecipe" },
        new[] { "sqltool:recipe/nightly" },
        new[] { "--other", "--spar-link", "sqltool:a" },
    ];

    /// <summary>Launches for a notification's click: a toast's COM activation, and D-Bus activation.</summary>
    public static TheoryData<string[]> NotificationClicks =>
    [
        new[] { "-ToastActivated", "-Embedding" },
        new[] { "--spar-dbus-activated" },
    ];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [MemberData(nameof(AppsOwn))]
    public void The_apps_own_arguments_are_not_Spars(string[] arguments) =>
        Assert.Null(OpenArguments.Read(arguments, _folder, Schemes, isFirstLaunch: false));

    [Fact]
    public void A_link_with_a_declared_scheme_is_one_request_and_another_scheme_is_dropped()
    {
        var link = Read("--spar-link", "SQLTool:recipe/nightly?run=1");
        var beta = Read("--spar-link", "sql-tool.beta:x");
        var other = Read("--spar-link", "https://example.com/");
        var notALink = Read("--spar-link", "recipe nightly");

        Assert.Equal("sqltool:recipe/nightly?run=1", Assert.Single(link.Requests).Link!.ToString());
        Assert.Equal("sql-tool.beta", Assert.Single(beta.Requests).Link!.Scheme);
        Assert.Equal((0, 1), (other.Requests.Count, other.Ignored));
        Assert.Equal((0, 1), (notALink.Requests.Count, notALink.Ignored));
    }

    [Fact]
    public void A_file_that_exists_is_a_request_with_its_full_path_and_a_missing_one_is_dropped()
    {
        var recipe = Touch("nightly copy.sqlrecipe");

        var relative = Read("--spar-file", "nightly copy.sqlrecipe");
        var full = Read("--spar-file", recipe);
        var missing = Read("--spar-file", "missing.sqlrecipe");

        Assert.Equal([recipe], Assert.Single(relative.Requests).Files);
        Assert.Null(relative.Requests[0].Link);
        Assert.Equal([recipe], Assert.Single(full.Requests).Files);
        Assert.Equal((0, 1), (missing.Requests.Count, missing.Ignored));
    }

    [Theory]
    [MemberData(nameof(NotificationClicks))]
    public void A_launch_for_a_notification_s_click_is_Spar_s_and_opens_nothing(string[] arguments)
    {
        var launch = Read(arguments);

        Assert.Equal((0, 0), (launch.Requests.Count, launch.Ignored));
    }

    [Theory]
    [InlineData("--spar-link")]
    [InlineData("--spar-file")]
    public void A_windows_argument_takes_exactly_one_item(string flag)
    {
        var none = Read(flag);
        var two = Read(flag, "sqltool:a", "sqltool:b");

        Assert.Equal((0, 0), (none.Requests.Count, none.Ignored));
        Assert.Equal((0, 2), (two.Requests.Count, two.Ignored));
    }

    [Fact]
    public void A_linux_launch_gives_a_request_per_link_and_one_for_all_its_files()
    {
        var first = Touch("first.sqlrecipe");
        var second = Touch("second ünï.sqlrecipe");

        var open = Read(
            "--spar-open",
            "sqltool:a",
            new Uri(first).AbsoluteUri,
            "https://example.com/",
            second,
            "file://server/share/remote.sqlrecipe",
            "sqltool:b",
            "missing.sqlrecipe");

        Assert.Equal(
            ["link sqltool:a", "link sqltool:b", $"files {first} | {second}"],
            open.Requests.Select(request => request.Link is { } link ? $"link {link}" : $"files {string.Join(" | ", request.Files)}"));
        Assert.Equal(3, open.Ignored);
        Assert.All(open.Requests, request => Assert.False(request.IsFirstLaunch));
    }

    [Fact]
    public async Task Opens_wait_for_the_page_and_keep_their_place_among_the_relaunches()
    {
        var seen = new List<string>();
        var queue = new RelaunchQueue(
            (relaunch, _, _) => Add(seen, $"relaunch {relaunch.Arguments[0]}"),
            NullLogger.Instance,
            (request, _, _) => Add(seen, $"open {request.Link} first={request.IsFirstLaunch}"),
            Schemes);
        queue.Start(new ServiceCollection().BuildServiceProvider());

        queue.AddFirstLaunch(["--spar-link", "sqltool:first"], _folder);
        var handled = new TaskCompletionSource();
        Assert.True(queue.TryAdd(new Relaunch(["--recipe"], _folder)));
        Assert.True(queue.TryAdd(new Relaunch(["--spar-link", "sqltool:later"], _folder), handled));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(seen);

        queue.PageReady();
        await handled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await queue.StopAsync();

        Assert.Equal(["open sqltool:first first=True", "relaunch --recipe", "open sqltool:later first=False"], seen);
    }

    [Fact]
    public async Task Without_an_open_handler_or_with_a_failing_one_the_next_launch_still_runs()
    {
        var seen = new List<string>();
        var none = new RelaunchQueue((relaunch, _, _) => Add(seen, "relaunch"), NullLogger.Instance, schemes: Schemes);
        var failing = new RelaunchQueue(
            (relaunch, _, _) => Add(seen, "relaunch"), NullLogger.Instance, (_, _, _) => throw new InvalidOperationException("bad"), Schemes);

        foreach (var queue in new[] { none, failing })
        {
            queue.Start(new ServiceCollection().BuildServiceProvider());
            queue.PageReady();
            queue.TryAdd(new Relaunch(["--spar-link", "sqltool:a"], _folder));
            var handled = new TaskCompletionSource();
            queue.TryAdd(new Relaunch(["x"], _folder), handled);
            await handled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await queue.StopAsync();
        }

        Assert.Equal(["relaunch", "relaunch"], seen);
    }

    private OpenLaunch Read(params string[] arguments) =>
        OpenArguments.Read(arguments, _folder, Schemes, isFirstLaunch: false) ?? throw new InvalidOperationException("Not Spar's arguments.");

    private string Touch(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "");
        return path;
    }

    private static ValueTask Add(List<string> seen, string entry)
    {
        lock (seen)
        {
            seen.Add(entry);
        }

        return ValueTask.CompletedTask;
    }
}
