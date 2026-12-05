# Links, file types and notifications

Part of the `spar-app` skill: a link scheme and file types the app opens, its own registration as a bare executable, and notifications whose click reaches it, running or not.

## Declaring them

<!-- source: samples/Notebook/Program.cs -->
```csharp
    spar.DeepLinks(d => d.Scheme(NotebookLaunches.Scheme));
    spar.FileTypes(f => f.Add(".md", "Markdown document", t => t.MimeType("text/markdown")));
    spar.OnOpen((request, services, cancellationToken) =>
        new ValueTask(services.GetRequiredService<NotebookLaunches>().OpenAsync(request, cancellationToken)));
    // …
    spar.Registration(r => r.OnFirstStart().InstalledAppsEntry());

    // A finished export says so; its click opens the page, its button shows the file in its folder (3.26).
    spar.Notifications();
    spar.OnNotification((click, services, cancellationToken) =>
        new ValueTask(services.GetRequiredService<NotebookLaunches>().ClickedAsync(click, cancellationToken)));
```

- **`DeepLinks` and `FileTypes`** are read by the build, like the window colours: constant values, each its own statement in `Create`. The packages (MSIX, MSI, deb, rpm, Flatpak) register them when they install. A type is offered in "Open with"; `t.Default()` asks to be its default program.
- **`OnOpen`** gets each link (`request.Link`) or the launch's files (`request.Files`), once the main window's page is ready, whether the open started the app or reached the running one. Links and files come from any program, so check what they name before acting on it.
- **`Registration(r => r.OnFirstStart())`** registers the bare executable for the current user on its first start; packages need nothing. `InstalledAppsEntry()` adds an entry in Windows' installed apps whose "Uninstall" removes it, as `MyApp.exe --spar-unregister` does.
- **`Notifications()`** lets C# (`INotifications.ShowAsync`) and the page (`notifications.show` from `@spar/app/sdk`) show one: a title, a body, an optional `Id` (at most 64 characters; the same id replaces it) and buttons. `OnNotification` gets the click's `Id`, `Button` and `IsFirstLaunch`; Spar has brought the main window forward.
- **Tests** start or relaunch the app with Spar's arguments and click the recorded notifications:

<!-- source: samples/Notebook.Tests/LaunchTests.cs -->
```csharp
        await app.RelaunchAsync(["--spar-link", "spar-notebook:page/groceries"], cancellationToken: Token);
        // …
        await app.Notifications.ClickAsync("export-groceries", NotebookLaunches.ShowInFolder, Token);
```
