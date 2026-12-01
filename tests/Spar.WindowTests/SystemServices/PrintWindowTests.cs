using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// Printing in the app's real window, on both hosts (decision "M3f's decide-first questions", items 3, 4 and 11): the
/// page's <c>print.show()</c> and its <c>window.print()</c> reach the print dialog, which the test host answers
/// (<c>app.Printing</c>), so none shows and no printer is used; the page's <c>print.toPdf()</c> through the save dialog,
/// and C#'s <c>IPrinting</c> into a folder the page granted, write real PDFs with the window's engine, A4 portrait and
/// Letter landscape.
/// </summary>
[Trait("Surface", "Window")]
public sealed partial class PrintWindowTests : IDisposable
{
    private readonly string _folder = Path.Combine(Results.Artifacts, "window-tests", "printing", Guid.NewGuid().ToString("N")[..12]);

    public PrintWindowTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_pages_print_and_window_print_reach_the_dialog_the_test_answers()
    {
        await using var host = await HostPage.OpenAsync();

        await host.ClickAsync("Print the page");
        await Expect(host.Page.Locator("#print-status")).ToHaveTextAsync("Printing: printed");
        host.App.Printing.DialogAnswer = new PrintError.Dismissed();
        await host.ClickAsync("Print the page");
        await Expect(host.Page.Locator("#print-status")).ToHaveTextAsync("Printing: dismissed");

        // window.print() returns at once; its dialog follows.
        await host.ClickAsync("Window print");
        await Expect(host.Page.Locator("#print-status")).ToHaveTextAsync("Printing: window.print() returned");
        await WaitForAsync(() => host.App.Printing.Dialogs.Count == 3);

        Assert.Equal(["main", "main", "main"], host.App.Printing.Dialogs);
        host.AssertClean();
    }

    [Fact]
    public async Task The_pages_PDF_goes_where_the_save_dialog_says_on_A4()
    {
        await using var host = await HostPage.OpenAsync();
        var target = Path.Combine(_folder, "chosen.pdf");
        host.App.FileDialogs.Choose(target);

        await host.ClickAsync("Save as PDF");

        await Expect(host.Page.Locator("#print-status")).ToHaveTextAsync("Printing: saved chosen.pdf");
        var dialog = Assert.Single(host.App.FileDialogs.Shown);
        Assert.Equal("window-host.pdf", dialog.SuggestedName);
        var (width, height) = MediaBox(target);
        Assert.InRange(width, 594, 596);
        Assert.InRange(height, 841, 843);
        Results.Append("printing.txt", $"{Os}: A4 PDF {new FileInfo(target).Length} bytes, MediaBox {width:0.##} x {height:0.##}");
        host.AssertClean();
    }

    [Fact]
    public async Task CSharp_writes_a_Letter_landscape_PDF_into_a_folder_the_page_granted()
    {
        await using var host = await HostPage.OpenAsync();
        host.App.FileDialogs.Choose(_folder);

        await host.ClickAsync("Save a PDF into a folder");

        await Expect(host.Page.Locator("#print-status")).ToHaveTextAsync("Printing: saved window-host-letter.pdf");
        var path = Path.Combine(_folder, "window-host-letter.pdf");
        var (width, height) = MediaBox(path);
        Assert.InRange(width, 791, 793);
        Assert.InRange(height, 611, 613);
        Assert.Empty(host.App.Printing.Pdfs);
        Results.Append("printing.txt", $"{Os}: Letter landscape PDF {new FileInfo(path).Length} bytes, MediaBox {width:0.##} x {height:0.##}");
        host.AssertClean();
    }

    private static string Os => OperatingSystem.IsWindows() ? "Windows" : "Linux";

    /// <summary>The first page's size in points, from its <c>/MediaBox [0 0 w h]</c>; the file must be a PDF.</summary>
    private static (double Width, double Height) MediaBox(string path)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        Assert.StartsWith("%PDF-", text, StringComparison.Ordinal);
        var box = MediaBoxPattern().Match(text);
        Assert.True(box.Success, "The PDF has no MediaBox in plain text.");
        return (
            double.Parse(box.Groups[1].Value, CultureInfo.InvariantCulture),
            double.Parse(box.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "The condition was not met within 10 s.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]")]
    private static partial Regex MediaBoxPattern();
}
