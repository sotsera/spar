---
title: Test in Windows Sandbox
description: Run the end-to-end tests that need a real desktop, real input or a clean machine inside Windows Sandbox, with one command.
---

# Test in Windows Sandbox

Some checks of a desktop app cannot run on the machine you work on:
- **real input:** a real mouse click or key reaches whatever has the focus, so a test that types would type into your editor;
- **the desktop itself:** a notification-area icon leaves an entry in your Windows settings, and a test that restarts Explorer restarts yours;
- **a clean machine:** your machine already has the app's folders, its settings and a network.

[Windows Sandbox](https://learn.microsoft.com/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-overview) is a disposable Windows that starts in seconds and forgets everything when it closes. Spar runs the end-to-end tests you tag for it there, with one command, and reports each one as a test of your run.

## What you need

- Windows 11 Pro, Enterprise or Education, version 24H2 or later, with **Windows Sandbox** turned on in "Turn Windows features on or off" (it needs virtualization, which most PCs have on).
- An end-to-end test project, as a new app has (`MyApp.EndToEndTests`): the tests that start the published app as a user would, with `SparBlackBox`.

Nothing else is installed in the sandbox: Spar publishes your test project and your app with NativeAOT, copies them in, and brings back the results.

## Tag a test

A test that belongs in the sandbox carries xUnit's `Trait` with Spar's names, on the test or on its class:

| Trait | Where the test runs |
|---|---|
| `[Trait(SparSandbox.Lane, SparSandbox.UserSession)]` | In the sandbox's signed-in user session: windows, real mouse and keyboard, focus. |
| `[Trait(SparSandbox.Lane, SparSandbox.System)]` | As the sandbox's SYSTEM account, with no one signed in: no window can open. For checks of files, folders and the machine. |

This one is from the Notebook sample. In the user session, a real right click on a text field opens the Production app's own small menu and nothing else:

```csharp
[Trait(SparSandbox.Lane, SparSandbox.UserSession)]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class ProductionInputTests
{
    [Fact(Explicit = true)]
    public async Task A_text_fields_menu_has_only_Cut_Copy_Paste_and_Select_all_and_there_is_none_elsewhere()
    {
        await using var app = await SparBlackBox.LaunchAsync(Projects.Notebook, cancellationToken: Token);
        var search = app.Window.GetByRole(SparRole.Searchbox, new() { Name = "Search pages" });

        await search.ClickAsync(RealMouseButton.Right);
        var menu = await MenuAsync(app, TimeSpan.FromSeconds(5));
        await SparSandbox.SaveEvidenceAsync(app, "menu-text-field");
```

In an ordinary `dotnet test`, a tagged test is skipped, with the command that runs it as the reason. The Notebook also marks its sandbox tests `Explicit = true`, so an ordinary run leaves them out altogether, as a CI job that fails on skips needs; the sandbox run includes explicit tests.

Two helpers keep a record of what a test saw:
- `SparSandbox.SaveEvidenceAsync(app, "name")` saves the app's windows as UI Automation reads them (`name.uia.txt`) and a screenshot of the sandbox's screen (`name.png`);
- `SparSandbox.Note("…")` adds a timed line to `checks.txt`, for a number you want to keep, such as a time measured.

## Run them

From the end-to-end test project's folder, in PowerShell:

```powershell
$env:SPAR_SANDBOX = "run"
$env:SPAR_SANDBOX_DESKTOP = "allow"
dotnet test
```

- `SPAR_SANDBOX=run` builds the project, publishes it with NativeAOT for the sandbox, and adds one test class, `WindowsSandbox`, to the run: it starts one sandbox, runs the `System` tests, then the `UserSession` tests, and reports each as a test named `[System] …` or `[UserSession] …`, with the sandbox's outcome, message and output. A lane with no tagged test does not run. The tagged tests themselves show as skipped beside them: they ran in the sandbox.
- The user-session lane runs its tests one at a time, whatever their classes or collections: they share the sandbox's one desktop, foreground, mouse and keyboard, and two apps driven at once would take each other's clicks and keys. The `System` lane runs as xUnit's defaults say.
- `SPAR_SANDBOX_DESKTOP=allow` lets the user-session lane run. Its Sandbox window takes your desktop's foreground a few times while it starts, so set it when you are not typing elsewhere; without it, the user-session tests are reported as skipped and only the `System` lane runs.

A run takes a few minutes: the NativeAOT publication, a few seconds to start the sandbox, then your tests. Windows runs one sandbox at a time, so a run refuses to start while another sandbox is open. Close the window of a sandbox you started yourself first; Spar never closes one it did not start.

## The results

Everything comes back under `<results>/<test project>/sandbox-runs/<time>/`, where `<results>` is `artifacts/test-results/` in the folder of your `global.json` when it has an `artifacts` folder, otherwise `%TEMP%spar-test-results`; the variable `SPAR_TEST_RESULTS` names another folder (a full path):
- the sandbox's console, the xUnit reports (TRX and XML) and the logs of each lane;
- the `sandbox/` folder your tests wrote: the evidence they saved and `checks.txt`.

A failed test's message names its lane's folder, so its screenshot and dump are one click away.

## What the sandbox is and is not

- It has no network, no clipboard shared with your machine, no printers and no camera, so a test checks the app offline. It runs at 100 % scale on one screen.
- It is a fresh Windows each run, signed in as its own user: the app finds no folders, no settings and no WebView2 profile of yours, as on a new machine.
- It runs your tests' and your app's Production executables, published with NativeAOT, as your users get them.
- It is not on hosted CI runners, which have no Windows Sandbox: it is a check you run on your machine, before a release or after a change to input, windows or the notification area.
