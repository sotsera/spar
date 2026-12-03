using System.Runtime.Versioning;
using Spar;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// Printing a page with a real Ctrl+P, on the Production executable in the sandbox's user session (decision "M3f's
/// decide-first questions", item 11): the key reaches the notebook's own "Print…" action, not the browser's print
/// preview, and the guest, which has no printer, answers with the notice that suggests a PDF instead; no print dialog
/// and no preview open.
/// </summary>
[Trait(SparSandbox.Lane, SparSandbox.UserSession)]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class PrintRealTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Ctrl_P_reaches_the_notebooks_print_and_without_a_printer_suggests_a_PDF()
    {
        await using var app = await SparBlackBox.LaunchAsync(Projects.Notebook, cancellationToken: Token);
        var title = await ProductionInputTests.OpenNewPageDialogAsync(app);
        await title.TypeAsync("Groceries");
        await app.Window.PressAsync("Enter");
        await app.Window.GetByRole(SparRole.Heading, new() { Name = "Groceries" }).WaitForAsync();

        await app.Window.PressAsync("Control+P");

        await app.Window.GetByText("No printer is set up on this computer. Save the page as a PDF instead.").WaitForAsync();
        await SparSandbox.SaveEvidenceAsync(app, "print-without-printer");
        var windows = await app.Window.TopLevelWindowsAsync();
        Assert.DoesNotContain(windows, window => window.ProcessId == app.ProcessId && window.Title == "Print");
        SparSandbox.Note("Notebook: a real Ctrl+P reached its print action; no printer in the guest, so the notice, no dialog");
    }
}
