using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Spar.Bridge;
using Spar.Files;
using Spar.Printing;
using Spar.Tests.Files;

namespace Spar.Tests.Printing;

/// <summary>
/// M3f's printing (decisions "M3f's decide-first questions", items 3 and 4, and "M3f: the system-services spike's
/// proposals", items 8 to 11), through a window whose printer is a fake: the page's <c>printPage</c> and its errors; its
/// <c>printToPdf</c> with the save dialog, the options read, the PDF made in the cache and copied into the chosen file;
/// <c>window.print()</c>'s message; C#'s <see cref="IPrinting"/> into a folder grant; and, on Windows, the print
/// dialog's layout and its choice's conversions.
/// </summary>
public sealed class PrintingTests : IDisposable
{
    private readonly string _root = Path.Combine(TestFolders.Artifacts(), "test-host", "printing", Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task The_page_prints_through_its_windows_printer_and_hears_each_error()
    {
        var printer = new FakePrinter();
        await using var bridge = await TestBridge.OpenAsync(window: new HostWindow(TimeProvider.System, null) { Printer = printer });

        bridge.Session.Receive(TestBridge.Call(1, "spar", "printPage", "{}"));
        var printed = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);
        printer.Next = new PrintError.Dismissed();
        bridge.Session.Receive(TestBridge.Call(2, "spar", "printPage", "{}"));
        var dismissed = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);
        printer.Next = new PrintError.Unavailable("the printer is off");
        bridge.Session.Receive(TestBridge.Call(3, "spar", "printPage", "{}"));
        var unavailable = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.True(printed.Ok);
        Assert.Equal(("dismissed", null), Error(dismissed));
        Assert.Equal(("unavailable", "the printer is off"), Error(unavailable));
        Assert.Equal(3, printer.Dialogs);
    }

    [Fact]
    public async Task A_window_that_cannot_print_answers_unavailable()
    {
        await using var bridge = await TestBridge.OpenAsync(window: new HostWindow(TimeProvider.System, null));

        bridge.Session.Receive(TestBridge.Call(1, "spar", "printPage", "{}"));
        var answer = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Equal("unavailable", Error(answer).Code);
    }

    [Fact]
    public async Task A_PDF_goes_through_the_save_dialog_into_the_chosen_file_with_the_pages_options()
    {
        using var folder = new TestFolder();
        var target = Path.Combine(folder.Path, "report.pdf");
        var dialogs = new QueuedDialogs().Choose(target);
        var printer = new FakePrinter();
        await using var bridge = await TestBridge.OpenAsync(window: new HostWindow(TimeProvider.System, dialogs) { Printer = printer });

        var request = """{"paper":"letter","landscape":true,"margins":"none","background":false,"title":"Save as PDF","suggestedName":"report.pdf"}""";
        bridge.Session.Receive(TestBridge.Call(1, "spar", "printToPdf", request));
        var saved = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.True(saved.Ok, Encoding.UTF8.GetString(saved.Payload.Span));
        using (var grant = JsonDocument.Parse(saved.Payload))
        {
            Assert.Equal("report.pdf", grant.RootElement.GetProperty("name").GetString());
        }

        Assert.Equal(FakePrinter.Pdf, File.ReadAllText(target));
        Assert.Equal(new PdfOptions { Paper = Paper.Letter, Landscape = true, Margins = PdfMargins.None, Background = false }, printer.Options);
        var asked = Assert.Single(dialogs.Asked);
        Assert.Equal((FileDialogKind.Save, "Save as PDF", "report.pdf"), (asked.Kind, asked.Title, asked.SuggestedName));
        Assert.Equal(new FileFilter("PDF document", "*.pdf"), Assert.Single(asked.Filters));

        // The PDF was made in the cache and is gone from there.
        Assert.False(File.Exists(printer.Path));
    }

    [Fact]
    public async Task A_PDF_with_a_dismissed_dialog_prints_nothing_and_a_wrong_option_is_refused()
    {
        var dialogs = new QueuedDialogs().Answer(new FileDialogError.Dismissed());
        var printer = new FakePrinter();
        await using var bridge = await TestBridge.OpenAsync(window: new HostWindow(TimeProvider.System, dialogs) { Printer = printer });

        bridge.Session.Receive(TestBridge.Call(1, "spar", "printToPdf", "{}"));
        var dismissed = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);
        bridge.Session.Receive(TestBridge.Call(2, "spar", "printToPdf", """{"paper":"A3"}"""));
        var refused = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Equal("dismissed", Error(dismissed).Code);
        Assert.Equal(BridgeMessageType.Failure, refused.Type);
        Assert.Null(printer.Options);
    }

    [Fact]
    public async Task The_pages_window_print_shows_the_dialog_and_its_outcome_goes_to_the_log()
    {
        var printer = new FakePrinter { Next = new PrintError.Dismissed() };
        await using var bridge = await TestBridge.OpenAsync(window: new HostWindow(TimeProvider.System, null) { Printer = printer });

        bridge.Session.Receive("{\"type\":\"print\"}\t");

        await printer.Shown.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Equal(1, printer.Dialogs);
    }

    [Fact]
    public async Task CSharp_writes_a_PDF_into_a_folder_grant_and_refuses_a_read_only_one()
    {
        using var folder = new TestFolder();
        var table = new GrantTable(TimeProvider.System);
        var writable = table.AddFolder(folder.Path, FolderAccess.ReadWrite, null)!;
        var readOnly = table.AddFolder(folder.Path, FolderAccess.Read, null)!;
        var printer = new FakePrinter();
        var window = new HostWindow(TimeProvider.System, null) { Printer = printer };
        var printing = new WindowPrinting(() => window, () => Service());

        var saved = await printing.ToPdfAsync(new PdfOptions(), writable, "out.pdf", Token);
        var refused = await printing.ToPdfAsync(new PdfOptions(), readOnly, "other.pdf", Token);
        printer.Next = new PrintError.Failed("the engine stopped");
        var failed = await printing.ToPdfAsync(new PdfOptions(), writable, "third.pdf", Token);

        Assert.True(saved.TryGetValue(out var grant));
        Assert.Equal(("out.pdf", true), (grant.Name, grant.CanWrite));
        Assert.Equal(FakePrinter.Pdf, File.ReadAllText(Path.Combine(folder.Path, "out.pdf")));
        Assert.IsType<FileAccessError.ReadOnlyGrant>(Assert.IsType<PrintError.WriteFailed>(refused.Error).Error);
        Assert.False(File.Exists(Path.Combine(folder.Path, "other.pdf")));
        Assert.Equal("the engine stopped", Assert.IsType<PrintError.Failed>(failed.Error).Reason);
        Assert.False(File.Exists(Path.Combine(folder.Path, "third.pdf")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void The_print_dialogs_layout_and_its_choice_convert_as_WebView2_takes_them()
    {
        // PRINTDLGEXW on 64-bit Windows, as commdlg.h lays it out.
        Assert.Equal(136, Marshal.SizeOf<Windows.Interop.PrintDialog.Dialog>());
        Windows.Interop.PrintDialog.PageRange[] ranges = [new() { From = 1, To = 3 }, new() { From = 5, To = 5 }];

        Assert.Equal("1-3,5", Windows.Printing.WindowsPrintDialog.Ranges(ranges));
        Assert.Equal([1, 2, 3, 0], new short[] { 1, 2, 3, 0 }.Select(Windows.Printing.WindowsPrintDialog.DuplexOf));
    }

    private static (string? Code, string? Reason) Error(BridgeMessage answer)
    {
        Assert.False(answer.Ok ?? true);
        using var error = JsonDocument.Parse(answer.Payload);
        var reason = error.RootElement.TryGetProperty("reason", out var text) ? text.GetString() : null;
        return (error.RootElement.GetProperty("code").GetString(), reason);
    }

    private PrintService Service() => new(SparFolders.ForTest(_root), recorder: null, NullLogger<PrintService>.Instance);

    /// <summary>A window's printer that answers as the test says and writes a short text as its PDF.</summary>
    private sealed class FakePrinter : INativePrinter
    {
        public const string Pdf = "%PDF-1.7 made by the fake printer";

        public PrintError? Next { get; set; }

        public int Dialogs { get; private set; }

        public PdfOptions? Options { get; private set; }

        public string? Path { get; private set; }

        public TaskCompletionSource Shown { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Result<PrintError>> PrintAsync(CancellationToken cancellationToken)
        {
            Dialogs++;
            Shown.TrySetResult();
            return Task.FromResult<Result<PrintError>>(Next is { } error ? error : Result.Success);
        }

        public async Task<Result<PrintError>> PrintToPdfAsync(PdfOptions options, string path, CancellationToken cancellationToken)
        {
            Options = options;
            Path = path;
            if (Next is { } error)
            {
                return error;
            }

            await File.WriteAllTextAsync(path, Pdf, cancellationToken);
            return Result.Success;
        }
    }
}
