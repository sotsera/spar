using System.Text;
using Spar.AppWindows;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Tests.AppWindows;

/// <summary>
/// Capture protection as the page's host command and the window's start event (<c>docs/app-model.md</c> 6.7):
/// <c>spar.setCaptureProtection</c> reaches the window's control and answers whether it took effect, a host without a
/// window answers false, and a window tells its new document what is available and what is on.
/// </summary>
public sealed class CaptureCommandsTests
{
    [Fact]
    public async Task The_page_asks_its_window_and_hears_whether_it_took_effect()
    {
        var control = new FakeControl { Answer = true };
        var handle = new AppWindowHandle("main", "main");
        handle.Attach(control);
        var window = new HostWindow(TimeProvider.System, null) { Handle = handle };

        var on = await WindowCommands.InvokeAsync(window, CaptureCommands.Set, Json("""{"protect":true}"""), CancellationToken.None);
        control.Answer = false;
        var off = await WindowCommands.InvokeAsync(window, CaptureCommands.Set, Json("""{"protect":false}"""), CancellationToken.None);

        Assert.Equal(("true", "false"), (Text(on), Text(off)));
        Assert.Equal([true, false], control.Asked);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"protect":"yes"}""")]
    [InlineData("true")]
    public async Task A_request_that_is_not_protect_true_or_false_is_refused(string request)
    {
        var refused = await WindowCommands.InvokeAsync(null, CaptureCommands.Set, Json(request), CancellationToken.None);

        Assert.Equal("invalid-request", refused.Failure?.Code);
    }

    [Fact]
    public async Task A_host_without_a_window_answers_false()
    {
        var answer = await WindowCommands.InvokeAsync(new HostWindow(TimeProvider.System, null), CaptureCommands.Set, Json("""{"protect":true}"""), CancellationToken.None);

        Assert.Equal("false", Text(answer));
    }

    [Fact]
    public void A_window_tells_its_new_document_what_is_available_and_on()
    {
        var state = new CaptureState(available: true) { Protected = true };

        var events = WindowCommands.StartEvents(new HostWindow(TimeProvider.System, null) { Capture = state }).ToList();

        Assert.Equal(CaptureCommands.Event, Assert.Single(events).Name);
        Assert.Equal("""{"available":true,"protected":true}""", Encoding.UTF8.GetString(events[0].Payload.Span));
    }

    [Fact]
    public async Task A_closed_window_answers_false_without_asking()
    {
        var control = new FakeControl { Answer = true };
        var handle = new AppWindowHandle("note-1", "note");
        handle.Attach(control);
        handle.MarkClosed();

        var took = await handle.SetCaptureProtectionAsync(true);

        Assert.False(took);
        Assert.Empty(control.Asked);
    }

    private static ReadOnlyMemory<byte> Json(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(SparOutcome outcome) => Encoding.UTF8.GetString(outcome.Payload.Span);

    private sealed class FakeControl : IWindowControl
    {
        public bool TaskbarAvailable => true;

        public List<TaskbarState> Taskbar { get; } = [];

        public Spar.Files.HostWindow? HostWindow => null;

        public bool Answer { get; set; }

        public List<bool> Asked { get; } = [];

        public Task<bool> SetCaptureProtectionAsync(bool protect)
        {
            Asked.Add(protect);
            return Task.FromResult(Answer);
        }

        public void Focus()
        {
        }

        public void Minimize()
        {
        }

        public void Maximize()
        {
        }

        public void Restore()
        {
        }

        public void SetSize(int width, int height)
        {
        }

        public void SetTitle(string title)
        {
        }

        public void SetZoom(double factor)
        {
        }

        public Task<bool> CloseAsync() => Task.FromResult(true);

        public void TaskbarChanged(WindowTaskbar taskbar) => Taskbar.Add(taskbar.State);
    }
}
