using System.Runtime.Versioning;
using System.Text;
using Spar.AppWindows;
using Spar.Files;
using Spar.Hosting;
using Spar.Linux;
using Spar.Runtime;

namespace Spar.Tests.AppWindows;

/// <summary>
/// The page's context menus as the host command <c>spar.showMenu</c> (<c>docs/app-model.md</c> 6.4): the request's
/// point and items reach the window's menus, the chosen item's id is the answer, nothing chosen is <c>dismissed</c>, a
/// host without native menus answers <c>dismissed</c> at once, and a malformed request never reaches the menus. The
/// test windows' presenter queues each menu for the test to answer.
/// </summary>
public sealed class MenuCommandsTests
{
    private const string Menu = """
        {"x":12.5,"y":40,"items":[
          {"id":"0","label":"Copy row","shortcut":"Ctrl+C","enabled":true,"checked":false},
          {"separator":true},
          {"id":"1","label":"Off","enabled":false},
          {"label":"More","enabled":true,"items":[{"id":"2","label":"Inside","checked":true}]}
        ]}
        """;

    [Fact]
    public async Task The_items_reach_the_menus_and_the_chosen_id_is_the_answer()
    {
        var menus = new FakeMenus { Answer = "2" };
        var window = new HostWindow(TimeProvider.System, null) { Menus = menus };

        var chosen = await WindowCommands.InvokeAsync(window, MenuCommands.Show, Json(Menu), CancellationToken.None);

        Assert.Equal(("""{"id":"2"}""", SparOutcomeKind.Value), (Text(chosen), chosen.Kind));
        var (x, y, items) = menus.Shown.Single();
        Assert.Equal((12.5, 40.0), (x, y));
        Assert.Equal(4, items.Count);
        Assert.Equal(new MenuItem("0", "Copy row", "Ctrl+C", true, false, null), items[0]);
        Assert.True(items[1].IsSeparator);
        Assert.False(items[2].Enabled);
        Assert.Equal(("More", "Inside", true), (items[3].Label, items[3].Items![0].Label, items[3].Items![0].Checked));
    }

    [Fact]
    public async Task Nothing_chosen_and_a_host_without_menus_answer_dismissed()
    {
        var window = new HostWindow(TimeProvider.System, null) { Menus = new FakeMenus { Answer = null } };
        var browser = new HostWindow(TimeProvider.System, null);

        var nothing = await WindowCommands.InvokeAsync(window, MenuCommands.Show, Json(Menu), CancellationToken.None);
        var none = await WindowCommands.InvokeAsync(browser, MenuCommands.Show, Json(Menu), CancellationToken.None);
        var noWindow = await WindowCommands.InvokeAsync(null, MenuCommands.Show, Json(Menu), CancellationToken.None);

        Assert.All([nothing, none, noWindow], answer => Assert.Equal(("""{"code":"dismissed"}""", SparOutcomeKind.Error), (Text(answer), answer.Kind)));
    }

    [Theory]
    [InlineData("""{"x":1,"y":1,"items":[]}""")]
    [InlineData("""{"y":1,"items":[{"id":"0","label":"A"}]}""")]
    [InlineData("""{"x":"1","y":1,"items":[{"id":"0","label":"A"}]}""")]
    [InlineData("""{"x":1,"y":1,"items":[{"label":"A"}]}""")]
    [InlineData("""{"x":1,"y":1,"items":[{"id":"0"}]}""")]
    [InlineData("""{"x":1,"y":1,"items":[{"id":"0","label":""}]}""")]
    [InlineData("""{"x":1,"y":1,"items":[{"id":"0","label":"A"},{"id":"0","label":"B"}]}""")]
    [InlineData("""{"x":1,"y":1,"items":[{"id":"0","label":"A","shortcut":3}]}""")]
    [InlineData("""{"x":1,"y":1,"items":[{"label":"A","items":[{"label":"B","items":[{"id":"0","label":"C"}]}]}]}""")]
    [InlineData("""{"x":1,"y":1,"items":["-"]}""")]
    [InlineData("[]")]
    [InlineData("not json")]
    public async Task A_malformed_request_is_refused_before_the_menus(string request)
    {
        var menus = new FakeMenus();
        var window = new HostWindow(TimeProvider.System, null) { Menus = menus };

        var refused = await WindowCommands.InvokeAsync(window, MenuCommands.Show, Json(request), CancellationToken.None);

        Assert.Equal("invalid-request", refused.Failure?.Code);
        Assert.Empty(menus.Shown);
    }

