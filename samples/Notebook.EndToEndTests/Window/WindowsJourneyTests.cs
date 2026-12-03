using System.Text.Json;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Notebook.EndToEndTests;

/// <summary>
/// The Notebook's windows in real windows (docs/app-model.md 6.7–6.9): the title bar the page draws, a page opened in
/// a window of its own that follows the main window's saves and the other way round, Ctrl+F finding in the open page,
/// and the zoom the title bar shows and Spar remembers. The settings, which change every window's theme, are in
/// <see cref="SettingsJourneyTests"/>.
/// </summary>
[Trait("Surface", "Window")]
public sealed class WindowsJourneyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_draws_the_title_bar_and_the_host_drags_from_it_around_its_buttons()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        await notebook.WaitForReadyAsync();
        var bar = notebook.Page.Locator("[data-spar-titlebar]");

        await Expect(bar.GetByRole(SparRole.Button, new() { Name = "Minimize", Exact = true })).ToBeVisibleAsync();
        await Expect(bar.GetByRole(SparRole.Button, new() { Name = "Close", Exact = true })).ToBeVisibleAsync();
        var title = await CentreAsync(notebook.Page, "[data-spar-titlebar] > span");
        var settings = await CentreAsync(notebook.Page, "[data-spar-titlebar] button[aria-label=Settings]");
        var maximize = await CentreAsync(notebook.Page, "[data-spar-caption-button]:nth-child(2)");
        var drag = await HitWhenLaidOutAsync(notebook.App.Window, title);

        Assert.Equal(OperatingSystem.IsWindows() ? "window:caption" : "view:drag", drag);
        Assert.EndsWith(":client", await notebook.App.Window.TitleBarHitAsync(settings.X, settings.Y), StringComparison.Ordinal);
        Assert.EndsWith(":maximize", await notebook.App.Window.TitleBarHitAsync(maximize.X, maximize.Y), StringComparison.Ordinal);
        await notebook.ScreenshotAsync("title-bar");
        notebook.AssertClean();
    }

    [Fact]
    public async Task A_page_opens_in_its_own_window_and_each_window_shows_the_others_saves()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        await notebook.CreateAsync("Plans");
        await notebook.ExpectStatusAsync("Saved");

        await notebook.Page.GetByRole(SparRole.Button, new() { Name = "Page actions" }).ClickAsync();
        await notebook.Page.GetByRole(SparRole.Menuitem, new() { Name = "Open in new window" }).ClickAsync();
        var own = await notebook.App.WindowAsync("page", cancellationToken: Token);
        var ownEditor = own.Page.GetByRole(SparRole.Textbox, new() { Name = "Markdown of Plans" });
        await Expect(ownEditor).ToHaveValueAsync("# Plans\n");
        await Expect(own.Page.Locator("[data-spar-titlebar]")).ToContainTextAsync("Plans");

        // Typed in the page's own window, saved there, and shown in the main window, which had nothing unsaved.
        await ownEditor.PressAsync("Control+End");
        await own.Page.Keyboard.TypeAsync("\nFrom its own window\n");
        await Expect(own.Page.GetByRole(SparRole.Status)).ToHaveTextAsync("Saved", new() { Timeout = 5_000 });
        await Expect(notebook.Editor).ToHaveValueAsync("# Plans\n\nFrom its own window\n", new() { Timeout = 5_000 });

        // And the other way round.
        await notebook.TypeAtEndAsync("From the main window\n");
        await notebook.ExpectStatusAsync("Saved");
        await Expect(ownEditor).ToHaveValueAsync("# Plans\n\nFrom its own window\nFrom the main window\n", new() { Timeout = 5_000 });
        await own.Page.ScreenshotAsync(new() { Path = Path.Combine(NotebookWindow.ResultsFolder(), "window-page-window.png") });
        notebook.AssertClean();
    }

    [Fact]
    public async Task Ctrl_F_finds_in_the_open_page_and_Escape_closes_the_bar()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        await notebook.CreateAsync("Animals");
        await notebook.ExpectStatusAsync("Saved");
        await notebook.TypeAtEndAsync("\nA quokka met a Quokka, and a third quokka.\n");
        await notebook.ExpectStatusAsync("Saved");
        await notebook.Page.GetByRole(SparRole.Button, new() { Name = "Preview", Exact = true }).ClickAsync();
        await Expect(notebook.Editor).ToHaveCountAsync(0);

        await notebook.Page.Keyboard.PressAsync("Control+f");
        var bar = notebook.Page.GetByRole(SparRole.Search, new() { Name = "Find in page", Exact = true });
        await Expect(bar.GetByRole(SparRole.Textbox, new() { Name = "Find in page", Exact = true })).ToBeFocusedAsync();
        await notebook.Page.Keyboard.TypeAsync("quokka");
        var count = notebook.Page.Locator("[data-spar-find-count]");
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "1 of 3");
        await notebook.Page.Keyboard.PressAsync("Enter");
        await Expect(count).ToHaveAttributeAsync("data-spar-find-status", "2 of 3");
        await notebook.ScreenshotAsync("find");
        await notebook.Page.Keyboard.PressAsync("Escape");

        await Expect(bar).ToBeHiddenAsync();
        notebook.AssertClean();
    }

    [Fact]
    public async Task The_title_bar_zooms_the_window_and_Spar_remembers_it_with_the_windows_place()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        await notebook.WaitForReadyAsync();
        var bar = notebook.Page.Locator("[data-spar-titlebar]");

        await bar.GetByRole(SparRole.Button, new() { Name = "Zoom 100 %" }).ClickAsync();
        await notebook.Page.GetByRole(SparRole.Menuitem, new() { NameRegex = new("^Zoom in") }).ClickAsync();

        await Expect(bar.GetByRole(SparRole.Button, new() { Name = "Zoom 110 %" })).ToBeVisibleAsync();

        // Written once the change settles (500 ms), for the next start: the main window's place and zoom.
        var file = Path.Combine(notebook.App.Folders.DataRoot, "windows.json");
        var zoom = 0d;
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (Math.Abs(zoom - 1.1) > 0.001 && DateTime.UtcNow < limit)
        {
            await Task.Delay(100, Token);
            zoom = MainZoom(file);
        }

        Assert.Equal(1.1, zoom, precision: 3);
        notebook.AssertClean();
    }

    /// <summary>The main window's zoom in <c>windows.json</c>, wherever the file nests its entries; 0 before it is written.</summary>
    private static double MainZoom(string file)
    {
        if (!File.Exists(file))
        {
            return 0;
        }

        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            return Find(json.RootElement);
        }
        catch (IOException)
        {
            return 0;
        }
        catch (JsonException)
        {
            return 0;
        }

        static double Find(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                return 0;
            }

            foreach (var property in element.EnumerateObject())
            {
                if (property.Name == "main" && property.Value.TryGetProperty("zoom", out var zoom))
                {
                    return zoom.GetDouble();
                }

                var inner = Find(property.Value);
                if (inner != 0)
                {
                    return inner;
                }
            }

            return 0;
        }
    }

    internal static async Task<(float X, float Y)> CentreAsync(SparPage page, string selector)
    {
        var json = await page.EvaluateAsync<string>(
            $"JSON.stringify((r => [r.x + r.width / 2, r.y + r.height / 2])(document.querySelector('{selector}').getBoundingClientRect()))");
        using var point = JsonDocument.Parse(json);
        return (point.RootElement[0].GetSingle(), point.RootElement[1].GetSingle());
    }

    /// <summary>What the host answers at the point once the page's layout has reached it, which the SDK posts a frame later.</summary>
    private static async Task<string> HitWhenLaidOutAsync(SparWindow window, (float X, float Y) point)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var hit = await window.TitleBarHitAsync(point.X, point.Y);
            if (!hit.EndsWith(":client", StringComparison.Ordinal) || DateTime.UtcNow > limit)
            {
                return hit;
            }

            await Task.Delay(50, Token);
        }
    }
}

