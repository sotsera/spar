using Spar.Files;
using Spar.Dialogs;

namespace Spar.Windows;

/// <summary>
/// The window's message dialogs as <see cref="INativeMessages"/>, from any thread (<c>docs/app-model.md</c> 6.5): each a
/// <see cref="MessageDialog"/> on a thread of its own, owned by this window. The call's cancellation takes its dialog
/// down, and so does the window's teardown, before the window goes.
/// </summary>
internal sealed partial class AppWindow : INativeMessages
{
    private readonly Lock _messagesGate = new();
    private readonly List<MessageDialog> _messages = [];

    HostWindow? AppWindows.IWindowControl.HostWindow => _files;

    async Task<int?> INativeMessages.ShowAsync(MessageRequest request, CancellationToken cancellationToken)
    {
        if (!Controllable)
        {
            return null;
        }

        var dialog = MessageDialog.Show(_window, _title, request, Report);
        lock (_messagesGate)
        {
            _messages.Add(dialog);
        }

        try
        {
            using var dismiss = cancellationToken.Register(dialog.Dismiss);
            return await dialog.Result;
        }
        finally
        {
            lock (_messagesGate)
            {
                _messages.Remove(dialog);
            }
        }
    }

    /// <summary>Takes down the window's open message dialogs; their calls answer dismissed. Any thread.</summary>
    private void DismissMessages()
    {
        MessageDialog[] open;
        lock (_messagesGate)
        {
            open = [.. _messages];
        }

        foreach (var dialog in open)
        {
            dialog.Dismiss();
        }
    }
}
