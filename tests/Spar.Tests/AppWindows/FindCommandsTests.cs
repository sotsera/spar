using System.Text;
using Spar.AppWindows;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Tests.AppWindows;

/// <summary>
/// The page's find in page as host commands (<c>docs/app-model.md</c> 6.8): <c>spar.find</c> reads its text and case
/// and answers the matches, an empty text clears the search, the moves and the stop reach the window's engine, a host
/// without one answers <c>unavailable</c>, and a window with <c>FindInPage()</c> tells its page at the start.
/// </summary>
public sealed class FindCommandsTests
{
    [Fact]
    public async Task A_search_reaches_the_engine_with_its_case_and_answers_the_matches()
    {
        var engine = new FakeFind { Answer = new FindMatches(5, 1) };
        var window = new HostWindow(TimeProvider.System, null) { Find = engine };

        var found = await WindowCommands.InvokeAsync(window, FindCommands.Start, Json("""{"text":"quokka","matchCase":true}"""), CancellationToken.None);
        var next = await WindowCommands.InvokeAsync(window, FindCommands.Next, Json("{}"), CancellationToken.None);
        var previous = await WindowCommands.InvokeAsync(window, FindCommands.Previous, Json("{}"), CancellationToken.None);
        var stopped = await WindowCommands.InvokeAsync(window, FindCommands.Stop, Json("{}"), CancellationToken.None);

        Assert.Equal(("""{"count":5,"index":1}""", SparOutcomeKind.Value), (Text(found), found.Kind));
        Assert.Equal(SparOutcomeKind.Value, next.Kind);
        Assert.Equal(SparOutcomeKind.Value, previous.Kind);
        Assert.Equal(SparOutcomeKind.Value, stopped.Kind);
        Assert.Equal(["start quokka True", "next", "previous", "stop"], engine.Calls);
    }

    [Fact]
    public async Task An_empty_text_clears_the_search_and_answers_no_matches()
    {
        var engine = new FakeFind();
        var window = new HostWindow(TimeProvider.System, null) { Find = engine };

        var cleared = await WindowCommands.InvokeAsync(window, FindCommands.Start, Json("""{"text":""}"""), CancellationToken.None);

        Assert.Equal("""{"count":0,"index":0}""", Text(cleared));
        Assert.Equal(["stop"], engine.Calls);
    }

    [Theory]
    [InlineData("""{"matchCase":false}""")]
    [InlineData("""{"text":3}""")]
    [InlineData("""{"text":"a","matchCase":"yes"}""")]
    [InlineData("[]")]
    [InlineData("not json")]
    public async Task A_request_that_is_not_text_and_case_is_refused_before_the_engine(string request)
    {
        var engine = new FakeFind();
        var window = new HostWindow(TimeProvider.System, null) { Find = engine };

        var refused = await WindowCommands.InvokeAsync(window, FindCommands.Start, Json(request), CancellationToken.None);

        Assert.Equal("invalid-request", refused.Failure?.Code);
        Assert.Empty(engine.Calls);
    }

    [Fact]
    public async Task A_text_longer_than_the_limit_is_refused_with_its_length()
    {
        var window = new HostWindow(TimeProvider.System, null) { Find = new FakeFind() };
        var text = new string('a', FindCommands.MaxTextLength + 1);

        var refused = await WindowCommands.InvokeAsync(window, FindCommands.Start, Json($$"""{"text":"{{text}}"}"""), CancellationToken.None);

        Assert.Contains("1001", refused.Failure?.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_host_without_find_in_page_answers_unavailable_with_the_reason()
    {
        var browser = new HostWindow(TimeProvider.System, null);

        var answer = await WindowCommands.InvokeAsync(browser, FindCommands.Next, Json("{}"), CancellationToken.None);
        var none = await WindowCommands.InvokeAsync(null, FindCommands.Start, Json("""{"text":"a"}"""), CancellationToken.None);

        Assert.Equal(SparOutcomeKind.Error, answer.Kind);
        Assert.StartsWith("""{"code":"unavailable","reason":""", Text(answer), StringComparison.Ordinal);
        Assert.Equal(SparOutcomeKind.Error, none.Kind);
    }

    [Fact]
    public void A_window_with_find_in_page_tells_its_page_at_the_start_and_one_without_does_not()
    {
        var with = WindowCommands.StartEvents(new HostWindow(TimeProvider.System, null) { FindBar = true }).Select(e => e.Name);
        var without = WindowCommands.StartEvents(new HostWindow(TimeProvider.System, null)).Select(e => e.Name);

        Assert.Equal([FindCommands.BarEvent], with);
        Assert.Empty(without);
    }

    [Fact]
    public void FindInPage_turns_the_bar_on_for_the_kind()
    {
        var options = new WindowOptions();

        var before = options.FindBar;
        options.FindInPage();

        Assert.False(before);
        Assert.True(options.FindBar);
    }

    private static ReadOnlyMemory<byte> Json(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(SparOutcome outcome) => Encoding.UTF8.GetString(outcome.Payload.Span);

    private sealed class FakeFind : IFindInPage
    {
        public FindMatches Answer { get; init; }

        public List<string> Calls { get; } = [];

        public Task<FindMatches> StartAsync(string text, bool matchCase)
        {
            Calls.Add($"start {text} {matchCase}");
            return Task.FromResult(Answer);
        }

        public Task<FindMatches> NextAsync()
        {
            Calls.Add("next");
            return Task.FromResult(Answer);
        }

        public Task<FindMatches> PreviousAsync()
        {
            Calls.Add("previous");
            return Task.FromResult(Answer);
        }

        public Task StopAsync()
        {
            Calls.Add("stop");
            return Task.CompletedTask;
        }
    }
}
