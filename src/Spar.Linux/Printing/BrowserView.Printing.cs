using System.Globalization;
using System.Runtime.InteropServices;
using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// The view's printing (decision "M3f: the system-services spike's proposals", items 9 and 11), on the loop thread:
/// GTK's asynchronous <c>GtkPrintDialog</c>, which goes through the print portal and runs no nested main loop, then
/// WebKit's print operation with the choice; and the page as a PDF through GTK's "Print to File" printer, with no dialog.
/// The view's <c>print</c> signal (the page's <c>window.print()</c>) is taken: WebKit opens no dialog of its own, and
/// the window prints as <c>print.show()</c> does.
/// </summary>
internal sealed partial class BrowserView
{
    private nuint _printHandler;

    /// <summary>The page called <c>window.print()</c> (loop thread).</summary>
    public event Action? PrintRequested;

    /// <summary>
    /// Shows the print dialog over <paramref name="window"/> and prints the page as chosen (loop thread); completes on
    /// the loop once WebKit finished or failed.
    /// </summary>
    public unsafe Task<Result<PrintError>> PrintAsync(nint window)
    {
        if (_view == 0 || _ending)
        {
            return Task.FromResult<Result<PrintError>>(new PrintError.Unavailable("the window's page is not loaded"));
        }

        var job = new PrintJob(this);
        var dialog = Gtk.gtk_print_dialog_new();
        Gtk.gtk_print_dialog_set_modal(dialog, 1);
        Gtk.gtk_print_dialog_setup(dialog, window, 0, &OnSetupDone, GCHandle.ToIntPtr(GCHandle.Alloc(job)));
        return job.Answer.Task;
    }

    /// <summary>Writes the page as a PDF to <paramref name="path"/> through "Print to File" (loop thread).</summary>
    public Task<Result<PrintError>> PrintToPdfAsync(PdfOptions options, string path)
    {
        if (_view == 0 || _ending)
        {
            return Task.FromResult<Result<PrintError>>(new PrintError.Unavailable("the window's page is not loaded"));
        }

        var settings = Gtk.gtk_print_settings_new();
        Gtk.gtk_print_settings_set(settings, "printer", "Print to File");
        Gtk.gtk_print_settings_set(settings, "output-file-format", "pdf");
        Gtk.gtk_print_settings_set(settings, "output-uri", new Uri(path).AbsoluteUri);

        var page = Gtk.gtk_page_setup_new();
        var paper = Gtk.gtk_paper_size_new(options.Paper == Paper.Letter ? "na_letter" : "iso_a4");
        Gtk.gtk_page_setup_set_paper_size_and_default_margins(page, paper);
        Gtk.gtk_paper_size_free(paper);
        Gtk.gtk_page_setup_set_orientation(page, options.Landscape ? Gtk.Landscape : 0);
        if (options.Margins == PdfMargins.None)
        {
            Gtk.gtk_page_setup_set_top_margin(page, 0, Gtk.UnitMillimetres);
            Gtk.gtk_page_setup_set_bottom_margin(page, 0, Gtk.UnitMillimetres);
            Gtk.gtk_page_setup_set_left_margin(page, 0, Gtk.UnitMillimetres);
            Gtk.gtk_page_setup_set_right_margin(page, 0, Gtk.UnitMillimetres);
        }

        // The backgrounds are the view's setting: set for this print, and put back once it finished.
        var viewSettings = WebKit.webkit_web_view_get_settings(_view);
        var job = new PrintJob(this) { Backgrounds = WebKit.webkit_settings_get_print_backgrounds(viewSettings) };
        WebKit.webkit_settings_set_print_backgrounds(viewSettings, options.Background ? 1 : 0);
        try
        {
            Start(job, settings, page);
        }
        finally
        {
            GLib.g_object_unref(settings);
            GLib.g_object_unref(page);
        }

        return job.Answer.Task;
    }

    /// <summary>Takes the view's <c>print</c> signal (at the view's creation, loop thread).</summary>
    private unsafe void TakePrintSignal(nint self) =>
        _printHandler = Connect(_view, "print", (delegate* unmanaged<nint, nint, nint, int>)&OnPrint, self);

    private void ReleasePrintSignal()
    {
        if (_printHandler != 0)
        {
            GLib.g_signal_handler_disconnect(_view, _printHandler);
            _printHandler = 0;
        }
    }

