using Microsoft.Extensions.DependencyInjection;
using Spar.Printing;
using Spar.Runtime;

namespace Spar.Files;

/// <summary>
/// The page's <c>print</c> (<c>docs/app-model.md</c> 3.8; decision "M3f's decide-first questions", item 4), under the
/// host's contract <c>spar</c>:
/// <list type="bullet">
/// <item><c>printPage</c>, <c>{}</c>: the system's print dialog over the window, then the page printed; it answers
/// once the job is handed over or the dialog is closed, with <c>dismissed</c>, <c>noPrinter</c>,
/// <c>unavailable</c> or <c>failed</c>;</item>
/// <item><c>printToPdf</c>, <c>{"paper":"A4"|"letter","landscape","margins":"default"|"none","background","title",
/// "suggestedName"}</c>: the save dialog, then the page as a PDF written there safely; it answers with the file's grant,
/// or with the dialog's errors (<c>dismissed</c>, <c>accessDenied</c>, <c>unavailable</c>, <c>busy</c>) and the
/// print's (<c>failed</c>, and <c>accessDenied</c> when the target refused the write).</item>
/// </list>
/// </summary>
internal sealed partial class FileCommands
{
    public const string PrintPage = "printPage";
    public const string PrintToPdf = "printToPdf";

    /// <summary>The page's <c>window.print()</c> (the host-injected script's <c>print</c> message, WebKit's signal).</summary>
    public void PrintFromPage() => dispatcher.Services.GetRequiredService<PrintService>().FromPage(window);

    private async Task<SparOutcome> PrintAsync(string command, FileRequest request, long callId, CancellationToken cancellationToken)
    {
        var printing = dispatcher.Services.GetRequiredService<PrintService>();
        if (command == PrintPage)
        {
            var printed = await printing.ShowAsync(window, cancellationToken);
            return printed.IsSuccess ? SparOutcome.FromValue(ReadOnlyMemory<byte>.Empty) : PrintErrorOutcome(printed.Error, target: null);
        }

        var options = PdfOptionsOf(request);
        await using var scope = dispatcher.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<SparCall>().Start(callId, Bridge.HostCommands.Contract, command, SparCaller.Page, cancellationToken, window);
        var dialogs = scope.ServiceProvider.GetRequiredService<IFileDialogs>();
        var saveOptions = new SaveFileOptions
        {
            Title = request.String("title"),
            Filters = [new FileFilter("PDF document", "*.pdf")],
            SuggestedName = request.String("suggestedName") ?? "document.pdf",
        };

        var saved = await dialogs.SaveAsync(saveOptions, cancellationToken);
        if (!saved.TryGetValue(out var target))
        {
            return DialogError(saved.Error);
        }

        var written = await printing.WritePdfAsync(window, options, target.WriteAsync, cancellationToken);
        return written.IsSuccess ? Value(writer => SparGrants.Write(writer, target)) : PrintErrorOutcome(written.Error, target);
    }

    /// <summary>The options the page sent, each optional; a value of another shape is refused.</summary>
    private static PdfOptions PdfOptionsOf(FileRequest request) => new()
    {
        Paper = request.String("paper") switch
        {
            null or "A4" => Paper.A4,
            "letter" => Paper.Letter,
            var other => throw new FormatException($"'paper' is \"A4\" or \"letter\", not \"{other}\"."),
        },
        Landscape = request.Boolean("landscape") ?? false,
        Margins = request.String("margins") switch
        {
            null or "default" => PdfMargins.Default,
            "none" => PdfMargins.None,
            var other => throw new FormatException($"'margins' is \"default\" or \"none\", not \"{other}\"."),
        },
        Background = request.Boolean("background") ?? true,
    };

    /// <summary>A print error as the page's declared errors; a refused write names the file the user chose.</summary>
    private static SparOutcome PrintErrorOutcome(PrintError error, FileGrant? target) => SparOutcome.FromError(FileRequest.Json(writer =>
    {
        writer.WriteStartObject();
        switch (error)
        {
            case PrintError.Dismissed:
                writer.WriteString("code", "dismissed");
                break;
            case PrintError.NoPrinter:
                writer.WriteString("code", "noPrinter");
                break;
            case PrintError.Unavailable unavailable:
                writer.WriteString("code", "unavailable");
                writer.WriteString("reason", unavailable.Reason);
                break;
            case PrintError.Failed failed:
                writer.WriteString("code", "failed");
                writer.WriteString("reason", failed.Reason);
                break;
            case PrintError.WriteFailed { Error: FileAccessError.AccessDenied or FileAccessError.ReadOnlyGrant }:
                writer.WriteString("code", "accessDenied");
                writer.WriteString("path", target?.Name ?? "");
                break;
            case PrintError.WriteFailed writeFailed:
                writer.WriteString("code", "failed");
                writer.WriteString("reason", "the PDF could not be written: " + WriteReason(writeFailed.Error));
                break;
        }

        writer.WriteEndObject();
    }));

    private static string WriteReason(FileAccessError error) => error switch
    {
        FileAccessError.Failed failed => failed.Reason,
        FileAccessError.InUse => "another program holds the file",
        FileAccessError.GrantExpired => "the window closed",
        _ => error.GetType().Name,
    };
}