    [Fact]
    public async Task Too_many_items_and_too_long_a_label_are_refused_naming_the_limit()
    {
        var window = new HostWindow(TimeProvider.System, null) { Menus = new FakeMenus() };
        var many = string.Join(",", Enumerable.Range(0, MenuCommands.MaxItems + 1).Select(index => $$"""{"id":"{{index}}","label":"A"}"""));
        var label = new string('a', MenuCommands.MaxLabelLength + 1);

        var tooMany = await WindowCommands.InvokeAsync(window, MenuCommands.Show, Json($$"""{"x":1,"y":1,"items":[{{many}}]}"""), CancellationToken.None);
        var tooLong = await WindowCommands.InvokeAsync(window, MenuCommands.Show, Json($$"""{"x":1,"y":1,"items":[{"id":"0","label":"{{label}}"}]}"""), CancellationToken.None);

        Assert.Contains("500", tooMany.Failure?.Detail, StringComparison.Ordinal);
        Assert.Contains("256", tooLong.Failure?.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_test_windows_presenter_queues_each_menu_until_the_test_answers_it()
    {
        var menus = new TestMenus();
        var window = new HostWindow(TimeProvider.System, null) { Menus = menus };
        using var cancelled = new CancellationTokenSource();

        var first = WindowCommands.InvokeAsync(window, MenuCommands.Show, Json(Menu), CancellationToken.None).AsTask();
        var taken = await menus.NextAsync(CancellationToken.None);
        Assert.False(first.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => taken.Choose(taken.Items[2]));
        taken.Choose(taken.Items[0]);
        var second = WindowCommands.InvokeAsync(window, MenuCommands.Show, Json(Menu), cancelled.Token).AsTask();
        _ = await menus.NextAsync(CancellationToken.None);
        await cancelled.CancelAsync();

        Assert.Equal("""{"id":"0"}""", Text(await first));
        Assert.Equal("""{"code":"dismissed"}""", Text(await second));
    }

    private static ReadOnlyMemory<byte> Json(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(SparOutcome outcome) => Encoding.UTF8.GetString(outcome.Payload.Span);

    private sealed class FakeMenus : IContextMenus
    {
        public string? Answer { get; init; }

        public List<(double X, double Y, IReadOnlyList<MenuItem> Items)> Shown { get; } = [];

        public Task<string?> ShowAsync(double x, double y, IReadOnlyList<MenuItem> items, CancellationToken cancellationToken)
        {
            Shown.Add((x, y, items));
            return Task.FromResult(Answer);
        }
    }
}

/// <summary>The Linux host's shortcut text for a popover menu: the SDK's "Ctrl+Shift+K" as GTK's accelerator.</summary>
[SupportedOSPlatform("linux")]
public sealed class GtkAcceleratorTests
{
    [Theory]
    [InlineData("Ctrl+K", "<Control>k")]
    [InlineData("Ctrl+Shift+Alt+Z", "<Control><Shift><Alt>z")]
    [InlineData("F2", "F2")]
    [InlineData("F24", "F24")]
    [InlineData("Ctrl+1", "<Control>1")]
    [InlineData("Ctrl++", "<Control>plus")]
    [InlineData("Ctrl+,", "<Control>comma")]
    [InlineData("Shift+Space", "<Shift>space")]
    [InlineData("Alt+Up", "<Alt>Up")]
    [InlineData("Ctrl+PageDown", "<Control>Page_Down")]
    [InlineData("Ctrl+Enter", "<Control>Return")]
    [InlineData("Delete", "Delete")]
    public void A_shortcut_becomes_gtks_accelerator(string shortcut, string accelerator) =>
        Assert.Equal(accelerator, GtkAccelerator.From(shortcut));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Meta+K")]
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+Nope")]
    [InlineData("Ctrl+é")]
    public void A_shortcut_gtk_would_not_read_has_none(string? shortcut) => Assert.Null(GtkAccelerator.From(shortcut));
}
