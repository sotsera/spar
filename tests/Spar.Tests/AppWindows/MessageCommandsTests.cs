using System.Text;
using Spar.AppWindows;
using Spar.Dialogs;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Tests.AppWindows;

/// <summary>
/// The page's message dialogs as the host command <c>spar.showMessage</c> and C#'s <c>IDialogs</c>
/// (<c>docs/app-model.md</c> 6.5): the request reaches the window's dialogs with its kind, default and cancel; the
/// label chosen is the answer; nothing chosen is <c>dismissed</c>, as is a host without native dialogs; a malformed
/// request never reaches the dialogs, and C#'s options that are not valid throw.
/// </summary>
public sealed class MessageCommandsTests
{
    private const string Message = """{"title":"Delete?","text":"Gone for good.","kind":"warning","buttons":["Delete","Keep"],"default":"Keep","cancel":"Keep"}""";

    [Fact]
    public async Task The_message_reaches_the_dialogs_and_the_label_chosen_is_the_answer()
    {
        var messages = new FakeMessages { Answer = 0 };
        var window = new HostWindow(TimeProvider.System, null) { Messages = messages };

        var chosen = await WindowCommands.InvokeAsync(window, MessageCommands.Show, Json(Message), CancellationToken.None);

        Assert.Equal(("""{"button":"Delete"}""", SparOutcomeKind.Value), (Text(chosen), chosen.Kind));
        var shown = messages.Shown.Single();
        Assert.Equal(("Delete?", "Gone for good.", MessageKind.Warning), (shown.Title, shown.Text, shown.Kind));
        Assert.Equal(["Delete", "Keep"], shown.Buttons);
        Assert.Equal((1, 1), (shown.DefaultButton, shown.CancelButton));
    }

    [Fact]
    public async Task Nothing_chosen_and_a_host_without_dialogs_answer_dismissed()
    {
        var window = new HostWindow(TimeProvider.System, null) { Messages = new FakeMessages { Answer = null } };
        var browser = new HostWindow(TimeProvider.System, null);

        var nothing = await WindowCommands.InvokeAsync(window, MessageCommands.Show, Json(Message), CancellationToken.None);
        var none = await WindowCommands.InvokeAsync(browser, MessageCommands.Show, Json(Message), CancellationToken.None);

        Assert.All([nothing, none], answer => Assert.Equal(("""{"code":"dismissed"}""", SparOutcomeKind.Error), (Text(answer), answer.Kind)));
    }

    [Fact]
    public async Task Without_a_default_the_first_button_is_and_without_a_cancel_escape_dismisses()
    {
        var messages = new FakeMessages { Answer = 0 };
        var window = new HostWindow(TimeProvider.System, null) { Messages = messages };

        _ = await WindowCommands.InvokeAsync(window, MessageCommands.Show, Json("""{"title":"Saved","text":"","buttons":["OK"]}"""), CancellationToken.None);

        var shown = messages.Shown.Single();
        Assert.Equal((MessageKind.Info, 0, -1), (shown.Kind, shown.DefaultButton, shown.CancelButton));
    }

    [Theory]
    [InlineData("""{"text":"","buttons":["OK"]}""")]
    [InlineData("""{"title":"A","buttons":["OK"]}""")]
    [InlineData("""{"title":"A","text":"","buttons":[]}""")]
    [InlineData("""{"title":"A","text":"","buttons":["1","2","3","4","5","6","7"]}""")]
    [InlineData("""{"title":"A","text":"","buttons":["OK","OK"]}""")]
    [InlineData("""{"title":"A","text":"","buttons":[""]}""")]
    [InlineData("""{"title":"A","text":"","buttons":[3]}""")]
    [InlineData("""{"title":"A","text":"","buttons":["OK"],"default":"No"}""")]
    [InlineData("""{"title":"A","text":"","buttons":["OK"],"cancel":"No"}""")]
    [InlineData("""{"title":"A","text":"","buttons":["OK"],"kind":"question"}""")]
    [InlineData("""{"title":3,"text":"","buttons":["OK"]}""")]
    [InlineData("not json")]
    public async Task A_malformed_request_is_refused_before_the_dialogs(string request)
    {
        var messages = new FakeMessages();
        var window = new HostWindow(TimeProvider.System, null) { Messages = messages };

        var refused = await WindowCommands.InvokeAsync(window, MessageCommands.Show, Json(request), CancellationToken.None);

        Assert.Equal("invalid-request", refused.Failure?.Code);
        Assert.Empty(messages.Shown);
    }

    [Fact]
    public async Task Csharp_asks_over_the_calls_window_and_reads_the_label_or_why_there_is_none()
    {
        var messages = new FakeMessages { Answer = 1 };
        var window = new HostWindow(TimeProvider.System, null) { Messages = messages };
        var options = new MessageOptions("Save?", "Unsaved changes.", ["Save", "Discard"]) { Cancel = "Discard" };

        var chosen = await Ask(window, options);
        messages.Answer = null;
        var dismissed = await Ask(window, options);
        var unavailable = await Ask(new HostWindow(TimeProvider.System, null), options);

        Assert.True(chosen.TryGetValue(out var label) && label == "Discard");
        Assert.IsType<DialogError.Dismissed>(dismissed.Error);
        Assert.Contains("no message dialogs", Assert.IsType<DialogError.Unavailable>(unavailable.Error).Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Csharp_options_that_are_not_valid_throw()
    {
        var window = new HostWindow(TimeProvider.System, null) { Messages = new FakeMessages() };

        var noButtons = await Assert.ThrowsAsync<ArgumentException>(() => Ask(window, new MessageOptions("A", "", [])));
        var wrongDefault = await Assert.ThrowsAsync<ArgumentException>(() => Ask(window, new MessageOptions("A", "", ["OK"], "No")));

        Assert.Contains("1 to 6 buttons", noButtons.Message, StringComparison.Ordinal);
        Assert.Contains("among its buttons", wrongDefault.Message, StringComparison.Ordinal);
    }

    private static Task<Result<string, DialogError>> Ask(HostWindow window, MessageOptions options)
    {
        var call = new SparCall();
        call.Start(1, "test", "ask", SparCaller.Page, CancellationToken.None, window);
        return new SparDialogs(call, new NoWindows()).MessageAsync(options, CancellationToken.None);
    }

    private static ReadOnlyMemory<byte> Json(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(SparOutcome outcome) => Encoding.UTF8.GetString(outcome.Payload.Span);

    private sealed class FakeMessages : INativeMessages
    {
        public int? Answer { get; set; }

        public List<MessageRequest> Shown { get; } = [];

        public Task<int?> ShowAsync(MessageRequest request, CancellationToken cancellationToken)
        {
            Shown.Add(request);
            return Task.FromResult(Answer);
        }
    }

    private sealed class NoWindows : IWindows
    {
        public IAppWindow Main => throw new InvalidOperationException("No main window in this test.");

        public IReadOnlyList<IAppWindow> All => [];

        public event EventHandler<IAppWindow>? Opened { add { } remove { } }

        public event EventHandler<IAppWindow>? Closed { add { } remove { } }

        public Task<Result<IAppWindow, WindowOpenError>> OpenAsync(string kind, string? parameters = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