/// <summary>
/// The settings modal: it shows the current choices, and saving changes the theme of every open window (Spar's
/// <c>setColorScheme</c>, which every window of the app takes) and the main window's view mode. One at a time and apart
/// from the other journeys: on Linux a theme is the whole test process's (GTK's dark preference), so the journey ends
/// by choosing light again.
/// </summary>
[Trait("Surface", "Window")]
[Collection(nameof(ThemeCollection))]
public sealed class SettingsJourneyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Saved_settings_change_every_windows_theme_and_the_main_windows_view_mode()
    {
        await using var notebook = await NotebookWindow.OpenAsync();
        await notebook.CreateAsync("Plans");
        await notebook.ExpectStatusAsync("Saved");
        await notebook.Page.GetByRole(SparRole.Button, new() { Name = "Page actions" }).ClickAsync();
        await notebook.Page.GetByRole(SparRole.Menuitem, new() { Name = "Open in new window" }).ClickAsync();
        var own = await notebook.App.WindowAsync("page", cancellationToken: Token);
        await Expect(own.Page.GetByRole(SparRole.Textbox, new() { Name = "Markdown of Plans" })).ToHaveValueAsync("# Plans\n");

        var settings = await OpenSettingsAsync(notebook, 0);
        await Expect(settings.Page.GetByRole(SparRole.Radio, new() { Name = "Same as the system" })).ToBeCheckedAsync();
        await Expect(settings.Page.GetByRole(SparRole.Radio, new() { Name = "Write and preview" })).ToBeCheckedAsync();
        Assert.False(await notebook.App.Window.TakesInputAsync());
        await settings.Page.ScreenshotAsync(new() { Path = Path.Combine(NotebookWindow.ResultsFolder(), "window-settings.png") });
        await settings.Page.GetByText("Dark", new() { Exact = true }).ClickAsync();
        await settings.Page.GetByText("Preview", new() { Exact = true }).ClickAsync();
        await settings.Page.GetByRole(SparRole.Button, new() { Name = "Save" }).ClickAsync();
        await settings.Window.Closed.WaitAsync(TimeSpan.FromSeconds(30), Token);

        await Expect(notebook.Editor).ToHaveCountAsync(0);
        await Expect(notebook.Preview).ToBeVisibleAsync();
        await WaitForDarkAsync(notebook.Page, true);
        await WaitForDarkAsync(own.Page, true);
        Assert.Equal("dark\n", File.ReadAllText(Path.Combine(notebook.App.Folders.DataRoot, "color-scheme")));
        await notebook.ScreenshotAsync("dark");

        // Back to light, which the next journey on Linux expects; the settings show what was saved.
        var again = await OpenSettingsAsync(notebook, 1);
        await Expect(again.Page.GetByRole(SparRole.Radio, new() { Name = "Dark" })).ToBeCheckedAsync();
        await Expect(again.Page.GetByRole(SparRole.Radio, new() { Name = "Preview", Exact = true })).ToBeCheckedAsync();
        await again.Page.GetByText("Light", new() { Exact = true }).ClickAsync();
        await again.Page.GetByRole(SparRole.Button, new() { Name = "Save" }).ClickAsync();
        await again.Window.Closed.WaitAsync(TimeSpan.FromSeconds(30), Token);
        await WaitForDarkAsync(notebook.Page, false);
        await WaitForDarkAsync(own.Page, false);
        notebook.AssertClean();
    }

    private static async Task<SparAppWindow> OpenSettingsAsync(NotebookWindow notebook, int index)
    {
        await notebook.Page.Locator("[data-spar-titlebar]").GetByRole(SparRole.Button, new() { Name = "Settings" }).ClickAsync();
        var settings = await notebook.App.WindowAsync("settings", index, Token);
        await Expect(settings.Page.GetByRole(SparRole.Heading, new() { Name = "Settings" })).ToBeVisibleAsync();
        return settings;
    }

    /// <summary>Waits until the page's <c>prefers-color-scheme</c> is dark, or light.</summary>
    private static async Task WaitForDarkAsync(SparPage page, bool dark)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (await page.EvaluateAsync<bool>("matchMedia('(prefers-color-scheme: dark)').matches") != dark)
        {
            Assert.True(DateTime.UtcNow < limit, $"The page did not turn {(dark ? "dark" : "light")}.");
            await Task.Delay(50, Token);
        }
    }
}

/// <summary>Journeys that change the test process's theme run alone.</summary>
[CollectionDefinition(nameof(ThemeCollection), DisableParallelization = true)]
public sealed class ThemeCollection;
