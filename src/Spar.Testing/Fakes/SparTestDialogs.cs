using System.Collections.Concurrent;
using Spar.Dialogs;

namespace Spar.Testing;

/// <summary>A message dialog the app showed under the test host (<see cref="SparTestDialogs.Shown"/>).</summary>
/// <param name="Default">The button Enter chooses.</param>
/// <param name="Cancel">The button Escape chooses; null when Escape dismisses the dialog.</param>
public sealed record SparTestMessage(string Title, string Text, MessageKind Kind, IReadOnlyList<string> Buttons, string Default, string? Cancel);

/// <summary>
/// The message dialogs of a test app (<c>app.Dialogs</c>): no dialog reaches the screen; each one the app shows, from
/// C# (<c>IDialogs</c>) or from the page (<c>dialogs.message</c>), takes the next answer the test queued, in order.
/// Queue the answer before the call that shows the dialog. A dialog with no answer queued, or whose answer names a
/// button it does not have, is dismissed and reported in <c>app.Problems</c>. The browser's own <c>alert</c>,
/// <c>confirm</c> and <c>prompt</c> are the page's to answer (<c>app.Page.AcceptDialogs</c>).
/// </summary>
public sealed class SparTestDialogs : INativeMessages
{
    private readonly ConcurrentQueue<string?> _answers = new();
    private readonly ConcurrentQueue<SparTestMessage> _shown = new();
    private readonly Action<string> _problem;

    internal SparTestDialogs(Action<string> problem)
    {
        _problem = problem;
    }

    /// <summary>Every message dialog the app showed, in order.</summary>
    public IReadOnlyList<SparTestMessage> Shown => [.. _shown];

    /// <summary>The next dialog's button with this label is chosen.</summary>
    public SparTestDialogs Choose(string button)
    {
        ArgumentException.ThrowIfNullOrEmpty(button);
        _answers.Enqueue(button);
        return this;
    }

    /// <summary>The next dialog is closed by the user without a button (Escape or its close button, with no cancel button).</summary>
    public SparTestDialogs Dismiss()
    {
        _answers.Enqueue(null);
        return this;
    }

    Task<int?> INativeMessages.ShowAsync(MessageRequest request, CancellationToken cancellationToken)
    {
        var cancel = request.CancelButton >= 0 ? request.Buttons[request.CancelButton] : null;
        _shown.Enqueue(new SparTestMessage(request.Title, request.Text, request.Kind, request.Buttons, request.Buttons[request.DefaultButton], cancel));
        if (!_answers.TryDequeue(out var answer))
        {
            _problem($"The app showed the message \"{request.Title}\" and the test queued no answer: call app.Dialogs.Choose(…) or Dismiss() first.");
            return Task.FromResult<int?>(null);
        }

        if (answer is null)
        {
            return Task.FromResult<int?>(null);
        }

        var index = request.Buttons.ToList().IndexOf(answer);
        if (index < 0)
        {
            _problem($"The test chose \"{answer}\", which the message \"{request.Title}\" has no button for: it has {string.Join(", ", request.Buttons)}.");
            return Task.FromResult<int?>(null);
        }

        return Task.FromResult<int?>(index);
    }
}
