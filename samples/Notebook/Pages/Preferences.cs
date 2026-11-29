using Spar;

namespace Notebook.Pages;

/// <summary>How the open page is shown: the editor, the editor beside the preview, or the preview.</summary>
public enum ViewMode
{
    Write,
    Split,
    Read,
}

/// <summary>The notebook's colours: the system's, or always light or dark.</summary>
public enum Theme
{
    System,
    Light,
    Dark,
}

/// <summary>What the notebook remembers between runs, in <c>settings.json</c> in the app's data folder.</summary>
public sealed record NotebookSettings(ViewMode ViewMode, string? LastPage, Theme Theme);

/// <summary>The notebook's remembered choices: the view mode, the theme, and the page to open at the next start.</summary>
[SparContract]
public sealed class PreferencesService(ISparSettings<NotebookSettings> settings)
{
    [SparCommand]
    public Task<NotebookSettings> GetAsync() => Task.FromResult(settings.Current);

    [SparCommand]
    public async Task SetViewModeAsync(ViewMode mode, CancellationToken cancellationToken) =>
        await settings.UpdateAsync(current => current with { ViewMode = mode }, cancellationToken);

    /// <summary>
    /// Remembers the theme the settings window shows as chosen. The page applies it with Spar's <c>setColorScheme</c>,
    /// which every open window takes at once and the next start shows from its first frame.
    /// </summary>
    [SparCommand]
    public async Task SetThemeAsync(Theme theme, CancellationToken cancellationToken) =>
        await settings.UpdateAsync(current => current with { Theme = theme }, cancellationToken);

    /// <summary>Remembers the open page; null when none is open.</summary>
    [SparCommand]
    public async Task SetLastPageAsync(string? pageId, CancellationToken cancellationToken) =>
        await settings.UpdateAsync(current => current with { LastPage = pageId }, cancellationToken);
}
