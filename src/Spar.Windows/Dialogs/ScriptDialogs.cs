using Spar.Dialogs;
using Spar.Hosting;
using Spar.Windows.Interop;
using Windows.Win32.Foundation;

namespace Spar.Windows;

/// <summary>
/// The browser's <c>alert</c>, <c>confirm</c> and <c>prompt</c> as the OS's own dialogs (<c>docs/app-model.md</c> 6.5;
/// decision "The menus and tray design, from the menus-tray spike", item 7): with the WebView's own dialogs off,
/// <c>ScriptDialogOpening</c> takes a deferral, shows a task dialog (with Windows' own OK and Cancel) or the input box
/// on a thread of their own, and completes the deferral on the UI thread once answered, so the page's script waits and
/// the window's thread never does. <c>beforeunload</c> never asks: it is accepted at once, since closing goes through the
/// app's two-stage close. Only an app's own windows have these; a test window's page answers its dialogs itself.
/// </summary>
internal sealed class ScriptDialogs(UiThread ui, HWND owner, string appName, HostLog log)
{
    private readonly List<Action> _open = [];

    /// <summary><c>ScriptDialogOpening</c> (UI thread): the args are borrowed, so the deferred answer keeps its own reference.</summary>
    public void OnOpening(nint argsPointer)
    {
        var args = Com.Borrow<ICoreWebView2ScriptDialogOpeningEventArgs>(argsPointer);
        var deferred = false;
        try
        {
            var kind = (ScriptDialogKind)args.GetKind();
            if (kind == ScriptDialogKind.BeforeUnload)
            {
                args.Accept();
                return;
            }

            var message = args.GetMessage();
            var deferral = Com.Take<ICoreWebView2Deferral>(args.GetDeferral());
            deferred = true;
            if (kind == ScriptDialogKind.Prompt)
            {
                var box = InputBox.Show(owner, appName, message, args.GetDefaultText(), Report);
                Track(box.Dismiss, box.Result, text => Answer(args, deferral, text is not null, text));
                return;
            }

            var buttons = kind == ScriptDialogKind.Alert ? new[] { "OK" } : ["OK", "Cancel"];
            var cancel = kind == ScriptDialogKind.Alert ? "OK" : "Cancel";
            var request = MessageRequest.From("", Shorten(message), MessageKind.Info, buttons, null, cancel, out _)!;
            var dialog = MessageDialog.Show(owner, appName, request, Report, osButtons: true);
            Track(dialog.Dismiss, dialog.Result, chosen => Answer(args, deferral, chosen == 0, null));
        }
        catch (Exception exception)
        {
            log.Error("A script dialog could not be shown", exception);
        }
        finally
        {
            if (!deferred)
            {
                Com.Release(args);
            }
        }
    }

    /// <summary>Takes down every dialog still open (UI thread): the window is closing, and its page with it.</summary>
    public void DismissAll()
    {
        foreach (var dismiss in _open.ToArray())
        {
            dismiss();
        }
    }

    private void Track<T>(Action dismiss, Task<T> answered, Action<T> answer)
    {
        _open.Add(dismiss);
        _ = answered.ContinueWith(
            done => ui.Post(
                () =>
                {
                    _open.Remove(dismiss);
                    answer(done.IsCompletedSuccessfully ? done.Result : default!);
                },
                "script dialog answered"),
            TaskScheduler.Default);
    }

    /// <summary>The page's answer (UI thread): accepted with the prompt's text, or left unaccepted, which is Cancel.</summary>
    private void Answer(ICoreWebView2ScriptDialogOpeningEventArgs args, ICoreWebView2Deferral deferral, bool accepted, string? text)
    {
        try
        {
            if (accepted)
            {
                if (text is not null)
                {
                    args.PutResultText(text);
                }

                args.Accept();
            }

            deferral.Complete();
        }
        catch (Exception exception)
        {
            // The page went away while the dialog was open.
            log.Warn($"A script dialog's answer did not reach its page: {exception.Message}");
        }
        finally
        {
            Com.Release(deferral);
            Com.Release(args);
        }
    }

    /// <summary>A message within the dialog's limit; a page's longer one is cut, as the engine's own dialog does.</summary>
    private static string Shorten(string message) =>
        message.Length <= MessageRequest.MaxTextLength ? message : string.Concat(message.AsSpan(0, MessageRequest.MaxTextLength - 1), "…");

    private void Report(Exception exception) => log.Error("A script dialog failed", exception);
}
