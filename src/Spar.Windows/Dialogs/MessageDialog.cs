using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Spar.Dialogs;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows;

/// <summary>
/// A message for the page or the app's C# (<c>dialogs.message</c>, <c>IDialogs</c>) and the browser's <c>alert</c> and
/// <c>confirm</c>: a task dialog owned by the window, on an STA thread of its own, so the window's UI thread never
/// waits and keeps pumping (the owner is disabled through messages to it). The window's title is the app's name; the
/// message's title is the main instruction and its text the content. Escape and the close button choose the cancel
/// button, or dismiss the dialog when it has none; the host takes it down itself when the call is cancelled or the
/// window closes.
/// </summary>
internal sealed class MessageDialog
{
    /// <summary><c>TDM_CLICK_BUTTON</c> (<c>WM_USER + 102</c>).</summary>
    private const uint ClickButton = 0x0400 + 102;

    /// <summary><c>IDOK</c>: the OS's own OK button.</summary>
    private const int OsOk = 1;

    /// <summary><c>IDCANCEL</c>: what Escape, the close button and <see cref="Dismiss"/> press.</summary>
    private const int Cancel = 2;

    /// <summary>The first button's id; a button's is its index plus this.</summary>
    private const int FirstButton = 100;

    private readonly Lock _gate = new();
    private readonly TaskCompletionSource<int?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly MessageRequest _request;
    private readonly bool _osButtons;
    private HWND _dialog;
    private bool _dismissed;

    private MessageDialog(MessageRequest request, bool osButtons)
    {
        _request = request;
        _osButtons = osButtons;
    }

    /// <summary>The index of the button chosen, or null when the dialog was dismissed.</summary>
    public Task<int?> Result => _result.Task;