    /// <summary>A print operation of the view with these settings (loop thread); its signals complete the job.</summary>
    private unsafe void Start(PrintJob job, nint settings, nint page)
    {
        var operation = WebKit.webkit_print_operation_new(_view);
        WebKit.webkit_print_operation_set_print_settings(operation, settings);
        WebKit.webkit_print_operation_set_page_setup(operation, page);
        var data = GCHandle.ToIntPtr(GCHandle.Alloc(job));
        job.Operation = operation;
        job.FailedHandler = Connect(operation, "failed", (delegate* unmanaged<nint, nint, nint, void>)&OnPrintFailed, data);
        job.FinishedHandler = Connect(operation, "finished", (delegate* unmanaged<nint, nint, void>)&OnPrintFinished, data);
        WebKit.webkit_print_operation_print(operation);
    }

    /// <summary><c>print</c>: the page's <c>window.print()</c>. Taken (TRUE), so WebKit shows no dialog of its own.</summary>
    [UnmanagedCallersOnly]
    private static int OnPrint(nint view, nint operation, nint data)
    {
        // TRUE whatever happens here: a view whose window is gone shows no dialog either.
        _ = Answer(data, "print", browser =>
        {
            browser.PrintRequested?.Invoke();
            return true;
        }, refuse: null);
        return 1;
    }

    /// <summary>The print dialog's answer: the choice printed, or why not. The dialog is released here.</summary>
    [UnmanagedCallersOnly]
    private static unsafe void OnSetupDone(nint dialog, nint result, nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var job = (PrintJob)handle.Target!;
        handle.Free();
        try
        {
            nint error = 0;
            var setup = Gtk.gtk_print_dialog_setup_finish(dialog, result, &error);
            if (setup == 0)
            {
                job.Answer.TrySetResult(SetupFailure(error));
                return;
            }

            try
            {
                if (job.View._view == 0 || job.View._ending)
                {
                    job.Answer.TrySetResult(new PrintError.Unavailable("the window closed"));
                    return;
                }

                job.View.Start(job, Gtk.gtk_print_setup_get_print_settings(setup), Gtk.gtk_print_setup_get_page_setup(setup));
            }
            finally
            {
                Gtk.gtk_print_setup_unref(setup);
            }
        }
        catch (Exception exception)
        {
            job.Answer.TrySetResult(new PrintError.Failed(exception.Message));
        }
        finally
        {
            GLib.g_object_unref(dialog);
        }
    }

    /// <summary><c>failed</c>: WebKit then sends <c>finished</c>, which releases the operation.</summary>
    [UnmanagedCallersOnly]
    private static void OnPrintFailed(nint operation, nint error, nint data)
    {
        var job = (PrintJob)GCHandle.FromIntPtr(data).Target!;
        job.Answer.TrySetResult(new PrintError.Failed(error == 0 ? "the print failed" : GLib.ErrorMessage(error)));
    }

    [UnmanagedCallersOnly]
    private static void OnPrintFinished(nint operation, nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var job = (PrintJob)handle.Target!;
        handle.Free();
        GLib.g_signal_handler_disconnect(operation, job.FailedHandler);
        GLib.g_signal_handler_disconnect(operation, job.FinishedHandler);
        if (job.Backgrounds is { } backgrounds && job.View._view != 0)
        {
            WebKit.webkit_settings_set_print_backgrounds(WebKit.webkit_web_view_get_settings(job.View._view), backgrounds);
        }

        job.View._log.Step(string.Create(CultureInfo.InvariantCulture, $"print operation finished: {(job.Answer.Task.IsCompleted ? "failed" : "done")}"));
        job.Answer.TrySetResult(Result.Success);
        GLib.g_object_unref(operation);
    }

    /// <summary>A dialog that gave no choice: dismissed or cancelled is a dismissal, anything else is why it failed.</summary>
    private static PrintError SetupFailure(nint error)
    {
        if (error == 0)
        {
            return new PrintError.Dismissed();
        }

        var domain = (uint)Marshal.ReadInt32(error);
        var code = Marshal.ReadInt32(error, 4);
        var message = GLib.ErrorMessage(error);
        GLib.g_error_free(error);
        var dismissed = domain == Gtk.gtk_dialog_error_quark() && code is Gtk.DialogErrorCancelled or Gtk.DialogErrorDismissed;
        return dismissed ? new PrintError.Dismissed() : new PrintError.Failed($"the print dialog failed: {message}");
    }

    /// <summary>One print: its view, its answer, and, while WebKit prints, the operation and its handlers.</summary>
    private sealed class PrintJob(BrowserView view)
    {
        public BrowserView View { get; } = view;

        public TaskCompletionSource<Result<PrintError>> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The view's print backgrounds setting before a PDF changed it; null for a print from the dialog.</summary>
        public int? Backgrounds { get; init; }

        public nint Operation { get; set; }

        public nuint FailedHandler { get; set; }

        public nuint FinishedHandler { get; set; }
    }
}
