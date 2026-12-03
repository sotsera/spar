using System.Text.Json.Nodes;
using Notebook.Pages;
using Spar.Testing;

namespace Notebook.Tests;

/// <summary>The notebook's remembered choices through its own commands.</summary>
public sealed class PreferencesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_notebook_follows_the_system_and_remembers_the_theme_and_view_chosen()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: Token);
        var preferences = new PreferencesClient(app);

        var first = await preferences.GetAsync(Token);
        await preferences.SetThemeAsync(Theme.Dark, Token);
        await preferences.SetViewModeAsync(ViewMode.Read, Token);
        var chosen = await preferences.GetAsync(Token);

        Assert.Equal(new NotebookSettings(ViewMode.Split, null, Theme.System), first);
        Assert.Equal(new NotebookSettings(ViewMode.Read, null, Theme.Dark), chosen);
        var file = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(app.Folders.Data, "settings.json"), Token))!;
        Assert.Equal("Dark", file["settings"]!["theme"]!.GetValue<string>());
    }
}