    /// <summary>
    /// Shows the dialog over <paramref name="owner"/> and returns at once; any thread. With <paramref name="osButtons"/>
    /// the request's one or two buttons are Windows' own OK and Cancel, in the user's language (the browser's
    /// <c>alert</c> and <c>confirm</c>): OK answers 0, Cancel the cancel button.
    /// </summary>
    public static MessageDialog Show(HWND owner, string appName, MessageRequest request, Action<Exception> report, bool osButtons = false)
    {
        var dialog = new MessageDialog(request, osButtons);
        var thread = new Thread(() => dialog.Run(owner, appName, report))
        {
            Name = "Spar message",
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return dialog;
    }

    /// <summary>Takes the dialog down; its result is null unless the user answered first. Any thread.</summary>
    public void Dismiss()
    {
        lock (_gate)
        {
            _dismissed = true;
            if (!_dialog.IsNull)
            {
                PInvoke.PostMessage(_dialog, ClickButton, new WPARAM(Cancel), default);
            }
        }
    }

    private void Run(HWND owner, string appName, Action<Exception> report)
    {
        int? chosen = null;
        try
        {
            chosen = Answer(ShowDialog(owner, appName));
        }
        catch (EntryPointNotFoundException)
        {
            // Without Common Controls 6 the message box stands in, with its one OK: the default button.
            var text = string.IsNullOrEmpty(_request.Title) ? _request.Text : $"{_request.Title}\n\n{_request.Text}";
            _ = PInvoke.MessageBox(owner, text, appName, MESSAGEBOX_STYLE.MB_OK | Icon(_request.Kind));
            chosen = _request.DefaultButton;
        }
        catch (Exception exception)
        {
            report(exception);
        }
        finally
        {
            bool dismissed;
            lock (_gate)
            {
                dismissed = _dismissed;
                _dialog = HWND.Null;
            }

            _result.TrySetResult(dismissed ? null : chosen);
        }
    }

    /// <summary>The button pressed as the request's index: the cancel button for Escape, or null without one.</summary>
    private int? Answer(int pressed)
    {
        if (pressed == Cancel)
        {
            return _request.CancelButton >= 0 ? _request.CancelButton : null;
        }

        if (_osButtons)
        {
            return pressed == OsOk ? 0 : null;
        }

        var index = pressed - FirstButton;
        return index >= 0 && index < _request.Buttons.Count ? index : null;
    }

    private unsafe int ShowDialog(HWND owner, string appName)
    {
        var count = _request.Buttons.Count;
        var labels = new GCHandle[count];
        var self = GCHandle.Alloc(this);
        try
        {
            var buttons = stackalloc TASKDIALOG_BUTTON[count];
            for (var index = 0; index < count; index++)
            {
                labels[index] = GCHandle.Alloc(_request.Buttons[index], GCHandleType.Pinned);
                buttons[index] = new TASKDIALOG_BUTTON
                {
                    nButtonID = FirstButton + index,
                    pszButtonText = (char*)labels[index].AddrOfPinnedObject(),
                };
            }

            fixed (char* titleText = appName)
            fixed (char* instructionText = _request.Title)
            fixed (char* contentText = _request.Text)
            {
                var config = new TASKDIALOGCONFIG
                {
                    cbSize = (uint)sizeof(TASKDIALOGCONFIG),
                    hwndParent = owner,
                    dwFlags = TASKDIALOG_FLAGS.TDF_ALLOW_DIALOG_CANCELLATION
                        | (owner.IsNull ? 0 : TASKDIALOG_FLAGS.TDF_POSITION_RELATIVE_TO_WINDOW),
                    pszWindowTitle = titleText,
                    pszMainInstruction = _request.Title.Length == 0 ? null : instructionText,
                    pszContent = _request.Text.Length == 0 ? null : contentText,
                    cButtons = _osButtons ? 0 : (uint)count,
                    pButtons = _osButtons ? null : buttons,
                    dwCommonButtons = CommonButtons(),
                    nDefaultButton = _osButtons ? OsOk : FirstButton + _request.DefaultButton,
                    pfCallback = &Callback,
                    lpCallbackData = GCHandle.ToIntPtr(self),
                };
                config.Anonymous1.pszMainIcon = _request.Kind switch
                {
                    MessageKind.Warning => PInvoke.TD_WARNING_ICON,
                    MessageKind.Error => PInvoke.TD_ERROR_ICON,
                    _ => PInvoke.TD_INFORMATION_ICON,
                };

                var result = PInvoke.TaskDialogIndirect(config, out var pressed, out _, out _);
                return result.Succeeded ? pressed : Cancel;
            }
        }
        finally
        {
            self.Free();
            foreach (var label in labels)
            {
                if (label.IsAllocated)
                {
                    label.Free();
                }
            }
        }
    }

    private TASKDIALOG_COMMON_BUTTON_FLAGS CommonButtons()
    {
        if (!_osButtons)
        {
            return 0;
        }

        var ok = TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_OK_BUTTON;
        return _request.Buttons.Count == 1 ? ok : ok | TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_CANCEL_BUTTON;
    }

    private static MESSAGEBOX_STYLE Icon(MessageKind kind) => kind switch
    {
        MessageKind.Warning => MESSAGEBOX_STYLE.MB_ICONWARNING,
        MessageKind.Error => MESSAGEBOX_STYLE.MB_ICONERROR,
        _ => MESSAGEBOX_STYLE.MB_ICONINFORMATION,
    };

    /// <summary>On the dialog's thread: it now exists, so a dismissal asked for meanwhile takes it down at once.</summary>
    private void Created(HWND dialog)
    {
        lock (_gate)
        {
            _dialog = dialog;
            if (_dismissed)
            {
                PInvoke.PostMessage(dialog, ClickButton, new WPARAM(Cancel), default);
            }
        }
    }

    private void Destroyed()
    {
        lock (_gate)
        {
            _dialog = HWND.Null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static HRESULT Callback(HWND window, uint notification, WPARAM wParam, LPARAM lParam, nint data)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is not MessageDialog dialog)
            {
                return HRESULT.S_OK;
            }

            if (notification == (uint)TASKDIALOG_NOTIFICATIONS.TDN_CREATED)
            {
                dialog.Created(window);
            }
            else if (notification == (uint)TASKDIALOG_NOTIFICATIONS.TDN_DESTROYED)
            {
                dialog.Destroyed();
            }
        }
        catch (Exception)
        {
            // Nothing may unwind into the dialog.
        }

        return HRESULT.S_OK;
    }
}
