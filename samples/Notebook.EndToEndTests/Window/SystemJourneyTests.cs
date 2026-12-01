using System.IO.Compression;
using System.Text;
using Spar;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Notebook.EndToEndTests;

/// <summary>
/// The Notebook's system services in its real window (decision "M3f's decide-first questions", item 11): a page
/// printed (the test host answers the print dialog, so none shows and no printer is used) and saved as a real PDF
/// through the save dialog; every page exported into a folder with the export's progress on the taskbar; and the
/// settings' "Send diagnostics" saving the logs in a zip. The dialogs, the taskbar and the printer are the test host's.
/// </summary>
[Trait("Surface", "Window")]
public sealed class SystemJourneyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_prints_with_Ctrl_P_and_saves_as_a_PDF_from_its_menu()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        await notebook.CreateAsync("Groceries");
        await notebook.TypeAtEndAsync("\n- oat milk");
        await notebook.ExpectStatusAsync("Saved");

        // Ctrl+P is the notebook's own action (the page's menu has the same item); without a printer it suggests a PDF.
        await notebook.Editor.PressAsync("Control+p");
        await WaitForAsync(() => notebook.App.Printing.Dialogs.Count == 1);
        notebook.App.Printing.DialogAnswer = new PrintError.NoPrinter();
        await notebook.Editor.PressAsync("Control+p");
        await Expect(notebook.Page.GetByText("No printer is set up on this computer. Save the page as a PDF instead.")).ToBeVisibleAsync();
        await Expect(notebook.Page.GetByRole(SparRole.Button, new() { Name = "Page actions" })).ToBeVisibleAsync();

        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(notebook.App.Folders.DataRoot, "documents")).FullName, "groceries.pdf");
        notebook.App.FileDialogs.Choose(target);
        await notebook.Page.GetByRole(SparRole.Button, new() { Name = "Page actions" }).ClickAsync();
        await notebook.Page.GetByRole(SparRole.Menuitem, new() { Name = "Save as PDF…" }).ClickAsync();
        await Expect(notebook.Page.GetByText("Saved as groceries.pdf.")).ToBeVisibleAsync();

        Assert.Equal(["main", "main"], notebook.App.Printing.Dialogs);
        var dialog = Assert.Single(notebook.App.FileDialogs.Shown);
        Assert.Equal(("save", "Groceries.pdf"), (dialog.Kind, dialog.SuggestedName));
        var pdf = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(target, Token));
        Assert.StartsWith("%PDF-", pdf, StringComparison.Ordinal);
        notebook.AssertClean();
    }

    [Fact]
    public async Task Every_page_exports_into_a_folder_with_its_progress_on_the_taskbar()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        await notebook.CreateAsync("Groceries");
        await notebook.CreateAsync("Trips");
        await notebook.ExpectStatusAsync("Saved");
        var folder = Directory.CreateDirectory(Path.Combine(notebook.App.Folders.DataRoot, "export-all")).FullName;
        notebook.App.FileDialogs.Choose(folder);

        await notebook.Page.GetByRole(SparRole.Button, new() { Name = "Export all pages" }).ClickAsync();

        await Expect(notebook.Page.GetByText("Exported 2 pages.")).ToBeVisibleAsync();
        Assert.True(File.Exists(Path.Combine(folder, "groceries.md")));
        Assert.True(File.Exists(Path.Combine(folder, "trips.md")));
        Assert.Equal(
            ["main: progress 0 %, no badge", "main: progress 50 %, no badge", "main: progress 100 %, no badge", "main: no progress, no badge"],
            notebook.App.Taskbar.Changes);
        notebook.AssertClean();
    }

    [Fact]
    public async Task Send_diagnostics_in_the_settings_saves_a_zip_where_the_person_chooses()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(notebook.App.Folders.DataRoot, "documents")).FullName, "notebook-diagnostics.zip");
        notebook.App.FileDialogs.Choose(target);

        await notebook.Page.Locator("[data-spar-titlebar]").GetByRole(SparRole.Button, new() { Name = "Settings" }).ClickAsync();
        var settings = await notebook.App.WindowAsync("settings", cancellationToken: Token);
        await settings.Page.GetByRole(SparRole.Button, new() { Name = "Send diagnostics…" }).ClickAsync();
        await Expect(settings.Page.GetByText("Saved notebook-diagnostics.zip. Attach it to your message.")).ToBeVisibleAsync();

        var dialog = Assert.Single(notebook.App.FileDialogs.Shown);
        Assert.Equal(("save", "Save diagnostics"), (dialog.Kind, dialog.Title));
        using (var zip = ZipFile.OpenRead(target))
        {
            Assert.Contains("about.json", zip.Entries.Select(entry => entry.FullName));
        }

        await settings.Page.GetByRole(SparRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await settings.Window.Closed.WaitAsync(TimeSpan.FromSeconds(30), Token);
        notebook.AssertClean();
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "The condition was not met within 10 s.");
            await Task.Delay(50, Token);
        }
    }
}
