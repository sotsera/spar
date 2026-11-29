using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// The browser's <c>alert</c>, <c>confirm</c> and <c>prompt</c> as the OS's own dialogs (<c>docs/app-model.md</c> 6.5;
/// decision "The menus and tray design, from the menus-tray spike", item 7): <c>script-dialog</c> keeps the dialog
/// (<c>webkit_script_dialog_ref</c>), shows a <c>GtkAlertDialog</c> with the app's name as its message and the page's
/// as its detail, or a <see cref="PromptWindow"/>, and closes the dialog with the answer once given, so the page's script
/// waits and the loop never does. <c>beforeunload</c> never asks: it is confirmed at once, since closing goes through
/// the app's two-stage close. Only an app's own windows have these; a test window's page answers its dialogs itself.
/// </summary>
internal sealed class ScriptDialogs(MainLoop ui, Func<nint> parent, WindowDialogs owner, string appName, HostLog log)
{
    private readonly List<PromptWindow> _prompts = [];

    /// <summary><c>script-dialog</c> (loop thread): TRUE, since every dialog is answered here.</summary>
    public void OnScriptDialog(nint dialog)
    {
        var type = Gtk.webkit_script_dialog_get_dialog_type(dialog);
        if (type == 3)
        {
            Gtk.webkit_script_dialog_confirm_set_confirmed(dialog, 1);
            return;
        }

        var message = Marshal.PtrToStringUTF8(Gtk.webkit_script_dialog_get_message(dialog)) ?? "";
        _ = Gtk.webkit_script_dialog_ref(dialog);
        if (type == 2)
        {
            var defaultText = Marshal.PtrToStringUTF8(Gtk.webkit_script_dialog_prompt_get_default_text(dialog)) ?? "";
            var prompt = PromptWindow.Show(parent(), appName, message, defaultText);
            _prompts.Add(prompt);
            _ = AnswerAsync(dialog, prompt.Answer.ContinueWith(answer => answer.Result is { } text ? (true, text) : (false, (string?)null), TaskScheduler.Default), prompt);
            return;
        }

        var confirm = type == 1;
        var buttons = confirm ? new[] { Text("_Cancel"), Text("_OK") } : [Text("_OK")];
        var shown = AlertDialog.Show(parent(), owner, appName, message, buttons, cancelButton: 0, defaultButton: buttons.Length - 1);
        _ = AnswerAsync(dialog, shown.Answer.ContinueWith(answer => (!confirm || answer.Result == 1, (string?)null), TaskScheduler.Default), null);
    }

    /// <summary>Takes down every prompt still open (loop thread); the alert dialogs go with the window's own dialogs.</summary>
    public void DismissAll()
    {
        foreach (var prompt in _prompts.ToArray())
        {
            prompt.Dismiss();
        }
    }

    /// <summary>Closes the kept dialog with the answer, on the loop.</summary>
    private async Task AnswerAsync(nint dialog, Task<(bool Accepted, string? Text)> answered, PromptWindow? prompt)
    {
        (bool Accepted, string? Text) answer = (false, null);
        try
        {
            answer = await answered;
        }
        catch (Exception exception)
        {
            log.Error("A script dialog failed", exception);
        }

        ui.Post(
            () =>
            {
                if (prompt is not null)
                {
                    _prompts.Remove(prompt);
                }

                if (answer.Text is { } text)
                {
                    Gtk.webkit_script_dialog_prompt_set_text(dialog, text);
                }
                else if (Gtk.webkit_script_dialog_get_dialog_type(dialog) == 1)
                {
                    Gtk.webkit_script_dialog_confirm_set_confirmed(dialog, answer.Accepted ? 1 : 0);
                }

                Gtk.webkit_script_dialog_close(dialog);
                Gtk.webkit_script_dialog_unref(dialog);
            },
            "script dialog answered");
    }

    /// <summary>A button label from GTK's own translations, as its dialogs show it.</summary>
    private static string Text(string mnemonic)
    {
        var translated = Marshal.PtrToStringUTF8(Gtk.g_dgettext("gtk40", mnemonic)) ?? mnemonic;

        // GtkAlertDialog's buttons show the label as it is, so the access key's underscore is taken out.
        return translated.Replace("_", "", StringComparison.Ordinal);
    }
}
