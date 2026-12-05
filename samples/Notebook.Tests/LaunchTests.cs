using Microsoft.Extensions.DependencyInjection;
using Notebook.Pages;
using Spar;
using Spar.Testing;

namespace Notebook.Tests;

/// <summary>
/// What opens the Notebook from outside: a <c>spar-notebook:page/…</c> link, a Markdown file opened with it, and a click
/// on the notification an export shows. These command tests have no window, so the windows the Notebook opens are
/// recorded by a stand-in for <see cref="IWindows"/>; the window tests open them for real.
/// </summary>
public sealed class LaunchTests
{
    [Theory]
    [InlineData("spar-notebook:page/groceries", "groceries")]
    [InlineData("SPAR-NOTEBOOK:page/groceries/", "groceries")]
    [InlineData("spar-notebook:page/Groceries", null)]
    [InlineData("spar-notebook:page/../settings", null)]
    [InlineData("spar-notebook:groceries", null)]
    [InlineData("https://example.com/page/groceries", null)]
    public void A_link_names_a_page_by_its_id(string link, string? id) =>
        Assert.Equal(id, NotebookLaunches.PageIdOf(new Uri(link)));

    [Fact]
    public async Task A_link_to_a_page_opens_it_and_one_to_no_page_is_ignored()
    {
        var windows = new RecordedWindows();
        await using var app = await SparTestApp.StartAsync<Program>(o => o.Services(s => s.AddSingleton<IWindows>(windows)), Token);
        await new PagesClient(app).CreateAsync(new CreatePage("Groceries", "- milk\n"), Token);

        await app.RelaunchAsync(["--spar-link", "spar-notebook:page/groceries"], cancellationToken: Token);
        await app.RelaunchAsync(["--spar-link", "spar-notebook:page/nothing-here"], cancellationToken: Token);

        Assert.Equal(["page {\"id\":\"groceries\"}"], windows.Requests);
    }

    [Fact]
    public async Task A_Markdown_file_opened_with_the_Notebook_becomes_a_page_titled_after_it()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("notebook-open ").FullName, "Trip plans.md");
        await File.WriteAllTextAsync(file, "# Trip\n\n- tickets\n", Token);
        try
        {
            var windows = new RecordedWindows();
            await using var app = await SparTestApp.StartAsync<Program>(
                o => o.Services(s => s.AddSingleton<IWindows>(windows)).Arguments.AddRange(["--spar-file", file]), Token);
            await app.RelaunchAsync(["--spar-file", file], cancellationToken: Token);

            var pages = new PagesClient(app);
            Assert.Equal("# Trip\n\n- tickets\n", (await pages.GetAsync(new PageRef("trip-plans"), Token)).Value.Markdown);
            Assert.Equal("Trip plans (2)", (await pages.GetAsync(new PageRef("trip-plans-2"), Token)).Value.Title);
            Assert.Equal(["page {\"id\":\"trip-plans\"}", "page {\"id\":\"trip-plans-2\"}"], windows.Requests);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public async Task An_export_notifies_and_its_click_opens_the_page_and_its_button_shows_the_file()
    {
        var windows = new RecordedWindows();
        await using var app = await SparTestApp.StartAsync<Program>(o => o.Services(s => s.AddSingleton<IWindows>(windows)), Token);
        await new PagesClient(app).CreateAsync(new CreatePage("Groceries", "- milk\n"), Token);
        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(app.Folders.DataRoot, "exports")).FullName, "groceries.md");
        var transfer = new TransferClient(app);

        // A click takes the notification away, as the notification centre does: each click follows an export.
        app.FileDialogs.Choose(target);
        Assert.Equal("groceries.md", (await transfer.ExportAsync(new PageRef("groceries"), Token)).Value);
        await app.Notifications.ClickAsync("export-groceries", NotebookLaunches.ShowInFolder, Token);
        app.FileDialogs.Choose(target);
        await transfer.ExportAsync(new PageRef("groceries"), Token);
        await app.Notifications.ClickAsync("export-groceries", cancellationToken: Token);

        var shown = app.Notifications.Shown[0];
        Assert.Equal(("export-groceries", "Exported Groceries", "groceries.md"), (shown.Id, shown.Title, shown.Body));
        Assert.Equal([new NotificationButton("show", "Show in folder")], shown.Buttons);
        Assert.Equal([new SparTestOpening("reveal", target)], app.Shell.Opened);
        Assert.Equal(["page {\"id\":\"groceries\"}"], windows.Requests);
        Assert.Empty(app.Notifications.Current);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The app's windows, recording each one it opens; these tests have no window to open.</summary>
    private sealed class RecordedWindows : IWindows
    {
        private readonly List<string> _opened = [];

        public event EventHandler<IAppWindow>? Opened { add { } remove { } }

        public event EventHandler<IAppWindow>? Closed { add { } remove { } }

        public IAppWindow Main => throw new InvalidOperationException("No window in a command test.");

        public IReadOnlyList<IAppWindow> All => [];

        /// <summary>Each window opened, as its kind and its params.</summary>
        public IReadOnlyList<string> Requests
        {
            get
            {
                lock (_opened)
                {
                    return [.. _opened];
                }
            }
        }

        public Task<Result<IAppWindow, WindowOpenError>> OpenAsync(string kind, string? parameters = null, CancellationToken cancellationToken = default)
        {
            lock (_opened)
            {
                _opened.Add($"{kind} {parameters}");
            }

            return Task.FromResult<Result<IAppWindow, WindowOpenError>>(new WindowOpenError.NotOpened("Recorded by the test."));
        }
    }
}
