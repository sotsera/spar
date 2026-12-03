using Spar.Dialogs;
using Spar.Files;

namespace Spar.Linux;

/// <summary>
/// The window's message dialogs as <see cref="INativeMessages"/>, from any thread (<c>docs/app-model.md</c> 6.5): a
/// <see cref="AlertDialog"/> over this window, shown on the loop without a nested loop; the message's title is the
/// dialog's message and its text the detail. GTK's alert has no icon, so the kind is not shown. The call's cancellation
/// takes the dialog down, and so does the window's teardown (<see cref="WindowDialogs"/>).
/// </summary>
internal sealed partial class AppWindow : INativeMessages
{
    HostWindow? AppWindows.IWindowControl.HostWindow => _host;

    async Task<int?> INativeMessages.ShowAsync(MessageRequest request, CancellationToken cancellationToken)
    {
        if (_ui is not { } ui)
        {
            return null;
        }

        var shown = new TaskCompletionSource<AlertDialog?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(
            () =>
            {
                if (!Controllable || cancellationToken.IsCancellationRequested)
                {
                    shown.TrySetResult(null);
                    return;
                }

                var title = request.Title.Length > 0 ? request.Title : request.Text;
                var detail = request.Title.Length > 0 ? request.Text : "";
                shown.TrySetResult(AlertDialog.Show(_window, _dialogs, title, detail, [.. request.Buttons], request.CancelButton, request.DefaultButton));
            },
            "message");

        if (await shown.Task is not { } dialog)
        {
            return null;
        }

        using var dismiss = cancellationToken.Register(() => _ui?.Post(dialog.Dismiss, "message dismissed"));
        var answer = await dialog.Answer;
        return answer >= 0 && answer < request.Buttons.Count ? answer : null;
    }
}
