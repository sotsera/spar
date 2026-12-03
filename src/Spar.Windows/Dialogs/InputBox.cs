using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows;

/// <summary>
/// The browser's <c>prompt()</c> as a small native input box (decision "The menus and tray design, from the menus-tray
/// spike", item 7): a dialog built from an in-memory template (the message, an edit box with the default text
/// selected, OK and Cancel), owned by the window, on an STA thread of its own, so the window's UI thread never waits.
/// Enter is OK; Escape and the close button are Cancel. The host takes it down itself when the page goes away.
/// </summary>
internal sealed class InputBox
{
    private const int EditId = 100;

    /// <summary><c>IDOK</c> and <c>IDCANCEL</c>.</summary>
    private const int Ok = 1;

    private const int Cancel = 2;

    /// <summary>The box this thread shows: one per thread, since each box has a thread of its own.</summary>
    [ThreadStatic]
    private static InputBox? t_current;

    private readonly Lock _gate = new();
    private readonly TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _defaultText;
    private HWND _dialog;
    private bool _dismissed;
    private string? _text;

    private InputBox(string defaultText)
    {
        _defaultText = defaultText;
    }

    /// <summary>The text entered when OK was chosen; null for Cancel, or when the host took the box down.</summary>
    public Task<string?> Result => _result.Task;

    /// <summary>Shows the box over <paramref name="owner"/> and returns at once; any thread.</summary>
    public static InputBox Show(HWND owner, string appName, string message, string defaultText, Action<Exception> report)
    {
        var box = new InputBox(defaultText);
        var thread = new Thread(() => box.Run(owner, appName, message, report))
        {
            Name = "Spar input box",
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return box;
    }

    /// <summary>Takes the box down as Cancel; any thread.</summary>
    public void Dismiss()
    {
        lock (_gate)
        {
            _dismissed = true;
            if (!_dialog.IsNull)
            {
                PInvoke.PostMessage(_dialog, PInvoke.WM_COMMAND, new WPARAM(Cancel), default);
            }
        }
    }

    private unsafe void Run(HWND owner, string appName, string message, Action<Exception> report)
    {
        string? answer = null;
        try
        {
            t_current = this;
            var template = Template(appName, message);
            fixed (ushort* words = template)
            {
                var chosen = PInvoke.DialogBoxIndirectParam(default, (DLGTEMPLATE*)words, owner, &DialogProc, default);
                answer = chosen == Ok ? _text ?? "" : null;
            }
        }
        catch (Exception exception)
        {
            report(exception);
        }
        finally
        {
            t_current = null;
            bool dismissed;
            lock (_gate)
            {
                dismissed = _dismissed;
                _dialog = HWND.Null;
            }

            _result.TrySetResult(dismissed ? null : answer);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint DialogProc(HWND dialog, uint message, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            if (t_current is not { } box)
            {
                return 0;
            }

            switch (message)
            {
                case PInvoke.WM_INITDIALOG:
                    return box.Initialize(dialog) ? 1 : 0;
                case PInvoke.WM_COMMAND:
                    var id = (int)(wParam.Value & 0xFFFF);
                    if (id is Ok or Cancel)
                    {
                        if (id == Ok)
                        {
                            box._text = Text(PInvoke.GetDlgItem(dialog, EditId));
                        }

                        _ = PInvoke.EndDialog(dialog, id);
                        return 1;
                    }

                    return 0;
                default:
                    return 0;
            }
        }
        catch (Exception)
        {
            // Nothing may unwind into the dialog manager.
            return 0;
        }
    }

    /// <summary>The box exists: its default text, selected, with the focus in the edit box (FALSE keeps that focus).</summary>
    private bool Initialize(HWND dialog)
    {
        lock (_gate)
        {
            _dialog = dialog;
            if (_dismissed)
            {
                PInvoke.PostMessage(dialog, PInvoke.WM_COMMAND, new WPARAM(Cancel), default);
            }
        }

        var edit = PInvoke.GetDlgItem(dialog, EditId);
        _ = PInvoke.SetWindowText(edit, _defaultText);
        _ = PInvoke.SendMessage(edit, PInvoke.EM_SETSEL, new WPARAM(0), new LPARAM(-1));
        _ = PInvoke.SetFocus(edit);
        _ = PInvoke.SetForegroundWindow(dialog);
        return false;
    }

    private static unsafe string Text(HWND edit)
    {
        var length = PInvoke.GetWindowTextLength(edit);
        if (length <= 0)
        {
            return "";
        }

        var buffer = new char[length + 1];
        fixed (char* chars = buffer)
        {
            var read = PInvoke.GetWindowText(edit, chars, buffer.Length);
            return new string(chars, 0, read);
        }
    }

    /// <summary>
    /// The dialog's template, in dialog units with the message font (Segoe UI, 9 points): the message above, the edit
    /// box, then OK and Cancel at the right. A <c>DLGTEMPLATE</c> with its items, each aligned on a DWORD.
    /// </summary>
    private static ushort[] Template(string title, string message)
    {
        const uint dsSetFont = 0x40;
        const uint dsModalFrame = 0x80;
        const uint dsCenter = 0x0800;
        const uint wsPopup = 0x80000000;
        const uint wsCaption = 0x00C00000;
        const uint wsSysMenu = 0x00080000;
        const uint wsVisible = 0x10000000;
        const uint wsChild = 0x40000000;
        const uint wsTabStop = 0x00010000;
        const uint wsBorder = 0x00800000;
        const uint esAutoHScroll = 0x0080;
        const uint bsDefPushButton = 0x0001;
        const ushort button = 0x0080;
        const ushort editClass = 0x0081;
        const ushort staticClass = 0x0082;

        var words = new List<ushort>();
        Dword(words, dsSetFont | dsModalFrame | dsCenter | wsPopup | wsCaption | wsSysMenu);
        Dword(words, 0);
        words.Add(4);
        words.AddRange([0, 0, 260, 96]);
        words.Add(0);
        words.Add(0);
        Text(words, title);
        words.Add(9);
        Text(words, "Segoe UI");

        Item(words, wsChild | wsVisible, 8, 8, 244, 44, 0xFFFF, staticClass, message);
        Item(words, wsChild | wsVisible | wsTabStop | wsBorder | esAutoHScroll, 8, 56, 244, 14, EditId, editClass, "");
        Item(words, wsChild | wsVisible | wsTabStop | bsDefPushButton, 148, 76, 50, 14, Ok, button, "OK");
        Item(words, wsChild | wsVisible | wsTabStop, 202, 76, 50, 14, Cancel, button, "Cancel");
        return [.. words];
    }

    private static void Item(List<ushort> words, uint style, short x, short y, short width, short height, int id, ushort kind, string text)
    {
        if (words.Count % 2 == 1)
        {
            words.Add(0);
        }

        Dword(words, style);
        Dword(words, 0);
        words.AddRange([(ushort)x, (ushort)y, (ushort)width, (ushort)height, (ushort)id]);
        words.Add(0xFFFF);
        words.Add(kind);
        Text(words, text);
        words.Add(0);
    }

    private static void Dword(List<ushort> words, uint value)
    {
        words.Add((ushort)(value & 0xFFFF));
        words.Add((ushort)(value >> 16));
    }

    private static void Text(List<ushort> words, string text)
    {
        foreach (var character in text)
        {
            words.Add(character);
        }

        words.Add(0);
    }
}
