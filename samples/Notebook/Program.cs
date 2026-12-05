using Microsoft.Extensions.DependencyInjection;
using Notebook.Pages;
using Spar;

var app = SparApplication.Create(args, spar =>
{
    // The page's own sheet colours, so the window shows them from its first frame in either theme (plan 3d).
    spar.Window(w => w
        .Background(light: "#ffffff", dark: "#1d1f24")
        .Size(1100, 720)
        .MinSize(640, 420)
        // The page draws the title bar (frontend/src/components/TitleBar.tsx), and Ctrl+F finds in the page.
        .TitleBar(TitleBar.Custom)
        .FindInPage());

    // A page in a window of its own, as many as the person opens: the same title bar and find.
    spar.Window("page", w => w
        .Route("/page")
        .Size(760, 640)
        .MinSize(420, 320)
        .TitleBar(TitleBar.Custom)
        .FindInPage());

    // The settings, a modal of the window that shows it, which may read and change the preferences and nothing else.
    spar.Window("settings", w => w
        .Route("/settings")
        .Modal()
        .SingleInstance()
        .Size(440, 450)
        .Commands(c => c.Allow<PreferencesService>()));

    // A page still being written keeps the window until the user decides (docs/app-model.md 6.11).
    spar.OnCloseRequested((request, services) => services.GetRequiredService<IPageStore>().IsWriting
        ? CloseDecision.Ask("A page is still being saved. Close anyway?")
        : CloseDecision.Close);

    // A link (spar-notebook:page/groceries) opens a page in a window of its own, and Markdown files offer the Notebook in
    // "Open with", without taking over as their default program: each one opened becomes a page (docs/app-model.md 3.24).
    spar.DeepLinks(d => d.Scheme(NotebookLaunches.Scheme));
    spar.FileTypes(f => f.Add(".md", "Markdown document", t => t.MimeType("text/markdown")));
    spar.OnOpen((request, services, cancellationToken) =>
        new ValueTask(services.GetRequiredService<NotebookLaunches>().OpenAsync(request, cancellationToken)));

    // The executable on its own registers them for the user on its first start, with an entry in the installed apps
    // that removes them; the packages register them when they install (3.25).
    spar.Registration(r => r.OnFirstStart().InstalledAppsEntry());

    // A finished export says so; its click opens the page, its button shows the file in its folder (3.26).
    spar.Notifications();
    spar.OnNotification((click, services, cancellationToken) =>
        new ValueTask(services.GetRequiredService<NotebookLaunches>().ClickedAsync(click, cancellationToken)));

    spar.Services.AddSingleton(TimeProvider.System);
    spar.Services.AddSingleton<IPageStore, MarkdownPageStore>();
    spar.Services.AddSingleton<PageChanges>();
    spar.Services.AddSingleton<PageImageFiles>();
    spar.Services.AddSingleton<ExportedFiles>();
    spar.Services.AddSingleton<PageImporter>();
    spar.Services.AddSingleton<NotebookLaunches>();

    // The view mode, the theme and the last open page, remembered between runs in settings.json (docs/app-model.md).
    // A file written before the theme came in has none, and takes the default's: the system's.
    spar.Settings(new NotebookSettings(ViewMode.Split, LastPage: null, Theme.System));

    // Pages an older Notebook kept as plain Markdown files get 2.0's front matter, once, before any window (3.23).
    spar.OnUpgrade(PageUpgrade.RunAsync);

    // Off unless OTEL_EXPORTER_OTLP_ENDPOINT is set, as when the Aspire dashboard starts the app.
    spar.Telemetry();
});

return app.Run();
