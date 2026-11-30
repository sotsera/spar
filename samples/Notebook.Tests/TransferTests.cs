using Notebook.Pages;
using Spar;
using Spar.Testing;

namespace Notebook.Tests;

/// <summary>
/// Command tests of "Show in folder": a page exported through the save dialog is shown selected in its folder, through
/// the app's shell, and one never exported says so. Nothing opens under the test host: <c>app.Shell</c> records it.
/// </summary>
public sealed class TransferTests
{
    [Fact]
    public async Task An_exported_page_is_shown_in_its_folder_and_one_not_exported_says_so()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: Token);
        var pages = new PagesClient(app);
        var transfer = new TransferClient(app);
        await pages.CreateAsync(new CreatePage("Groceries", "- milk\n"), Token);
        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(app.Folders.DataRoot, "exports")).FullName, "groceries.md");

        var before = await transfer.RevealExportAsync(new PageRef("groceries"), Token);
        app.FileDialogs.Choose(target);
        var exported = await transfer.ExportAsync(new PageRef("groceries"), Token);
        var shown = await transfer.RevealExportAsync(new PageRef("groceries"), Token);

        Assert.IsType<RevealError.NotExported>(before.Error);
        Assert.Equal("groceries.md", exported.Value);
        Assert.True(shown.IsSuccess, $"Not shown: {shown}");
        Assert.Equal([new SparTestOpening("reveal", target)], app.Shell.Opened);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}
