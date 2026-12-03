using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Notebook.EndToEndTests;

/// <summary>
/// The Notebook started from its own <c>Program.cs</c> in its real window (the Window surface): its own packed page in
/// WebView2 offscreen on Windows, in WebKitGTK on a private Xvfb on Linux, driven through <c>app.Page</c>.
/// </summary>
internal sealed class NotebookWindow : IAsyncDisposable
{
    private NotebookWindow(SparTestApp app)
    {
        App = app;
    }

    public SparTestApp App { get; }

    public SparPage Page => App.Page;

    public SparLocator Sidebar => Page.GetByRole(SparRole.Navigation, new() { Name = "Pages" });

    public SparLocator Editor => Page.GetByRole(SparRole.Textbox, new() { NameRegex = new("^Markdown of ") });

    public SparLocator Status => Page.GetByRole(SparRole.Status);

    public SparLocator Preview => Page.GetByRole(SparRole.Article, new() { Name = "Preview" });

    public static async Task<NotebookWindow> OpenAsync(Action<SparTestOptions>? configure = null)
    {
        // The Window surface runs on Windows and Linux; elsewhere each journey is a skip. A machine without the window's
        // prerequisites (on Linux Xvfb, D-Bus, XTEST, WebKitGTK and user namespaces) fails the journey with the reason.
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), "The Window surface runs on Windows and Linux.");
        var app = await SparTestApp.StartAsync<Program>(options =>
        {
            options.Surface = SparTestSurface.Window;
            configure?.Invoke(options);
        }, TestContext.Current.CancellationToken);
        return new NotebookWindow(app);
    }

    /// <summary>
    /// Waits until the page has sent its <c>ready</c>. The page sends it only once its splash is gone and a frame has
    /// drawn without it, which takes the splash's minimum time when the start was slow, so content on the screen does
    /// not yet mean the page is done starting: a reload before then replaces a document that still has <c>ready</c> to
    /// send, and the host ignores it with a warning.
    /// </summary>
    public async Task WaitForReadyAsync()
    {
        await Expect(Page.Locator("#spar-splash")).ToHaveCountAsync(0);
        await Page.WaitForUiReadyAsync();
    }

    /// <summary>Creates a page through the dialog, as a person would.</summary>
    public async Task CreateAsync(string title)
    {
        await Page.GetByRole(SparRole.Button, new() { Name = "New page" }).First.ClickAsync();
        var dialog = Page.GetByRole(SparRole.Dialog, new() { Name = "New page" });
        await dialog.GetByLabel("Title").FillAsync(title);
        await dialog.GetByRole(SparRole.Button, new() { Name = "Create page" }).ClickAsync();

        // The outcome, before the next step acts on the page or opens the dialog again (M3's CI runs): the new page's
        // editor, or the dialog's explanation of a refused title.
        var created = Page.GetByRole(SparRole.Textbox, new() { Name = "Markdown of " + title.Trim(), Exact = true });
        var refused = dialog.GetByRole(SparRole.Alert);
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!await created.IsVisibleAsync() && !await refused.IsVisibleAsync())
        {
            if (DateTime.UtcNow >= until)
            {
                throw new TimeoutException($"Creating '{title}' showed neither its page nor an explanation within 10 s.");
            }

            await Task.Delay(50);
        }
    }

    /// <summary>Types at the end of the page's Markdown, where a person clicking below the text would.</summary>
    public async Task TypeAtEndAsync(string text)
    {
        await Editor.PressAsync("Control+End");
        await Page.Keyboard.TypeAsync(text);
    }

    /// <summary>Nothing refused or dropped by the bridge, no CSP violation, no page error, nothing on the console.</summary>
    public void AssertClean()
    {
        Assert.True(App.Problems.Count == 0, string.Join(Environment.NewLine, App.Problems));
        Assert.Empty(Page.PageErrors);
        Assert.DoesNotContain(Page.ConsoleMessages, message => message.Type is "error" or "warning");
    }

    /// <summary>A screenshot of the window under <c>artifacts/test-results/</c>, for reviewing how the page looks.</summary>
    public Task ScreenshotAsync(string name) =>
        Page.ScreenshotAsync(new() { Path = Path.Combine(ResultsFolder(), $"window-{name}.png") });

    public ValueTask DisposeAsync() => App.DisposeAsync();

    /// <summary>The page's current title heading, the second level under the notebook's own.</summary>
    public SparLocator PageHeading(string title) => Page.GetByRole(SparRole.Heading, new() { Name = title, Level = 2 });

    /// <summary>Waits until the page's save status reads <paramref name="text"/>.</summary>
    public Task ExpectStatusAsync(string text) => Expect(Status).ToHaveTextAsync(text, new() { Timeout = 5_000 });

    internal static string ResultsFolder()
    {
        var folder = Path.Combine(TestArtifacts.Results("Notebook.EndToEndTests"), "screenshots");
        Directory.CreateDirectory(folder);
        return folder;
    }
}
