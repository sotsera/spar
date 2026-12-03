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

    [Fact]
    public async Task Every_page_exports_into_the_chosen_folder_with_its_progress_on_the_taskbar()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: Token);
        var pages = new PagesClient(app);
        var transfer = new TransferClient(app);
        await pages.CreateAsync(new CreatePage("Groceries", "- milk\n"), Token);
        await pages.CreateAsync(new CreatePage("Trips", "# Trips\n"), Token);
        var folder = Directory.CreateDirectory(Path.Combine(app.Folders.DataRoot, "export-all")).FullName;
        var count = (await pages.ListAsync(Token)).Count;

        app.FileDialogs.Choose(folder);
        var exported = await transfer.ExportAllAsync(Token);

        Assert.Equal(count, exported.Value);
        Assert.Equal("- milk\n", await File.ReadAllTextAsync(Path.Combine(folder, "groceries.md"), Token));
        Assert.Equal("# Trips\n", await File.ReadAllTextAsync(Path.Combine(folder, "trips.md"), Token));

        // From nothing done to all done, one step per page, then cleared.
        Assert.Equal("main: progress 0 %, no badge", app.Taskbar.Changes[0]);
        Assert.Equal("main: progress 100 %, no badge", app.Taskbar.Changes[^2]);
        Assert.Equal("main: no progress, no badge", app.Taskbar.Changes[^1]);
        Assert.Equal(count + 2, app.Taskbar.Changes.Count);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}
