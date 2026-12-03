using System.Text;
using Spar.Printing;

namespace Spar.Testing;

/// <summary>
/// Printing under the test host (<c>app.Printing</c>): no print dialog shows and no printer is used. Each dialog a window
/// asks for (the page's <c>print.show()</c> or <c>window.print()</c>) is recorded in <see cref="Dialogs"/> and answered
/// with <see cref="DialogAnswer"/>, printed until a test sets an error. A window of the test's own (the Window surface)
/// writes real PDFs with its engine; without one, a PDF is a small stand-in file, recorded in <see cref="Pdfs"/>.
/// </summary>
public sealed class SparTestPrinting : IPrintRecorder
{
    /// <summary>The stand-in PDF's text: a header and an end, enough for a reader to tell it is one.</summary>
    public const string StandIn = "%PDF-1.7\n% Spar test host: a stand-in for the page's PDF\n%%EOF\n";

    private readonly Lock _gate = new();
    private readonly List<string> _dialogs = [];
    private readonly List<(string WindowId, PdfOptions Options)> _pdfs = [];

    internal SparTestPrinting()
    {
    }

    /// <summary>How the next print dialogs end: null (the default) prints, or an error such as <c>new PrintError.Dismissed()</c>.</summary>
    public PrintError? DialogAnswer { get; set; }

    /// <summary>The id of the window of each print dialog asked for, in order.</summary>
    public IReadOnlyList<string> Dialogs
    {
        get
        {
            lock (_gate)
            {
                return [.. _dialogs];
            }
        }
    }

    /// <summary>Each stand-in PDF written for a window without an engine: its window and options, in order.</summary>
    public IReadOnlyList<(string WindowId, PdfOptions Options)> Pdfs
    {
        get
        {
            lock (_gate)
            {
                return [.. _pdfs];
            }
        }
    }

    Result<PrintError> IPrintRecorder.Printed(string windowId)
    {
        lock (_gate)
        {
            _dialogs.Add(windowId);
        }

        return DialogAnswer is { } error ? error : Result.Success;
    }

    Result<PrintError> IPrintRecorder.WrotePdf(string windowId, PdfOptions options, string path)
    {
        File.WriteAllText(path, StandIn, Encoding.ASCII);
        lock (_gate)
        {
            _pdfs.Add((windowId, options));
        }

        return Result.Success;
    }
}
