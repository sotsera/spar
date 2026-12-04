using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Notebook.Pages;
using Spar;
using Spar.Testing;

namespace Notebook.Tests;

/// <summary>
/// The Notebook's upgrade to 2.0 (Pages/PageUpgrade.cs): plain Markdown files an older Notebook kept become pages with
/// a front matter. The hook runs on the app's own data folder, with its own store, as a start on older data runs it.
/// </summary>
public sealed class UpgradeTests
{
    private static readonly AppVersion One = new(1, 0, 0);
    private static readonly AppVersion Two = new(2, 0, 0);
    private static readonly DateTimeOffset Morning = new(2026, 11, 16, 8, 30, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_start_on_1_0_data_runs_the_upgrade_and_records_2_0()
    {
        await using var app = await SparTestApp.StartAsync<Program>(o => o.DataVersion = "1.0.0", Token);

        var record = await File.ReadAllTextAsync(Path.Combine(app.Folders.DataRoot, "app-version.json"), Token);
        Assert.Contains("\"2.0.0\"", record, StringComparison.Ordinal);
        Assert.Empty(await new PagesClient(app).ListAsync(Token));
    }

    [Fact]
    public async Task A_plain_file_becomes_a_page_titled_by_its_first_heading()
    {
        await using var app = await StartAsync();
        var file = Seed(app, "Groceries.md", "Shopping\n\n# Groceries for Sunday\n\n- Bread\n- Olives\n");
        File.SetLastWriteTimeUtc(file, Morning.UtcDateTime);

        await PageUpgrade.RunAsync(One, Two, app.Services);

        var summary = Assert.Single(await new PagesClient(app).ListAsync(Token));
        Assert.Equal(new PageSummary("groceries-for-sunday", "Groceries for Sunday", Morning), summary);
        var page = Value(await new PagesClient(app).GetAsync(new PageRef(summary.Id), Token));
        Assert.Equal(("Shopping\n\n# Groceries for Sunday\n\n- Bread\n- Olives\n", 1L), (page.Markdown, page.Revision));
        Assert.Equal(["groceries-for-sunday.md"], Files(app));
    }

    [Fact]
    public async Task A_file_without_a_heading_takes_its_file_name_and_keeps_its_own_file_when_the_name_is_its_id()
    {
        await using var app = await StartAsync();
        Seed(app, "Groceries.md", "- Bread\n");
        Seed(app, "reading.md", "Books to read\n");

        await PageUpgrade.RunAsync(One, Two, app.Services);

        var titles = (await new PagesClient(app).ListAsync(Token)).Select(p => (p.Id, p.Title)).Order();
        Assert.Equal([("groceries", "Groceries"), ("reading", "reading")], titles);
        Assert.Equal(["groceries.md", "reading.md"], Files(app));
    }

    [Fact]
    public async Task A_title_already_taken_gets_the_next_free_id_and_pages_are_left_alone()
    {
        await using var app = await StartAsync();
        var pages = new PagesClient(app);
        Value(await pages.CreateAsync(new CreatePage("Ideas", "# Ideas\n\nKept in 2.0\n"), Token));
        Seed(app, "Old ideas.md", "# Ideas\n\nKept in 1.0\n");

        await PageUpgrade.RunAsync(One, Two, app.Services);

        Assert.Equal("# Ideas\n\nKept in 2.0\n", Value(await pages.GetAsync(new PageRef("ideas"), Token)).Markdown);
        Assert.Equal("# Ideas\n\nKept in 1.0\n", Value(await pages.GetAsync(new PageRef("ideas-2"), Token)).Markdown);
        Assert.Equal(["ideas-2.md", "ideas.md"], Files(app));
    }

    [Fact]
    public async Task A_run_cut_short_after_writing_the_page_finishes_without_a_copy()
    {
        await using var app = await StartAsync();
        Seed(app, "Plans.md", "# Trip plans\n");
        await PageUpgrade.RunAsync(One, Two, app.Services);
        Seed(app, "Plans.md", "# Trip plans\n");

        await PageUpgrade.RunAsync(One, Two, app.Services);

        Assert.Equal(["trip-plans.md"], Files(app));
    }

    [Fact]
    public async Task Data_from_2_0_and_a_file_whose_title_has_no_letter_are_left_as_they_are()
    {
        await using var app = await StartAsync();
        Seed(app, "Groceries.md", "- Bread\n");
        Seed(app, "!!!.md", "?\n");

        await PageUpgrade.RunAsync(Two, new AppVersion(2, 1, 0), app.Services);
        Assert.Empty(await new PagesClient(app).ListAsync(Token));

        await PageUpgrade.RunAsync(One, Two, app.Services);
        Assert.Equal(["!!!.md", "groceries.md"], Files(app));
    }

    private static Task<SparTestApp> StartAsync() =>
        SparTestApp.StartAsync<Program>(
            options => options.Services(services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTime(Morning)))),
            Token);

    private static string Seed(SparTestApp app, string name, string markdown)
    {
        var folder = Path.Combine(app.Folders.Data, "pages");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name);
        File.WriteAllText(file, markdown);
        return file;
    }

    private static string[] Files(SparTestApp app) =>
        [.. Directory.GetFiles(Path.Combine(app.Folders.Data, "pages")).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    private static Page Value(Result<Page, PageError> result) => result switch
    {
        Page page => page,
        PageError error => throw new Xunit.Sdk.XunitException($"Expected a page, got {error}."),
    };
}
