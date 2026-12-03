using System.Runtime.Versioning;
using Spar;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// The page list's menu and the delete confirmation with real input, on the Production executable in the sandbox's
/// user session: a real right click on a page in the list opens the OS's own menu, real keys choose "Delete…", and the
/// OS's own message asks first, its safe button the default; Delete removes the page.
/// </summary>
[Trait(SparSandbox.Lane, SparSandbox.UserSession)]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class PageMenuTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task A_page_deletes_from_its_native_menu_once_the_native_message_says_so()
    {
        await using var app = await SparBlackBox.LaunchAsync(Projects.Notebook, cancellationToken: Token);
        var title = await ProductionInputTests.OpenNewPageDialogAsync(app);
        await title.TypeAsync("Old notes");
        await app.Window.PressAsync("Enter");
        await app.Window.GetByRole(SparRole.Heading, new() { Name = "Old notes" }).WaitForAsync();

        // The page's button in the list (the title bar and the headings show its title too). The menu: Open, Open in new
        // window, Export…, Delete…, New page; the keyboard skips the separators. A menu left open would keep the app
        // from closing, so a failure closes it first.
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Old notes" }).ClickAsync(RealMouseButton.Right);
        TopLevelWindow menu;
        try
        {
            menu = await MenuAsync(app);
        }
        catch
        {
            await app.Window.PressAsync("Escape");
            throw;
        }

        await SparSandbox.SaveEvidenceAsync(app, "page-menu");
        Assert.Equal(["Open", "Open in new window", "Export…", "Delete…", "New page"], menu.MenuItems.Select(Label).Where(label => label.Length > 0));
        foreach (var _ in Enumerable.Range(0, 4))
        {
            await app.Window.PressAsync("ArrowDown");
        }

        await app.Window.PressAsync("Enter");

        var asked = await app.WaitForDialogAsync(TimeSpan.FromSeconds(10), Token);
        await SparSandbox.SaveEvidenceAsync(app, "delete-message");
        Assert.Equal(["Delete", "Cancel"], asked.Buttons);
        SparSandbox.Note($"page menu: {string.Join(" | ", menu.MenuItems)}; message: {asked}");
        await asked.PressAsync("Delete");

        await app.Window.GetByRole(SparRole.Heading, new() { Name = "Start your notebook" }).WaitForAsync();
    }

    /// <summary>The page list's popup menu (<c>#32768</c>, with "Delete…"), once it shows: the window's system menu is one too.</summary>
    private static async Task<TopLevelWindow> MenuAsync(SparBlackBoxApp app)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var menu = (await app.Window.TopLevelWindowsAsync())
                .FirstOrDefault(window => window.ProcessId == app.ProcessId && window.ClassName == "#32768" && window.MenuItems.Any(item => Label(item) == "Delete…"));
            if (menu is not null)
            {
                return menu;
            }

            Assert.True(DateTime.UtcNow < end, "No native menu showed.");
            await Task.Delay(100, Token);
        }
    }

    /// <summary>An item's name without its access key's ampersand or the shortcut after a tab.</summary>
    private static string Label(string item) => item.Split('\t')[0].Replace("&", "", StringComparison.Ordinal).Trim();
}
