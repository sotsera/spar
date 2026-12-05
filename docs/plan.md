# Spar v7 plan

Revised 2026-11-13 (second pass the same day, after the M0 spikes and the design discussions), corrected 2026-11-14 after a review of the spikes, and reviewed against the decision log on 2026-11-15, when M1 was split into four slices (decision "Plan and guidance review; M1 split"). Later the same day the test strategy was decided, the design sections moved to `docs/design/`, and budgets, a definition of done and a risk list were added (decisions "Test strategy: the app runs inside the test process" and "Plan split, additions and the M1a scope"). It replaces the first draft of 2026-11-12, which this repository's history does not hold. Evidence and reasons are in `docs/decisions.md`; surprising behaviours are in `docs/pitfalls.md`.

## Goal

Spar is a C# framework for desktop apps with a web frontend: WebView2 on Windows and WebKitGTK on Linux. The backend is C#, published by default as one NativeAOT executable on .NET 11. C# contracts generate the TypeScript client, so the frontend calls the backend through typed functions.

Spar is built for agents first: **an agent should be able to make a change, verify it, and know which build it is looking at.** People use the same tools.

The first real consumer is a SQL Server tool (monitor instances, compare databases, copy data with saved recipes). It is built as a separate app that uses Spar only through its packages.

## Inputs to this revision

- **M0 spikes** (`spikes/`, moving to `docs/evidence/`):
  - the compile pipeline (D1), MSBuild tasks, and IDE behaviour;
  - D8 automation, loopback, the React app, the desktop host;
  - serializers (benchmark and fuzzing), packaging, test frameworks, Aspire;
  - SqlClient (AOT, tool features, Linux), native services, CsWinRT, `.esproj`;
  - bridge streaming and push, contract syntax, TypeScript results and compiled contracts;
  - the Linux host, asset packing, OpenTelemetry.
- **The earlier v7 attempt** (`old/spar.v7`):
  - agent-first framing, and a settled-decisions table;
  - the three call outcomes, and "a request belongs to a document";
  - a test level that runs in a browser without the desktop host;
  - file-size limits, analyzer settings, and portable skills.
- **The WebView2 investigation runbook:** host milestones, a readiness message, the teardown checklist, failure recovery, and how to choose a diagnostic tool. The runbook is not in this repository. What the plan took from it is written out here (section 3 "Teardown" and "Failure recovery", section 5 "Required host tests", M4 "Performance budgets"), and this plan is the record (user, 2026-11-15).
- **External research:** .NET 11 MSBuild, the .NET skills catalogue and its evaluation format, Aspire 13, CsWinRT 3.0, and agent tooling in other UI frameworks.

## Settled decisions

Details and evidence in `docs/decisions.md`.

| Decision | Reason |
|---|---|
| Two desktop hosts from the start: Windows (WebView2) and Linux (WebKitGTK). The core is host-neutral; each host supplies its channel, transport, origin checks, automation and native services. | User decision. The Linux spike worked on both WebKitGTK APIs, and the SQL tool's data layer matched Windows on Linux. |
| NativeAOT by default. Per app, the author may publish on CoreCLR or accept their own AOT warnings. Spar's own code stays warning-free. Never fall back silently. | User decision. SqlClient is not AOT-clean (49–53 ILC diagnostics) but works with them accepted. |
| .NET 11 (SDK 11.0.100), C# 15. `InvariantGlobalization=true` by default, the NativeAOT default; an app turns it off in its own project file (+260,096 B on the minimal baseline app of `docs/evidence/sqlclient-aot`). SqlClient needs it off, so the SQL Server tool turns it off; Spar itself never does (user, 2026-11-14). | Current release; `closed` hierarchies; measured cost. |
| Plain `dotnet build`, `run`, `test` and `publish`, plus IDE builds, work without Spar tooling. The CLI build is the source of truth after external edits. | Agents and people use tools they know; neither IDE regenerates on external edits. |
| A source generator emits all contract C#: dispatch, catalog and serializers. A pre-compile step emits only the generated client. They share one analysis library, and a `DiagnosticAnalyzer` reports located diagnostics. | D1 and the IDE checks: live diagnostics with squiggles, no build needed first. |
| Wire serialization: generated `Utf8JsonReader`/`Utf8JsonWriter` code, with the fuzzing requirements (R0–R4). | Faster to read, 47% smaller than System.Text.Json metadata; at least as fast to write once tuned. |
| Spar build steps are compiled, thread-safe MSBuild tasks (`Runtime="NET"`). Checked by `docs/evidence/msbuild-task-analyzer` (SDK 11.0.100 = MSBuild 18.12.2): the task project references `Microsoft.Build.TaskAuthoring.Analyzer` 18.13.0 (`PrivateAssets="all"`; it runs, about 35 ms, no build-time difference) with Framework and Utilities.Core 18.12.2 as compile-only references. Tasks take the full thread-safe shape now: `[MSBuildMultiThreadableTask]`, `IMultiThreadableTask`, and a `TaskEnvironment` constructor. Under `-mt` only tasks with the attribute stay in-process (32 projects: 255–262 ms against 474–514 ms with `-m:8`); others move to TaskHost processes. The analyzer misses static mutable state, so that stays a review and test rule; its code fixes are not shipped. Its option and four severity raises (MSBuildTask0001, 0009, 0011 and 0013 to warning) are agreed and in the root `.editorconfig` (user, 2026-11-14). `TaskHostFactory` is used only in Spar's own checkout. Variant builds run in-proc through the `MSBuild` task, with per-variant `obj`/`bin`, `RemoveProperties`, and a cross-process lock. | Measured: 7–30 ms warm steps; in-proc variants 1.6–2.2 s faster than `Exec` per call. |
| One `SparVariant` property selects the build variant: `Production`, `Development` or `Test`. Debug builds `Development`, Release builds `Production`, and a test project builds its referenced app as `Test` (the test-host hook, page automation, the UI-thread stall probe) whatever its configuration; `SparVariant` can still be set explicitly. `Test` replaces `DesktopTest` and the spikes' `ManagedTest`, and `Editor` is dropped (decisions "Test strategy: the app runs inside the test process" and "Polished sample apps: a Markdown notebook; the test variant"). In this plan "Debug" means the `Development` variant and "Release" the `Production` variant. | The earlier mode-flag matrix was the main source of fragility. |
| A call has three outcomes: success, a declared typed error, or **outcome unknown**. Cancellation is reported only when the backend confirms it. No automatic retries; subscriptions resume only when their contract allows it. | A lost reply must never be read as "didn't happen". |
| Results are opaque in TypeScript: `await cmd(req).match({ success, errors, failure? })` or `unwrap()`. `failure` is a function (every failure) or an object by `CallError` kind (only those kinds). Other failures go to the app-wide interceptor `onFailure`, and `match` returns `undefined` for them. `unwrap` throws and never reaches the interceptor. `observe` sees every failure. Neither hook can retry or change a result (2026-11-14). | User decision; checked with `tsc` and both language servers. |
| One DI scope per command, from Microsoft DI (`Microsoft.Extensions.DependencyInjection`; user decision 2026-11-14, +0.3–0.9 MB in AOT). Every request belongs to one document, with sender checks. On navigation or close, stop admitting work, cancel, and drop late replies. | Proven in every spike. |
| The desktop origin is `https://app.localhost` on Windows and `spar://app/` on Linux, the same for every app, and never changes between versions. | User decision. `.local` added about 2 s per load after a network change; `app.localhost` loaded in 54 ms and needs no name resolution. The profile is already per app, so one name for every app mixes no data. |
| Tests run the app's own `Program.cs` inside the test process, with service overrides as ordinary DI code and one of three surfaces in front of the backend: none, a browser over loopback, or the app's real window. A launched executable is used only for the Production binary as a black box and for behaviour across processes (section 5). | User decision (2026-11-15). `docs/evidence/test-host`: 0.2–0.6 ms command-level starts; real windows in the test process on both OSes under CoreCLR and NativeAOT, with nothing leaked. |
| Isolated data and WebView profiles per test run, under `artifacts/`. Wait for the browser to exit before reusing or deleting a profile. | Repeatable tests; the browser sometimes takes about 6.5 s to exit. |

## Open questions

| Question | State, and where it is answered |
|---|---|
| Bridge transport per host. | Leaning, and the working design of section 2c: `postMessage` for everything on Windows; the script message handler plus `evaluate_javascript` on Linux; `fetch` unary plus one channel per document on loopback. Confirmed on the real hosts in M1b, M1c and M1d. |
| The remaining test points: trusted input in the in-process window, profiles for window tests (a shared environment with InPrivate controllers, or a folder per test), streams and cancellation through the typed test client, the black-box data root, where page tests run, and issues D to K. | The strategy is decided (section 5). Each remaining point is decided with the user when its slice reaches it (section 5, "Open issues"), with a spike where needed. Includes the performance regression suites (user, 2026-11-14): BenchmarkDotNet for runtime hot paths and a build-timing suite against stored baselines; which run in CI, and how noise is handled, is issue K. |
| API design for native features (tray, custom title bar, close to tray, placement, file open and save, folder picker, drag and drop, clipboard, print and print to PDF, keyboard shortcuts, single instance, resource usage; notifications later): as easy and pleasant as possible in C# and TypeScript. | User requirement (2026-11-14). Principles and first ideas in section 3, "Native services". Designed with the user one feature at a time, each with a compiled example in `docs/app-model.md` before implementation. |
| Agent devtools scope (Linux has no CDP), and CLI against MCP. | M2 evaluation. |
| CI: GitHub Actions (user, 2026-11-15; decision "CI on GitHub Actions; the first slice"). The workflow is in `.github/workflows/ci.yml`. Settled: every action is pinned to a commit SHA; the Windows window tests and black-box tests run on the hosted Windows runner (its `tests` and `aot` lanes), and the checks that need a desktop session run in Windows Sandbox, which hosted runners lack (`tests/Spar.SandboxTests`, local); the `linux-window` job runs the Linux window tests on both lanes and the black-box tests in the container of `eng/linux-ci/Dockerfile`, green at `308364a` (decision "M1c budgets measured at the exit"). The Linux job runs as two parts, window tests and black-box tests (decision "The Linux CI job in two parts"): 6.8 and 9.4 minutes at `a20c1e2`, from 18 in one job. | Done. |
| arm64: `win-arm64` and `linux-arm64` are mapped by `SparPlatforms`, but no spike ran on arm64. | Decide in M4 whether arm64 is qualified or documented as untested. |
| The two-stage close: a close request with page and backend guards before teardown, and an automated mode that skips prompts for tests and agents. The dialog and window decisions already rely on it. | Adopted from the research review (user, 2026-11-15). Designed with the user at the start of M1b, with a compiled example in `docs/app-model.md` first. |
| Where Spar's packages are published, with what version scheme and release steps. The SQL Server tool lives in its own repository and uses Spar through packages only; M1a's package-only consumer test uses an isolated local feed. | Needed by M3. Not discussed yet. |
| The minimum Windows version. The README names Windows 11, screen-capture protection mentions Windows 10 2004, and no spike ran on Windows 10. | Decided provisionally (user, 2026-11-17): Windows 10 22H2, build 19045; older gets the start-up message and exit 7, and Windows 11 features are detected at run time. Built in M1b step 2 (decision "Start-up: prerequisites, single instance and theme"). M4 confirms it on a real Windows 10 22H2. |
| Upgrades and data migration: how an installed app moves to a new version: the version of its settings and data folders and their migration, the web engine profile after an app update, what a downgrade does, and how a failed migration is reported. | Not discussed yet. Needed before the distribution decision in M4; the settings-files decision at the start of M3 is the first to depend on it. |
| C# Hot Reload: applied in 0.9–3.9 s in the spikes; contract changes restart. | M1d. |
| A Spar-owned minimal OTLP exporter. | Parked. |
| Topics from the review of earlier versions and Tauri that are not in a milestone yet: the items marked "Discuss" or "Later" there, and the "Adopt" items for M2 to M4 (devtools rules, child-process handling, settings files, delivery). | `docs/research-review.md`. The items it marks "Adopt (M1)" are in the M1 slices (user, 2026-11-15); the others move into this plan when their milestone starts. |

## Design

The design is in one file per area under `docs/design/` (user, 2026-11-15; decision "Plan split, additions and the M1a scope"). Section numbers are global: "section 3c" or "plan section 3c" in this plan, a design file, a skill or an earlier entry of `docs/decisions.md` means the heading of that number in the file below. Load only the file a task needs.

| Section | Topic | File |
|---|---|---|
| 1 | Build and packaging | [`docs/design/build.md`](design/build.md) |
| 2 | Contracts and the generated client | [`docs/design/contracts.md`](design/contracts.md) |
| 2b | TypeScript SDK (`src/Spar.Client`) | [`docs/design/contracts.md`](design/contracts.md) |
| 2c | Bridge protocol | [`docs/design/bridge.md`](design/bridge.md) |
| 3 | Desktop hosts: Windows (WebView2) and Linux (WebKitGTK) | [`docs/design/hosts.md`](design/hosts.md) |
| 3b | Page security: navigation lock, Content Security Policy and response headers | [`docs/design/security.md`](design/security.md) |
| 3c | Security defaults and overrides | [`docs/design/security.md`](design/security.md) |
| 3d | Light and dark theme without flicker | [`docs/design/theme.md`](design/theme.md) |
| 4 | Development loop | [`docs/design/dev-loop.md`](design/dev-loop.md) |
| 5 | Testing | [`docs/design/testing.md`](design/testing.md) |
| 6 | Agent facilities | [`docs/design/agents.md`](design/agents.md) |
| 6b | Observability: optional OpenTelemetry, backend and client | [`docs/design/agents.md`](design/agents.md) |
| 7 | Repository and guidance | [`docs/design/repository.md`](design/repository.md) |

## Milestones

### Checks that need the user at the PC

Agents run nothing here unattended: each check needs the user present, real hardware, sound, or a change to the user's own settings. **Real input** (mouse, keyboard, drag and drop, focus) is not a hard requirement (user, 2026-11-14): it may be simulated or driven in Windows Sandbox, a Linux container or VM, or WSL, or on the user's desktop through computer use after asking whether they are using the monitor. Rows that need only real input can move out of this table once one of those routes covers them. Run them together when the user is at the computer, record the results in `docs/decisions.md`, and remove the item.

| Check | Why a person is needed | Source |
|---|---|---|
| Narrator (and NVDA if installed) on the page-drawn title bar and a sample page | Speech plays on the speakers; listening is the check | `docs/evidence/windows-sandbox-checks` |
| Title bar at 125 %, 150 % and 200 %, a DPI change while open, and two monitors at different scales | Needs the user's display scaling; Windows Sandbox follows the host monitor | `docs/evidence/windows-titlebar`, `docs/evidence/windows-sandbox-checks` |
| The custom frame's drop shadow and DWM hover visuals on native buttons | Visual judgement on the real desktop; the Sandbox shows no shadow | `docs/evidence/windows-titlebar` |
| Real webcam and microphone on WebView2: the Windows privacy prompt for unpackaged apps, allow, deny, and turning the camera off from the app | A real device and the user's privacy prompt | plan 3b, `docs/evidence/csp-navigation` |
| Real webcam and microphone on WebKitGTK and the camera portal | Same, on Linux | plan 3b |
| A light Windows theme and a real system theme switch (`WM_SETTINGCHANGE`), now on the Windows host: the window colour and the title bar follow the switch, and the page follows through the profile's Auto scheme (built in M1b step 2, not run) | Changes the user's theme | plan 3d, `docs/evidence/m1b-startup.md` |
| Wayland input under WSLg: dragging the page-drawn title bar, double-click, edge resize, on GTK4 | Only real mouse input works on WSLg Wayland | `docs/evidence/linux-integration` |
| Dropping files from Explorer or a Linux file manager onto the page | Real drag and drop: window tests drop through the DevTools protocol on Windows (which skips the OLE target) and an XDND source of their own on Linux, so a real Explorer or file-manager drag onto a drop area, and one outside every area (refused), is still unseen (built in M3c) | `docs/evidence/linux-integration`, `docs/evidence/m3c-files-clipboard-credentials.md` |
| Visual Studio and VS Code: CSP analyzer squiggles as you type (contract diagnostics checked 2026-11-16 on an app from packages, decision "Squiggles in both windows; ReSharper's code analysis hides them in Visual Studio"; the Notebook too, once it named `Spar.Sdk`, decision "The repository's projects name Spar.Sdk"). In VS Code also: completion popups, the lightbulb fixes, rename preview, the TypeScript Native Preview extension, read-only generated packages. In both: go-to-definition from a page's call (`orders.place`) into the C# command, through the generated `.d.ts.map` (checked through `tsserver` only) | Interactive editor UI | decisions "Opaque results in TypeScript", "Declaration maps and the contract snapshot", plan 3b |
| Visual Studio's Dependencies node for a test project that names its app with `SparTestedApplication`: the app listed under Projects, and the reference's properties shown | Interactive IDE UI | decision "SparTestedApplication: the test project names its app" |
| The Notebook sample's look and feel in both themes: layout, type, colours, the dialogs and the conflict banner (screenshots in `docs/evidence/m1a-notebook-page/`) | Visual judgement of polish | decision "Notebook page and the frontend build" |
| Notifications as they appear on screen (Windows toast or balloon, Linux) | Visual, and they reach the user's desktop | research review, M3 |
| On a real Linux desktop, if one is available: GNOME and KDE tray hosts, a real GPU, HiDPI, IME | Hardware and desktops not reachable from WSLg | `docs/evidence/linux-wsl-desktop`, `docs/evidence/linux-integration` |
| The notification-area icon on the user's own taskbar at 125 %, 150 % and 200 % and after a scale change while running (sharpness, size), and close to tray with the user's own Windows settings | Needs the user's display scaling and taskbar; the Sandbox stays at 96 DPI, and an icon on the user's desktop leaves an entry under "Other system tray icons", which a Development build then removes | `docs/evidence/m3e-menus-dialogs.md` (step 5) |
| The start-up error dialogs (task dialog and message box) at 125 %, 150 % and 200 %, and across monitors with different scales | Needs the user's display scaling; the Sandbox stays at 96 DPI | `docs/evidence/startup-prerequisites` |
| Narrator reading the start-up error dialog | Speech plays on the speakers | `docs/evidence/startup-prerequisites` |
| The start-up dialog's link and download button opening Microsoft's WebView2 page | Needs a connected PC; the Sandbox guest had no network | `docs/evidence/startup-prerequisites` |
| On a real GNOME or KDE desktop: the GTK and kdialog start-up messages, Orca, a critical notification staying until dismissed, the journal entry after a `.desktop` launch | Desktops not reachable from WSL or Docker | `docs/evidence/startup-prerequisites` |
| On a real Linux desktop, the M1c step 2 start-up (built, run only under Xvfb): a relaunch from the launcher bringing the running window to the front with its activation token; the theme following the desktop's dark-style switch through the Settings portal, with no wrong frame; the software-GPU check choosing acceleration on a real GPU (the log's "Hardware acceleration Auto: on") and the start-up messages under Wayland | Real desktops, a real GPU and the user's own appearance setting | decision "Linux start-up: prerequisites, single instance, theme and the software-GPU default" |
| Task Manager's app-group "Memory" total against the reported app total | Visual comparison on the user's desktop | `docs/evidence/resource-usage` |
| GNOME and KDE System Monitor "Memory" against the Linux app total | Real desktops not reachable from WSL | `docs/evidence/resource-usage` |
| On a real GNOME or KDE desktop with the Linux host's opt-ins: `AllowPagePicker()`'s file chooser (through the desktop's portal), an `AllowDownloads()` download saved to the Downloads folder, `AllowContextMenu()`'s full menu, and Inspect Element opening the inspector with `AllowDevTools()` | Desktop portals and real menus not reachable from WSL's Xvfb, where the picker fell back to GTK's own dialog, no download was written and the inspector was not seen to open | `docs/evidence/m1c-security-defaults.md` |
| The "Wait / Reload page" and "Wait / Close anyway" dialogs over a hung page on the real desktop, a real click into a hung page, and the unowned "Keep waiting / Exit now" prompt coming to the front after the window closed (built in M1b step 3; pressed only by `TDM_CLICK_BUTTON` so far, `docs/evidence/m1b-hangs.md`) | Visual judgement, and the focus and input behaviour on the user's own desktop | `docs/evidence/page-heartbeat`, `docs/evidence/m1b-hangs.md` |
| A relaunch from Explorer, a shortcut and a file association bringing the running window to the front; the same user in a second session (Remote Desktop) | Real foreground rules exist only on the user's desktop (Windows Sandbox grants the foreground to every process), and a second session is the user's | `docs/evidence/windows-single-instance` |
| Focus on the real desktop: typing right after a click on the taskbar button, after the hung-page dialog and after a restore from the taskbar; an IME's candidate window after the window moved (built in M1b step 6, checked with real input in Windows Sandbox only, `docs/evidence/m1b-host-details.md`) | Real foreground rules exist only on the user's desktop (Windows Sandbox grants the foreground more freely), and an IME is the user's own setting | `docs/evidence/m1b-host-details.md` |
| Sleep and resume, lock and session switch with a page open, where Windows Sandbox or a Linux VM cannot cover them (decision "Power and session events") | Puts the user's machine to sleep or locks it | `docs/evidence/page-heartbeat` |
| Windows Sandbox's user-session lane: `SPAR_SANDBOX_DESKTOP=allow dotnet test --project tests/Spar.SandboxTests` (the Production input checks, focus and the close dialogs with real input, the clean offline first run, the sign-out; built in M1b step 8c, about 2.5 minutes, three `wsb connect`s). Run five times on 2026-11-19 (30 of 32 in the last two); **next: one run for the sign-out after the session-end fixes and the close confirmation after its change, and M3c's clipboard and file-dialog tests (`Sandbox/NativeServicesTests.cs`); its SYSTEM lane gained the Credential Manager test** | The Sandbox client window took this desktop's foreground 3–7 times per run before the runner minimized it, and keys typed then go to the guest; the user allows each run | decision "Step 8c's shape: the Windows Sandbox runner", `docs/evidence/m1b-sandbox.md` |
| What the M1d exit's checks left of the page side of start-up (decision "The checks at the PC at the M1d exit": the warm starts, the splash around a held first render, `setColorScheme` and, after decision "The IDE and theme checks after the M1d follow-ups", the other Windows theme passed; after decision "The cold start after a reboot", the first start after a reboot was too fast for the mark): on a real Linux machine with a GPU and a native driver (WSLg cannot give WebKit one: decision "The splash on WSLg's display; a GPU needs a real Linux machine") whether WebKitGTK animates the mark through a long task (open; it does not block M1d, decision "The Linux GPU check does not block M1d") | A real Linux machine | decisions "The page side of start-up (implementation record; choices for review; 2026-11-22)", "The checks at the PC at the M1d exit", `docs/evidence/m1d-page-startup.md` |
| `spar dev` on the user's own desktop (not `--private`): after `spar reload` the new window opens in the previous one's place and size and does not take the focus from the window being typed in; a maximized window; Ctrl+C in `spar dev`'s terminal ending the app without a dialog; the IDE building the project while `spar dev` runs | Windows and the focus on the user's desktop; the smoke runs used a private desktop | `docs/evidence/m2b-spar-dev.md`; run with the user 2026-11-26, all four passed after two fixes (decision "M2b: the checks at the PC"); a maximized window comes back maximized without the focus (decision "A restarted maximized window comes back maximized, without the focus") |
| M3f's power events on the user's own Windows machine: real sleep and wake (`Suspending` and `Resumed` with the page open, `KeepAwake` holding off idle sleep but not a sleep the user asks for), and Modern Standby if the machine has it | Puts the user's machine to sleep; the Sandbox has no sleep state | decision "M3f: the system-services spike's proposals", `spikes/system-services/RESULTS.md` |
| M3f's printing on Windows: `print.show()` and `window.print()` with a real printer or "Microsoft Print to PDF", the answer after printing and after Cancel, and the printed page against the screen (the Notebook's Ctrl+P prints the page's preview alone) | A printer and the user's own choice in the dialog; the Sandbox has no printer | decision "M3f: the system-services spike's proposals" |
| On a real Linux desktop: M3f's print dialog through the portal (accepted and cancelled), which idle inhibitor (logind's `idle` or the portal's `Inhibit`) GNOME and KDE honour for `KeepAwake`, real sleep and lock through logind, and a dock's badge and progress (the Unity `LauncherEntry` signal) | A desktop session with a portal, logind and a dock, not reachable from the CI image or WSL | decision "M3f: the system-services spike's proposals" |
| M3f's drawn taskbar badge at 125 %, 150 % and 200 %, and a metered connection reported as metered | Needs the user's display scaling and a connection the user marks metered | decision "M3f: the system-services spike's proposals" |
| The M4a Flatpak on a real GNOME or KDE desktop (installed from the bundle with `flatpak install --user`, then removed): the menu entry and its icon, the window under Wayland, the tray icon through the sandbox's `StatusNotifierItem-2-1` name, "show in folder" through the file manager, open and save dialogs through the portal, the Settings portal's theme, logind's sleep and lock signals, a software centre's page from the metainfo | Desktops, portals and a tray host not reachable from a container; the container run had no portal, no tray and no system bus for the app | `docs/evidence/m4a-flatpak.md` |
| The M4a exit's signing with the user's own code-signing certificate or Trusted Signing account: `SparSignCommand` with `signtool` or `dotnet sign`, the Notebook's `exe`, `msix` and `msi` signed, the signature and its timestamp checked (`Get-AuthenticodeSignature`), and the MSIX installed where the certificate's root is trusted without adding it by hand | The certificate or the account and its credentials are the user's; the runs so far used a certificate made for the run | `docs/evidence/m4a-exit.md` |
| M4b on a real GNOME or KDE desktop, with the Notebook's deb, Flatpak and bare executable (its menu entry and icon after its first start): a `spar-notebook:` link from a browser and a `.md` file from the file manager's "Open with", running and not; the desktop's own notification server (the toast's look, the "Show in folder" button, the folder shown by the file manager); the activation token bringing the window forward; the Flatpak's exports | Desktops, their notification servers and file managers not reachable from a container, where dunst, the GTK portal and xdotool stood in | `docs/evidence/m4b-exit.md` |

### Definition of done

A feature is done when every item that applies to it is true (user, 2026-11-15; decision "Plan split, additions and the M1a scope"):
- **Decided:** the decision is in `docs/decisions.md` (a user decision where this plan says so), and the plan and its design file agree with it.
- **Shown:** a public API has a compiled example in `docs/app-model.md`, and its check passes.
- **Tested** at the levels of section 5 that can show its failures: at least a unit or command test; a browser test for page-facing behaviour; a window test on both hosts for host behaviour; the NativeAOT lane passes. A feature that exists on one host only says so in the plan.
- **Safe:** its security default follows section 3c, with the C# opt-in and its documentation for anything a default blocks.
- **Documented:** the user-facing page (plain Markdown, compiled examples), the skill that covers the area, and new pitfalls.
- **Checked by a person, where needed:** rows in "Checks that need the user at the PC" for what an agent cannot run.
- **Measured:** the budgets it touches are measured (below), and the evidence file records the environment, commands, numbers and what was not verified.
- **Clean:** no warnings, no suppressions without the user's agreement, and `eng/check-size.cs` passes.

### Provisional budgets

Checked at each M1 slice exit from the first slice on, instead of first in M4 (user, 2026-11-15). The numbers come from the spikes, with headroom; each slice measures them with the protocol of M4 (release builds, medians and ranges). A budget missed at an exit is recorded with its cause, then fixed or changed with the user's agreement, never passed silently. M4 replaces them with measured budgets.

| Measure | Budget | Spike value | First checked |
|---|---|---|---|
| No-op build of the Notebook sample | ≤ 1.5 s | 0.4–1.2 s (decisions "D1: Compilation pipeline" and "Package-only consumer"); measured at the M1d exit, Debug with the MSBuild server warm, the frontend steps skipped: Windows 1.32 s (1.29–1.35, n = 10), Linux 0.48 s (0.42–1.46, n = 10); isolated 9.54 s and 2.13 s (decision "M1d budgets measured at the exit") | M1a; with the frontend step in M1d (about 0.86 s with an incremental target) |
| Command test: app start, median | ≤ 2 ms | 0.2–0.6 ms (`docs/evidence/test-host`); measured in M1a, Windows Release: 0.20–0.24 ms CoreCLR, 0.14–0.20 ms NativeAOT (decision "M1a budgets measured; the NativeAOT lane builds into bin/aot"); at the M1d exit: Windows 0.86–0.90 ms CoreCLR, 0.71–0.76 ms NativeAOT, Linux 0.44 and 0.29 ms (decision "M1d budgets measured at the exit"; the M1a commit measures the same on Windows today) | M1a |
| Browser test: app, context and journey, median | ≤ 250 ms | 97–144 ms (`docs/evidence/test-host`); measured in M1a, Windows Release: 122–137 ms on the WireShapes page (same decision); at the M1d exit: **Windows 247.80 ms and 250.33 ms, at the budget and over it by 0.33 ms in one of two runs**, the M1a commit measuring 244–250 ms today, so this machine's change after 2026-11-16, not the code; Linux 64.88 ms (decision "M1d budgets measured at the exit") | M1a |
| NativeAOT console harness (dispatch, serializers, codec, bridge session) | ≤ 4 MB (3 MB until 2026-11-16, 3.5 MB until 2026-11-29) | 2.24 MB with generated serializers (decision "D1: Compilation pipeline"); 3.10 MB measured in M1a (decision "Console harness built; its budget raised to 3.5 MB; lone surrogates on read"); at the M1d exit 3,259,904 B (Windows) and 3,430,832 B (Linux) (decision "M1d budgets measured at the exit"); at M3e step 3 3,510,784 B (Windows; decision "The console harness's budget raised to 4 MB"); at M3e step 5 3,550,720 B (Windows) | M1a |
| Small unary round trip over loopback, median | ≤ 2 ms | 0.7 ms (decision "Bridge streaming, cancellation and push"); measured in M1a, Windows Release: 0.70 ms, timed by the page (same decision); at the M1d exit: Windows 1.20 and 1.30 ms, Linux 0.80 ms (decision "M1d budgets measured at the exit") | M1a |
| Notebook NativeAOT executable, Windows / Linux; from M2d without its OpenTelemetry layer, which has its own line below | ≤ 6 MB (5 MB until 2026-11-17) / ≤ 8 MB | 3.68 MB (`docs/evidence/react`) / 6.9 MB (`docs/evidence/linux-desktop`); 4.77 MB measured after M1b step 5 (decision "Security defaults' choices accepted"); 5.24 MB (5,237,248 B) at the M1b exit (decision "M1b budgets measured at the exit") / 5.14 MB (5,141,248 B) at the M1c exit (decision "M1c budgets measured at the exit"); at the M1d exit 5,279,744 B / 5,186,848 B (decision "M1d budgets measured at the exit"); at M2d, without the layer, 5,308,416 B / 5,220,048 B (decision "The OpenTelemetry layer's budget line") | M1b / M1c |
| The OpenTelemetry layer's cost on the Notebook's NativeAOT executable, Windows / Linux; its page chunk | ≤ +7 MB / ≤ +7 MB on the executable; the chunk ≤ 25 KB gzip (decision "The OpenTelemetry layer's budget line"; accepted without a number until 2026-11-26) | About +4.3 MB for an app that already uses HTTPS, 27 KB gzip for the chunk (decision "Optional OpenTelemetry layer"); measured at M2d: 5,308,416 → 11,263,488 B (+5,955,072) / 5,220,048 → 11,494,184 B (+6,274,136), the Notebook having no HTTPS stack before; the chunk 66,808 B minified, 20,471 B gzip, 18,041 B Brotli, loaded lazily (decision "M2d: the optional OpenTelemetry layer, client telemetry and Aspire (implementation record; choices for review; 2026-11-26)") | M2d |
| Launch to `ui-ready`, warm, Release, Windows / Linux GTK4 | ≤ 400 ms / ≤ 350 ms | 261–370 ms (`docs/evidence/react`); measured at the M1b exit, WindowHost's Production NativeAOT executable from the process's start, profile reused: 359.5 ms (338.1–390.2) and 375.7 ms (346.8–430.2) in two runs of 10 (same decision) / 271–292 ms under Xvfb (`docs/evidence/linux-desktop`); measured at the M1c exit the same way under a private Xvfb in WSL: 220.9 ms (195.3–229.5) and 213.2 ms (205.2–231.5) in two runs of 10 (decision "M1c budgets measured at the exit"), which included about 70 ms of the desktop portal's start; with the black box starting it first, as a desktop has it running: 146.2 and 153.1 ms (decision "The Notebook's Linux launch: the portal started inside the launch"); at the M1d exit: Windows 319.5 ms (300.7–398.4) and 302.1 ms (292.6–326.2), Linux 152.4 and 151.4 ms, each n = 10 (decision "M1d budgets measured at the exit") | M1b / M1c |
| Small unary round trip on the desktop bridge, median | ≤ 1 ms | 0.2 ms (WebView2), 0.20–0.29 ms (WebKitGTK); measured at the M1b exit, timed by the page: 0.10 ms, p95 0.20 ms, at the page timer's 0.1 ms resolution (same decision); at the M1c exit, Linux: 0.00 ms, p95 1.00 ms, at WebKitGTK's 1 ms page timer, mean 0.25–0.29 ms (decision "M1c budgets measured at the exit"); at the M1d exit the same: Windows 0.10 ms (p95 0.20), Linux 0.00 ms (p95 1.00, mean 0.285–0.310 ms) (decision "M1d budgets measured at the exit") | M1b / M1c |
| App process working set, Windows, NativeAOT | ≤ 60 MB | 37 MB (`docs/evidence/react`); measured at the M1b exit: 42.3 MB (39.8–42.5) 2 s after `ui-ready`, about 358 MB with the browser's processes (same decision); at the M1d exit 45.8 and 45.9 MB, about 374 MB with the browser's processes (decision "M1d budgets measured at the exit") | M1b |
| Window test: open, journey and close, median, Windows / Linux | ≤ 700 ms / ≤ 500 ms | 466–472 ms / 297–301 ms (`docs/evidence/test-host`); measured in M1b step 8a, Windows, 8-step journey: 306 ms CoreCLR, 298 ms NativeAOT (decision "Window tests on Windows (implementation record; choices for review)"); at the M1c exit, Linux: 189.8 ms CoreCLR, 189.4 ms NativeAOT (decision "M1c budgets measured at the exit"); at the M1d exit: Windows 304.3 ms CoreCLR, 294.8 ms NativeAOT, Linux 239.5 and 229.3 ms (decision "M1d budgets measured at the exit") | M1b / M1c |
| Total memory with the web engine, Linux GTK4 (PSS) | recorded, no budget yet | 413–426 MB (`docs/evidence/linux-desktop`); measured at the M1c exit: WindowHost's Production NativeAOT executable with its WebKit processes, 2 s after `ui-ready`, 200.0 MB (199.8–202.8, n = 10); the Notebook 233.2 MB (decision "M1c budgets measured at the exit"); at the M1d exit 199.2 MB (198.9–201.7, n = 10) (decision "M1d budgets measured at the exit") | M1c |
| Hot Reload of a method body applied | ≤ 4 s | 0.9–3.9 s; measured in M1d step 3: 0.07–2.7 s (decision "dotnet watch and Hot Reload (implementation record; choices for review)"); at the M1d exit, the Notebook under `dotnet watch`, from the write to "changes applied": **Windows, the first edit of a session 4.70 s (1.13–4.86, n = 4), over the budget in 3 of 4** (written about 2 s after the session was ready; the first update waits for `dotnet watch`'s work after its start), later edits 0.12 s (0.07–0.21, n = 12); a new app from packages, first edit 0.85 s (0.84–0.86, n = 3); Linux, first edit 2.93 s (2.58–3.34, n = 4), later 0.11 s (0.06–0.20, n = 12) (decision "M1d budgets measured at the exit"); read on a new app from packages, the Notebook's figure recorded beside it (decision "M1d exit's budgets and the CI workflow") | M1d |
| 100,000 stream rows over loopback, Release, median, Windows / Linux | ≤ 1 s | the spike's 100k rows in about 160 ms on WebView2 (plan section 2c); measured at M3a: 294.50 ms (287.40–330.70) / 506.20 ms (467.20–565.10), n = 5 (decisions "M3a: streams and subscriptions" and "M3a's choices accepted") | M3a |
| 20,000 subscription events a second over loopback, Release | all delivered | the spike's 20,000 push events a second delivered (plan section 2c); measured at M3a: all delivered, the last 1,027.20 ms / 1,008.80 ms after an offer spread over one second, n = 3 (same decisions) | M3a |
| 100,000 stream rows on the desktop bridge, Release, median, Windows / Linux | ≤ 200 ms / ≤ 400 ms | the spike's 100k rows in about 160 ms on WebView2 (plan section 2c); measured at M3a in WindowHost's window: WebView2 66.80 ms (65.70–80.70) CoreCLR, 64.70 ms (64.00–94.90) NativeAOT / WebKitGTK 184.00 ms (169.00–187.00) CoreCLR, 136.00 ms (131.00–139.00) NativeAOT, n = 5 (decisions "Stream budgets on the desktop bridges" and "Desktop stream budgets added") | M3a |
| 20,000 subscription events a second on the desktop bridge, Release, Windows / Linux | all delivered | measured at M3a: all delivered on both hosts and both lanes, the last 1,008–1,022 ms after an offer spread over one second, n = 3 (same decisions) | M3a |
| A 12 MB `SparBlob` handle read by the page on the desktop bridge, Release, median, Windows / Linux | ≤ 150 ms | the binary-data spike's origin read: 70.7 ms / 31 ms; measured at M3b in WindowHost's window: WebView2 70.90 ms (67.40–80.70) CoreCLR, 67.60 ms (66.40–69.00) NativeAOT / WebKitGTK 34.00 ms (29.00–35.00) NativeAOT, n = 5 (decision "M3b's decide-first questions", item 5) | M3b |
| A second window's first frame after `windows.open`, Release, median, Windows / Linux | ≤ 150 ms / ≤ 300 ms | the windows spike's probe (CoreCLR): 59.2 ms (54–68) / 158.5 ms (128–195) under Xvfb (`docs/evidence/windows/RESULTS.md`; decision "The window design, from the windows spike"); measured at M3d in WindowHost's test window, from the opener's `windows.open` to the note's first frame, n = 21 a run, three runs a lane (`BudgetTests`, `docs/evidence/m3d-windows.md`): **Windows 112.20–115.90 ms CoreCLR, 112.40–114.70 ms NativeAOT, p95 at most 128.80 ms; Linux 96–99 ms CoreCLR, 95–97 ms NativeAOT, p95 at most 112 ms**, under Xvfb with software rendering. Met on both. A test window on Windows has an InPrivate controller of its own, which an app's window does not; the Production executable on the app's profile is not measured | M3d |
| A context menu shown after the page's `menus.show`, median, Windows / Linux | ≤ 50 ms | the menus-tray spike: 14.7 ms with the focus moved first (2 of 10 runs about 0.4 s) / about 8 ms (`docs/evidence/menus-tray/RESULTS.md`; decision "The menus and tray design, from the menus-tray spike"); measured at M3e step 2 from a real right click to the menu shown, 10 runs each (`docs/evidence/m3e-menus-dialogs.md`): **Windows 36.0 ms and 35.1 ms** (Windows Sandbox, WindowHost's Production NativeAOT executable; 35.6 ms at step 5), **Linux 9.6 ms and 6.7 ms** (the bridge probe's Production build under Xvfb), every run within the budget. Met on both | M3e |
| A page saved as an A4 PDF through `print.toPdf()` in WindowHost's window, median, Windows / Linux | recorded, no budget yet | the system-services spike: 48–200 ms / 53–59 ms with no dialog (decision "M3f: the system-services spike's proposals"); recorded at M3f in Debug CoreCLR, the test's save dialog and the grant's write included: 124.6 ms (108.7–197.6) / 180.9 ms (143.6–202.6), n = 10 (`docs/evidence/m3f-system-diagnostics.md`) | M3f |
| One resource-usage sample, Windows (the app process) / Linux (the app process and its WebKit processes) | recorded, no budget yet | the resource-usage spike: 2.5 µs for five WebView2 processes, 4.6 µs for seven on Linux (`docs/evidence/resource-usage`); recorded at M3f in Debug CoreCLR: 0.2 µs / 2.9 µs (two WebKit processes) | M3f |

### Risks

The biggest risks, each with what retires it. Update the table when a risk is retired or a new one appears.

| Risk | Why it matters | Retired by |
|---|---|---|
| Visual Studio shows no squiggle for a generator diagnostic (seen in the spike) | Contract mistakes would surface only at build time in one IDE | Retired: Visual Studio draws Spar's squiggles; ReSharper's code analysis hides every referenced analyzer's (decision "Squiggles in both windows; ReSharper's code analysis hides them in Visual Studio") |
| In-process window tests cannot drive trusted input, or isolate profiles cheaply | Levels 5 and 7 would need more launched executables, slower and with no replacements | Retired on Windows: the Window surface drives trusted input in InPrivate windows on one shared browser per test process, about 300 ms per test (M1b step 8a); Linux in M1c |
| A native engine abort ends the whole test process | One broken environment loses every result of a run | The engine prerequisite check before the first window test, and window tests as their own run (M1b, M1c) |
| Variant and incremental builds turn fragile or slow, in the IDE or under `-mt` | The earlier mode-flag matrix was the main source of fragility | `Spar.BuildTests` and the no-op budget from M1a |
| The package-only consumer differs from the in-repository build | The SQL Server tool uses Spar through packages only | The package consumer test from M1a, with the generality fixtures |
| WebKitGTK behaves differently in ways the design missed (no back-pressure on scheme streams, the sandbox in CI, software GPUs, no in-process trusted input) | The Linux host could lag Windows or need app-specific branches | M1c, and streams in M3 |
| The minimum WebView2 Runtime lacks an interface the host needs | Users on older Runtimes would fail at start | M1b's provisional minimum with feature detection, confirmed in M4 |
| The security defaults do not hold on the published executable | The strict defaults are a core promise | The section 3c checks on the published executable in M1b and M1c |
| NativeAOT size and start-up grow as features land | Small, fast executables are a stated goal | The provisional budgets at every slice exit |
| SqlClient under NativeAOT and on Linux (accepted warnings, Kerberos-only integrated authentication) | The first real consumer depends on it | The SQL Server tool in M3 |
| No upgrade or data-migration design | An app update could lose or corrupt user data | The open question, decided before M4 |
| Windows Sandbox cannot host the tests that need it (a NativeAOT test executable in the guest, start time, one sandbox at a time, no CI runner) | Real-input, focus and system-registration checks (tray, notifications, deep links) would fall back to the user's desktop | The Sandbox spike before M1b (section 5, issue J) |

### M0 close-out

1. **Serializer and error syntax:** confirmed (generated code; `closed record`).
2. **Review all guidance once this plan is revised** (user rule). **Done on 2026-11-15** (decision "Guidance review applied"); repeat it whenever the plan changes materially.
   - Check every skill, `AGENTS.md`, `.claude/settings.json`, the README and `.editorconfig` against this plan and `docs/decisions.md`.
   - Update what is stale, remove what no longer applies, and add what the decisions require.
   - Repeat the review whenever the plan changes materially. It was repeated on 2026-11-15 after the first commit (decision "Plan and guidance review; M1 split").
   - The Linux host skill, `spar-webkitgtk-hosting`, was added next to `spar-webview2-hosting`.
3. **Rebuild the guidance on the earlier attempt's skeleton. Done on 2026-11-15:** `AGENTS.md`, `CLAUDE.md`, the skills, the analyzer settings, and `eng/check-size.cs`, written new for this repository.
   - `agent-setup.md` is not added: `.claude/settings.json` enables the plugins it listed, `AGENTS.md` ("Agent plugins") says what they are for, and section 6 holds the skill evaluations.
4. **Docs:**
   - spike results move to `docs/evidence/`, together with step 8. **Open;** it does not block M1a;
   - the runbook is not added (user, 2026-11-15). This plan is the record of what was taken from it ("Inputs to this revision").
5. **D8 automation:** done (in-process CDP).
6. **Linux real-desktop spike** in the user's WSL Ubuntu with WSLg: done (`docs/evidence/linux-wsl-desktop`). It explained the slow GTK3 start and recommended 6.0, which the user then chose. Remaining, in the checks table above: a real GPU, HiDPI and IME on a native desktop.
7. **Decide the remaining user questions** that block M1. **Done:** Node in Debug, the contract snapshot and the wire details were decided on 2026-11-14, and the `Program.cs` shape on 2026-11-15. The other open questions are decided when their milestone reaches them (decision "Remaining decisions wait for their milestones"), as the "decide first" list of each M1 slice.
8. **Delete `spikes/`** once its evidence is in `docs/evidence/`. **Done** at the start of M2 (decision "`spikes/` deleted"): the 64 records and their `results/` moved to `docs/evidence/<name>/`, the code is in git history at commit `24f5db0`.
   - **Two spikes hold checks that the guidance requires,** so they stay until M1a has rebuilt those checks under `tests/`: `docs/evidence/app-model-check` (the compile check of `docs/app-model.md`) and `docs/evidence/frontend-frameworks` (the React, Angular and Vue checks of the SDK).
   - **How evidence is kept (user decision, 2026-11-14):**
     - `spikes/` is versioned in git without its generated folders, and raw evidence lives in each spike's `results/`.
     - Deleting a spike first moves its `RESULTS.md` and `results/` to `docs/evidence/<name>/` and updates the links, which `docs/decisions.md` and `docs/pitfalls.md` use throughout.
     - Before the M0 commits are squashed, the full history is kept in an archive tag or a bundle (proposal).
   - **Raw evidence that sat inside generated-looking folders** was copied into each spike's `results/` on 2026-11-14 (decision "Spike evidence is versioned"): `d3-variants/obj/`, `ts-results/obj/editor/`, `ts-compiled-contracts/obj/`, `d8-automation/artifacts/results/`, and the inputs under `npm-ignore-scripts/*/obj/spar/client`.
   - **The root `artifacts/` folders are not versioned and are disposable** (user, 2026-11-15). 22 of them, 583 MB of logs and screenshots, hold the raw data behind several RESULTS tables, for example `artifacts/react/` and `artifacts/browser-telemetry/`. The tables and numbers in each `RESULTS.md` are the record; a clean of `artifacts/` loses only the raw files behind them.
   - **Dependencies between spikes,** which constrain the deletion order (delete together, or the providers last):
     - `d1-pipeline` is used by `react` and `loopback` (`Spike.targets`, `Spike.Runtime`) and by `linux-desktop` (`Spike.Generator`, `Spike.Runtime`). The bridge protocol prototype lives there (section 2c). `browser-telemetry` holds its own newer copies of `d1-pipeline`, `react`, `loopback` and `linux-desktop`.
     - `react` is used by `aspire` (its `React.App` and `frontend/`).
     - `loopback` is used by `test-frameworks` (`AppPathMetadata.targets`, `LoopbackApp.cs`, the built `Loop.App` Debug exe), and `linux-loopback/linux-changes.diff` patches it.
     - `linux-loopback/Dockerfile` builds the image `spar-linux-loopback:sdk11.0.100`, on which `linux-desktop/Dockerfile` builds `spar-linux-desktop:webkit2.52`. The Linux container runs of `asset-packing`, `csp-navigation`, `theme-startup`, `sqlclient-linux` and `browser-telemetry` use that image. These two Dockerfiles are the only recipe for the Linux CI image (section 5, M1).
     - `linux-wsl-desktop` copies `theme-startup/frontend/dist`; `sqlclient-linux` runs the built exes of `sqlclient-tool`.
     - `contract-syntax` borrowed `tsc` from `react/React.App/frontend/node_modules`, and `wire-details` from `npm-ignore-scripts/react/frontend/node_modules`.
9. **Before the first commit: references and provenance review** (user request, 2026-11-14). **Scan done on 2026-11-15:** no copied code (decision "Provenance scan before the first commit").
   - **What may stay (user, 2026-11-14):**
     - references to official documentation;
     - references to earlier Spar versions, unless what they describe came from another framework.
   - **References to other frameworks** (Tauri, Electron, Wails and the others the research cites):
     - **They stay in the design records as evidence** (user decision, 2026-11-14), and never appear in user-facing documents (`AGENTS.md`).
     - At the first commit, check that skills, code comments and file names name no framework.
   - **Licences found:** Tauri MIT and Apache-2.0; Wails MIT (registry pages, to verify against the official repositories); Electron MIT.
   - **Found on 2026-11-14,** excluding `node_modules`, `obj`, `bin` and `artifacts`:
     - **Tauri:** a `T` column in `docs/research-review.md` (about 15) and a few mentions in the plan and decisions.
     - **Electron:** only as a measured reference in `docs/evidence/linux-memory` (a small Electron app written for the comparison), its numbers in the plan, decisions and pitfalls, and VS Code's `ELECTRON_RUN_AS_NODE` in two TypeScript spikes, which is tool usage.
     - **webview/webview and saucer:** once each, in the WebKitGTK decision entry.
     - **Wails:** in the WebKitGTK decision entry.
     - No other framework (Photino, Neutralino, Flutter, MAUI, Avalonia, Blazor, Dioxus) is mentioned.
   - **No copied code from other frameworks:** check that no spike or guidance file copies code from Tauri or the other frameworks.
     - Method: a similarity scan (for example a copy-paste detector run against their sources) plus a manual look at the hits.
     - Code shared between spikes inside this repository, and with earlier Spar versions, is not the target of this check.
   - The results are recorded in `docs/decisions.md` before the squash and first push.

**Exit:** every open question that M0 owns is answered and recorded. The repository builds, and `eng/check-size.cs` passes. `dotnet test` has nothing to run until M1a adds the first test project.

**State on 2026-11-15:** steps 1 to 3, 5 to 7 and 9 are done. Moving the evidence (step 4) and deleting the spikes (step 8) remain, and neither blocks M1a.

### M1: build machinery, then the Notebook sample on both hosts

**Split into four slices** (user, 2026-11-15; decision "Plan and guidance review; M1 split"). Each slice has its own exit and its own evidence, and the next one starts when that exit is met.
- **The Notebook sample grows through all four** (decision "Polished sample apps: a Markdown notebook; the test variant"): a polished Markdown notebook, not a minimal demo. In M1 it has notebooks and pages stored as Markdown files under its data folder, editing with live preview, tags, search, backlinks, and real error states (a page changed elsewhere, a name already taken, a missing file), on React, TypeScript, Vite, Tailwind CSS and Radix. Streams, dialogs, drag and drop, secondary windows and printing come with M3. Its spike-derived budgets below are a floor: a real app's bundle is larger, so a missed budget is first checked against what the sample adds.
- Each slice starts by settling its "decide first" points with the user, and by adding the project skill its work needs (`AGENTS.md`, "Project skills"): testing (with the in-process test host and its loopback bridge) and the C# side of the bridge in M1a, page security in M1b, the development loop in M1d.
- Items marked (RR) come from `docs/research-review.md` and were adopted on 2026-11-15. Limits and other numbers are set by measurement in the slice, never taken from earlier versions.
- The slice contents were assembled by the 2026-11-15 review from the old M1 list, the "in M1" notes across this plan and the research review. Moving an item between slices needs no decision; dropping one does.

#### M1a: build machinery, contracts and the core, with no window

**Decide first:** nothing left; every point was decided on 2026-11-15.

**Build:**
1. **SDK and tasks:**
   - `Spar.Sdk` with `SparVariant`, `SparPlatforms` and the task assembly: inventory, client, pack, lease, and in-proc variant builds with a deterministic `MSBuildRestoreSessionId` and a design-time guard;
   - the generator, the analyzer and their tests: diagnostics with locations, the clash matrix with a referenced assembly, generated-output snapshots, the differential `tsc` test (built; no separate manifest, decision "No contract manifest for now; the differential tsc test built"). Generated sources use `\n` only, and an invalid command skips only itself, never its whole contract;
   - `src/Spar.Client` (section 2b): the protocol, `Call` and `Result`, the failure hooks, fake channels, the type tests, and the React, Angular and Vue checks that now live in `docs/evidence/frontend-frameworks` (rebuilt in the SDK's tests, `src/Spar.Client/test/frameworks`; decision "The frontend-framework checks in the SDK's tests");
   - Brotli frontend packing, after a per-file Deflate control on the real bundle (RR), with the asset checks and the embedded third-party notices of section 3c (RR);
   - the documentation check of `docs/app-model.md`, moved from `docs/evidence/app-model-check` into `tests/` and run by `dotnet test` (test type 17) (moved: `tests/AppModel`, decision "The documentation check under tests/"; against stand-ins, and the C# that Spar can build also through real Spar in `tests/AppModel/Real`).
2. **Core:**
   - dispatch, the three outcomes, a DI scope per command with `ValidateScopes = true`, cancellation (parameter plus `ISparCall`);
   - the bridge protocol with `traceparent`. Every message kind gets its header fields and conformance vectors. Unary calls, cancellation and host-to-page events are implemented here; streams and subscriptions in M3;
   - bridge limits and admission (RR): a maximum message size, calls in flight per document and a bounded send queue; capacity reserved before parsing, and the document and command checked before converters, DI or the handler run; increasing call ids, with a duplicate or lower id rejected; separate capacity for control messages (cancel, close, readiness); parsing off the UI thread (built, except parsing off the UI thread, which comes with the desktop hosts; decision "Bridge limits built");
   - exception redaction in Release (RR): an unhandled exception reaches the page as a correlation id, with details only in development, and an oversized result fails only its own call (built: the correlation is the call's trace id, the details go to the app's `ILogger`; decision "Bridge limits built");
   - the BCL instrumentation (section 6b) (built; decision "Bridge instrumentation built");
   - **the test host** (section 5), with the surfaces `None` and `Browser` (the per-app log and the injectable clock built; decision "Test host: the per-app log and the clock"; the fixture rules built, decision "Fixture rules: the teardown hook"): the app's `Program.cs` run in the test process, service overrides, the data root per app instance, Spar's outward services faked, the external-dependency marker, the per-app log, typed C# test clients generated per contract (RR), and the fixture rules (RR): assertion, capture and teardown failures are reported together, unresolved cleanup is not a pass, an empty test selection fails, and skips are explicit;
   - **the loopback bridge** that the `Browser` surface needs, in test and development variants only (moved from M1d; decision "Plan split, additions and the M1a scope"): the token in the URL fragment, the `Host` and `Origin` checks (403 `forbidden-host`), one channel per document for every host message and the page's messages sent in order one request at a time (decision "Loopback transport accepted; Browser surface in its own package"; built, with the `Browser` surface in `Spar.Testing.Browser`), and a listener on both loopback addresses or one that advertises its real address;
   - the static-state test of Spar's assemblies (built; decision "Static-state test built"), and the production boundary test of section 5 on a published console harness (the test host and the fakes absent) (built: `tests/apps/Spar.Harness`, with the bridge kept; on Windows and on Linux in WSL, decision "Linux runs in WSL for M1a; what Linux found"; decision "Console harness built; its budget raised to 3.5 MB; lone surrogates on read").
3. **Repository:**
   - CI with the build and test lanes on Windows and Linux, the `-mt` lane, and `eng/check-size.cs`;
   - the first `Spar.BuildTests`: isolation, "authored files untouched", a clean clone (built: a clean copy, the unchanged build and the Production boundary of the Notebook; decision "Build tests: a clean copy, the step matrix from binary logs, the production boundary");
   - the package-only consumer test from the first day (section 1), with the generality fixtures (RR): a folder name with a space, an assembly name different from the project, a custom app id, a non-default frontend folder, a path with non-ASCII characters (built: the packages and the consumer with a space, non-ASCII letters and a different assembly name, its tests, the analyzer, design time, NativeAOT, and an update and downgrade under a warm server, then its page in `ui/` and an end-to-end project with the Browser surface; the custom app id waits for the app identity (M1b); decisions "Packages and the package-only consumer test built" and "The generated package keeps version 0.0.0; the consumer gets a page"; a second consumer under central package management, decision "Spar.Sdk's own package references are implicit, the test framework included"; a third whose app serves the interface contract of a library package, decision "Interface contracts run; a missing implementation stops the start; a contract library from a package");
   - the test-SDK shape (RR): a `SparTestedApplication` item that becomes a project reference before restore, tried on `Spar.Sdk` before it is fixed (built, with SPAR120–SPAR122; the `Projects.X` marker comes with the black-box fixture in M1b; decision "SparTestedApplication: the test project names its app").

**Exit:**
- `dotnet build` and `dotnet test` pass in the repository and in the package-only consumer, on Windows and Linux, in CI (on Windows and on Linux in WSL, CI's steps: met, decision "Linux runs in WSL for M1a; what Linux found"; and in CI's own run on GitHub Actions, both OSes, decision "CI's first runs on GitHub Actions").
- The Notebook's contracts round-trip through real serialization and dispatch in command tests (level 2), and through the TypeScript SDK against a fake channel. The conformance vectors pass in C# and in TypeScript. (met: the Notebook's command tests; its page tests against `@spar/app/testing`'s fake backend, which speaks the real protocol, decision "Page tests: @spar/app/testing"; the vectors in `tests/Spar.Tests` and `src/Spar.Client/test/vectors.test.ts`.)
- Browser tests (level 4) run the Notebook's pages in Chromium against the in-process backend over loopback, on Windows and Linux (met on both, decision "Linux runs in WSL for M1a; what Linux found").
- The command tests pass in the NativeAOT lane (`xunit.v3.aot`) with no warnings. (met on Windows and on Linux in WSL, decision "The source package on Linux".)
- The M1a budgets are measured and recorded ("Provisional budgets") (all met on Windows, decision "M1a budgets measured; the NativeAOT lane builds into bin/aot", and on Linux, decision "Linux runs in WSL for M1a; what Linux found").
- A console harness around the core (dispatch, serializers, protocol codec) publishes with NativeAOT with no warnings on both OSes, and gives the same results as on CoreCLR (met on both, decision "Linux runs in WSL for M1a; what Linux found").
- Visual Studio and VS Code show contract diagnostics as you type, with squiggles in both (met for an app from packages: VS Code's language server reports them 0.2 s after an unsaved edit, both windows draw them, Visual Studio only with ReSharper's code analysis off, decisions "Editor diagnostics through VS Code's language server; the windows still to check" and "Squiggles in both windows; ReSharper's code analysis hides them in Visual Studio"; the samples and Spar's test projects name `Spar.Sdk` so C# Dev Kit loads them, decision "The repository's projects name Spar.Sdk").
- Evidence is recorded for each result.

#### M1b: the Windows host

**Decide first:** all decided by 2026-11-17, as each item notes.
- the two-stage close and its automated mode (RR), with a compiled example in `docs/app-model.md` first (decided, decision "Two-stage close"; `docs/app-model.md` 6.11);
- the Windows single-instance mechanism (decided: a lock file plus a named pipe with an explicit DACL and a check of the server process, decision "Windows single instance: a lock file plus a pipe"), then the relaunch handler and its exit codes (decided, decision "The relaunch handler"; `docs/app-model.md` 3.14);
- what "Wait" does after the hung-page dialog (section 3, "Hung pages"; decided: it asks again after about 20 s, then 40 s, 80 s and every 160 s, and a close shows "Wait / Close anyway", decision "What "Wait" does after the hung-page dialog");
- a provisional minimum WebView2 Runtime: the oldest one with the source-kinds filter of `ICoreWebView2_22` and the other interfaces section 3 lists. M4 confirms it (decided: 139, with no fallbacks, decision "M1b's remaining questions without a spike");
- the UI-thread stall probe (section 3; decided: Development and Test, and an opt-in in Production, decision "M1b's remaining questions without a spike");
- the app id's validation rules and the folder names per channel (section 3c; decided: a required reverse-DNS `SparAppId`, folders named from it, `.Development` for Debug, decision "M1b's remaining questions without a spike");
- styles added at run time: whether app-author docs recommend constructed stylesheets, and whether Spar offers a per-document style nonce as a C# option, with how hosts hand it to the page (decision "Styles added at run time: a nonce and constructed stylesheets both work"; decided: both, `csp.StyleNonce()` writing `<meta property="csp-nonce">`, decision "M1b's remaining questions without a spike");
- the policy for `<input type="file">` (section 3c; decided: blocked, with `AllowPagePicker()`, confirmed by `docs/evidence/window-tests`, with the File System Access APIs removed on Windows, decision "M1b's remaining questions without a spike" and decision "Window-test profiles, trusted input, the page's pickers and the Sandbox runner");
- profiles for window tests and trusted input in the in-process window (section 5, issues D and I), each after a spike (decided: InPrivate on one shared environment per test process, and CDP `Input.*`, decision "Window-test profiles, trusted input, the page's pickers and the Sandbox runner");
- the black-box data root (section 5, issue M), after a security review (decided: the environment only, decision "M1b's remaining questions without a spike"; built in step 8b);
- the generated `Projects.X` marker of the test-SDK shape (RR), with its members taken from what the black-box fixture needs, such as the tested app's published executable (decision "SparTestedApplication: the test project names its app"; decided: a generated class per tested app, decision "M1b's remaining questions without a spike");
- the Windows Sandbox runner (section 5, issue J, a proposal), after its spike (decided: two lanes, SYSTEM without windows and the user session with them, one sandbox per run, internal to `Spar.Testing` in M1b, decision "Window-test profiles, trusted input, the page's pickers and the Sandbox runner").

**Build:**
1. **The host:** STA ownership, instrumentation, asset serving on `https://app.localhost`, the bridge with document scoping, teardown behind the close request, and failure recovery. (first slice built: `src/Spar.Windows`, `spar.OnCloseRequested`, `SparPlatforms` wired, the WebView2 transport in the SDK, and the Notebook in a window as a 4.5 MB NativeAOT executable; decision "The Windows host, first slice (implementation record; choices for review)", `docs/evidence/m1b-host.md`. Left for later steps: `WM_ENDSESSION`, the page's close guard, `CloseReason.App` and the UI-thread stall probe.)
2. **Start-up:** the prerequisite checks and the error dialog with the fixed exit codes; single instance before the environment exists, through the lock file and the pipe; the window shown at once in the theme colour, with the host layers of section 3d and the cost of the transparent background measured. (built: the checks, the task dialog, `spar.OnStartupProblem`, the per-user `host.log` (`app.log` since step 7), single instance with `spar.OnRelaunch`, every 3d host layer and `spar.Window(w => w.Background(…).Size(…).MinSize(…))`; the transparent background measured at no cost; decision "Start-up: prerequisites, single instance and theme (implementation record; choices for review)", `docs/evidence/m1b-startup.md`. Left: the page's theme style and its CSP hash, read from `Program.cs` by the build, and the SDK's `setColorScheme`.)
3. **Hangs:** the hung-page heartbeat, and the shutdown hang policy (RR): after about 10 s of incomplete shutdown, a native "Keep waiting / Exit now" prompt. The library never kills the process on its own. (built: `ping`/`pong` in the protocol, the heartbeat with "Wait / Reload page" and "Wait / Close anyway" and the Wait schedule, `spar.OnPageUnresponsive`, the UI-thread stall probe with `spar.Diagnostics(d => d.KeepStallProbe())`, and the shutdown prompt with exit code 10; alarms 15.5–19.2 s after a hang, reload 85–140 ms, no false alarm on idle pages or work up to 10 s; decision "Hangs: heartbeat, stall probe and shutdown prompt (implementation record; choices for review)", `docs/evidence/m1b-hangs.md`. Left: the window tests' use of the stall data, step 8. The page's close guard is built since step 8's follow-up: decision "Window tests: closing, session-end budget, test theme and any-character keys".)
4. **Page security (section 3b):** the navigation lock; the CSP declared in C# with its analyzer (SPAR101–SPAR104); the response headers on every response, worker scripts included; `Permissions-Policy` and the deny-by-default permission gate; both violation channels with flood limits, their numbers taken from a flood test; SRI and Trusted Types on the Release bundle. The host-injected script that the violation listener needs (section 3b) also takes over the heartbeat's answer from the SDK, so the heartbeat is armed when the document is created again, as section 3 designed it (decision "The page hang hook gets its async form; the heartbeat's start moves to step 4"). (built: `spar.ContentSecurity` and `spar.Permissions` as decided, one valid policy composed by `PagePolicy`, SPAR101–SPAR104 and the SPAR105 warning, the policy in the generated catalog and `csp.json`, the Development check; on Windows the headers on every response with the worker check passed, the navigation lock with new windows always handled and allowed links opened by `ShellExecuteW`, the permission gate with `SavesInProfile = false`, the injected script with the heartbeat's answer and the listener, `report-uri` with size and rate limits, one deduplicated log; the Vite plugin's SRI, import map and external-integrity check; `media-src 'self'` added to the base policy; flood numbers from 100,000 identical and 100,000 distinct violations; a page hanging before it connects reported 19.6–19.7 s after its document opened; the Notebook 4,940,288 B with 0 violations; decision "Page security (implementation record; choices for review)", `docs/evidence/m1b-page-security.md`. Left: user-initiated links (no real input here), the development server's policy header (M1d), `--js-flags=--noexpose_wasm`, `LaunchingExternalUriScheme`.)
5. **Security defaults (section 3c),** each verified on the published executable together with its C# opt-in: the Production browser settings; the ignored environment overrides, including whether clearing a variable in-process is enough; the app identity and its channel-separated folders (RR); the per-user profile folder, with a check of the folder actually in use (RR). The production boundary test proves that no test, development, loopback or devtools code ships. (built: `spar.Browser(b => …)` with its eight opt-ins, each logged at start-up; the Production settings, `DownloadStarting`, `ContextMenuRequested`, history navigation cancelled in `NavigationStarting`, and the picker interception (`Page.enable`, `Page.setInterceptFileChooserDialog`) with `--disable-blink-features=FileSystemAccessLocal`; Development with devtools and the reload keys through `AcceleratorKeyPressed`; eight WebView2 variables removed in-process, which is enough (no port, no moved folder on the NativeAOT executable without the opt-in; port and folders with it); `SparAppId` with SPAR130, the folders and AppUserModelID per channel, `spar.Folders(f => f.Profile(…))` with exit 70, and the folder in use checked; the boundary test now refuses every DevTools Protocol method but the two picker calls; the Notebook 4,999,680 B, 320 B under its budget; decision "Security defaults (implementation record; choices for review)", `docs/evidence/m1b-security-defaults.md`. Left: the browser keys and the context menu on a Production executable, which need real input (Windows Sandbox), and the SmartScreen net log of step 9.)
6. **Host details (RR):** forward `WM_SETFOCUS` to `MoveFocus` and move focus into the WebView on activation; keep the controller's `IsVisible` in step with the minimized, hidden and tray states; call `NotifyParentWindowPositionChanged` when the window moves; recheck the handle leak seen when a visible window is torn down. (built: `ViewWindowState`, with `WM_SETFOCUS` to `MoveFocus`, focus on restore and on a late controller, never while a dialog owns it, and `MoveFocusRequested` bringing Tab back into the page; `IsVisible` from `WM_WINDOWPOSCHANGED`, with the tray's hook documented there; a move notified on every move; checked with real input in Windows Sandbox against a baseline of the host before the step, where the keyboard reached the page only after a click into it and a `<select>` opened from the keyboard after a move appeared at the old place; a hidden window's page now `hidden` and throttled, where it kept 60 frames; the leak did not reproduce in 100 cycles, so the mitigation is not adopted; the Notebook 5,010,944 B; decision "Host details (implementation record; choices for review)", `docs/evidence/m1b-host-details.md`. Left: IME candidates, the page-drawn title bar's overlay and focus, M3's tray state.)
7. **Logging:** the per-user log file, which the start-up failures already need. Rotation, crash records and `diagnostics.collect()` come in M3. (built: one file, `app.log` in the logs folder, replacing step 2's `host.log`, for the host's lines from its first moment and every `ILogger` of the app's services through Microsoft.Extensions.Logging's factory and Spar's file provider, written from a bounded queue that drops and counts, or no file with `spar.Logging(l => l.WithoutFile())`; `spar.Logging(l => l.Level(…).Level(category, …))` with Information or Debug by default and `logging.json` in the data root read strictly at start, as the factory's filter rules for every provider, the app's own `AddLogging` included; plain lines in UTC with further lines indented; the page's `console.error` calls (in a Development build from the DevTools Protocol's `Runtime.consoleAPICalled`, so devtools' links stay the page's), uncaught exceptions and unhandled rejections through the injected script and the `errors` message, logged under `Spar.Page`, 100 groups and 1,000 errors per document; 100,000 errors of any kind 0.17–0.59 s of page time, Spar's reporting 3–18 µs each, one bridge message per flood; a line 0.26 µs to the caller; the test host's file in the test's own logs folder; `logging.json`'s level and categories applied after everything the app configured (a post-configuration), so they beat the `"Default"` of an app's own configuration, which Microsoft.Extensions.Configuration gives an app that adds it (+351 KB measured; Spar takes no configuration package), and `spar.ResolveFolders()`, the folders the services get, for `Program.cs` to build such a configuration; the Notebook 5,182,464 B (+171,520 B; +78,848 B for Microsoft.Extensions.Logging over Spar's first own factory), 5,184,512 B after the configuration fixes, start-up unchanged within noise; decisions "Logging (implementation record; choices for review)", "Logging's follow-up (implementation record)" and "Configuration stays the app's choice (implementation record; choices for review)", `docs/evidence/m1b-logging.md`, `docs/evidence/configuration-cost/RESULTS.md`. Left: rotation and crash records (M3), the Linux writer's two-process append (M1c).)
8. **Tests:** the `Window` surface on Windows (the WebView2 window on the test process's UI thread, offscreen and never activated, page automation through in-process CDP), with the leftover-process assertion; the required host tests of section 5, plus OS session end and a long install path (RR); the black-box level on the Release executable, which has no devtools, with a UI Automation smoke test (RR); if adopted, Spar's Windows Sandbox runner (section 5, issue J), used for the real-input and first-click checks and the offline Production run. In three slices (decision "Step 8's shape: window tests driven by Spar's own API"): 8a the `Window` surface with Spar's own API and the host tests, 8b the black-box level, 8c the Sandbox runner. (8a built: `SparTestSurface.Window` and `app.Page` in `Spar.Testing` (`SparPage`, `SparLocator`, `SparAssertions`, the host-neutral page engine `PageEngine.js` in an isolated world, its vitest tests), the host's test-only part `Spar.Windows/Testing` (one UI thread, one environment per browser arguments with a default-profile anchor, an InPrivate controller per window, the renderer-exit check), the window split into `WindowsApp` and `AppWindow`, `WM_ENDSESSION` as a non-cancellable phase held up to 10 s, the Test variant handing `Run` its host; `tests/Spar.WindowTests` with every required host test but the close during a stream (M3), the session end and a 255-character install path; seven Notebook window journeys, both lanes; about 300 ms per window test against the 700 ms budget; the Notebook 5,200,896 B with no test code; decision "Window tests on Windows (implementation record; choices for review)", `docs/evidence/m1b-window-tests.md`. Follow-up built (user decisions 2026-11-18; decision "Window tests: closing, session-end budget, test theme and any-character keys", `docs/evidence/m1b-window-close.md`): the page's close guard (`windows.onCloseRequested` in the generated `@spar/app/windows`, the `close-request`, `close-answer` and `close-ended` messages, "Wait / Close anyway" for a silent or hung page) and `app.Window.CloseAsync` with the test's answers; the session end within 4 s (guards 3 s, the page's 2 s); window tests light by default (`o.ColorScheme`); `PressAsync` and typing for any character, by Unicode scalar value; the Notebook's page guard saves on close and asks when it cannot. Left: scenes and a fixed clock, frames, drag and drop, network waits, dead keys and other layouts; a real sign-out on Windows 11, with 8c's Sandbox runner. 8b built (user decisions 2026-11-19, decision "Step 8b's shape: the black-box fixture"; implementation record "The black-box fixture (implementation record; choices for review)", `docs/evidence/m1b-black-box.md`, `docs/evidence/blackbox-desktop`): `SparBlackBox.LaunchAsync(Projects.X, o => …)` in `Spar.Testing` on the app's Production NativeAOT executable, which `<SparBlackBoxTests>true</SparBlackBoxTests>` publishes in-process beside the tests (the generated `Projects` class, `SparBlackBoxPublish=false`), its data root through `LOCALAPPDATA`, `APPDATA`, `TEMP` and `TMP` only, a job object that ends it with the test process, a desktop of the test process's own (50 of 50 spike launches, nothing on the monitor, focus never taken), ready on the host's `ui-ready` log line (a format now pinned) and the window, `app.Window` and `WaitForDialogAsync` over hand-declared UI Automation that runs under NativeAOT; the Notebook's six black-box tests (start and close, Invoke, files, the hand-off, a failed relaunch's message and exit 8, a profile folder that cannot be created, its message and exit 70) and twelve of the fixture's own (a network `LOCALAPPDATA` refused with exit 70 among them, after review), both lanes; about 0.4 s to ready and 2.5 s per Notebook test; 680 tests in 20 runs per suite and lane with 0 failures; the Notebook still 5,234,688 B. Left: the Linux fixture (AT-SPI) with the Linux host (M1c); real input and focus-dependent checks with 8c's Sandbox runner, which sets the fixture's placement switch; a crash record at the next start, when crash records exist. Explained after 8c (decision "Invoke on the hidden desktop and the Notebook's size steps", `docs/evidence/blackbox-invoke`): Invoke took 2 s on the hidden desktop because UI Automation first moved the focus and waited for a foreground that never comes there; the fixture now turns `AutoSetFocus` off (Notebook black-box suite about 16 s to 10 s). 8c built (user decisions 2026-11-19, decision "Step 8c's shape: the Windows Sandbox runner"; implementation record "The Windows Sandbox runner (implementation record; choices for review)", `docs/evidence/m1b-sandbox.md`, `docs/evidence/sandbox-signout`): the runner, internal to `Spar.Testing` (`Sandbox/`): the configuration with everything off and the input mapped read-only, `wsb list` refusing while any sandbox runs, one sandbox per run with jobs in sequence under new staging folders, a fresh sandbox for a clean-machine or sign-out job, the SYSTEM lane and the user-session lane (`wsb connect` with its client window minimized without input and closed after the stop), a generated guest script, a deadline ended in the guest, results streamed through xUnit's JSON reporter so a killed run keeps its finished tests, the logs of the job's data roots collected, and the run's folders given to the guest's tests (`SPAR_TEST_ARTIFACTS`, `SPAR_TEST_RESULTS`, `TestArtifacts`), never found from the repository; the user-session lane only with `SPAR_SANDBOX_DESKTOP=allow`, otherwise explicit skips; real input on the black-box window (`ClickAsync`, `PressAsync`, `TypeAsync`, a title-bar activation, dialog buttons), internal and refused outside a runner's guest (its run id, the runner's marker and the guest's user); `tests/Spar.SandboxTests` (`dotnet test --project`), one host result per guest test, in `Spar.slnx` with the build and package tests but not built with it; the Sandbox checks tagged `Sandbox=System`, `UserSession`, `CleanMachine` and `SignOut`. The SYSTEM lane passed every run (5 timed: 53.4–54.3 s each, 45 s of it the deadline check; about 1.9 s from `wsb start` to the first job and 0.6 s to stop). The user-session lane ran five times with the user's allow (the runner now repairs the guest's stale WebView2 registration, without which no app found a Runtime): in the last, 30 of 32 passed, among them the 25 browser and devtools keys and the two mouse history buttons doing nothing on the Production Notebook, its text field's menu exactly Cut, Copy, Paste and Select all and none elsewhere, the first click on an inactive window, Tab after a title-bar activation, the close confirmation with real keys and mouse, the page starting offline, and the clean offline first run (ready in 3.5 s); the sign-out spike found that a sign-out keeps the sandbox but ends the test process about 130 ms after it is asked, which ended the app through the fixture's kill-on-close job before its session end. In run 5, with the app launched outside that job, "Wait / Close anyway" passed and the sign-out's session end took about 35 ms by the app's log, which showed two host defects, now fixed: the session end's last lines were lost (the log file is now written out before `WM_ENDSESSION` returns, within the budget) and a browser lost during the session end was being recreated (recovery now stops when a session end or an approved close starts). Left: one allowed run for the sign-out after those fixes and for the close confirmation after its scene's change; switching the network in a guest; the app-facing layer (M3). Investigated after 8c (decision "Renderer sharing between test windows and the long-path failure", `docs/evidence/renderer-sharing`): test windows each have their own renderer (2, 4 and 8 at once; windows of different profiles never share), and the quick session end that held 3 s was nested under another test window's held `WM_ENDSESSION` on the shared UI thread; the session-end tests are now one class without a non-parallel collection, and a renderer that dies during a close or session end ends its document at once instead of being waited for 3 s.)
9. **Checks this plan deferred to M1:** the decided CSP run with the React bundle on `https://app.localhost` (done in step 4: 0 violations); `--host-resolver-rules` through `AdditionalBrowserArguments`; the SmartScreen flag against a net log; `--js-flags=--noexpose_wasm`; the CSP header on worker scripts (done in step 4: it applies); the minimum Runtime of the find API; the page's `online` and `offline` events in Windows Sandbox (step 8c: the page starts offline in the guest, `navigator.onLine` false, and its calls still work, passed in Windows Sandbox's user-session lane; the guest has no network adapter to switch, so the events themselves are not checked). (built: `--host-resolver-rules="MAP app.localhost ~NOTFOUND"` passed always through the options object, 0 loopback connections in 253 runs against 16 per run without it, no load cost, no change in the first-load stall rate in 400 + 400 runs, and a window test that counts connections on both loopback addresses; `IsReputationCheckingRequired = false` stopped every SmartScreen request in 7 of 7 net logs, where on each fresh profile it otherwise sent 4 `nav-edge`, 1 `data-edge` and 1 `telem-edge` requests; `--js-flags=--noexpose_wasm` has no effect, so on Windows the `WebAssembly` global stays and the policy refuses every module (user decision), checked by a window test in the page and in dedicated and shared workers; the find API stable since Runtime 139.0.3405.78, Spar's minimum, with `SuppressDefaultFindDialog` always set; decision "M1b step 9: the deferred checks", `docs/evidence/webview2-flags`.)

**Exit:**
- The Notebook sample runs on Windows as a single-file NativeAOT executable with the bundle embedded, and its size is recorded. Debug uses the same path through `SparDevServer=false` until M1d.
- The required host tests, the window tests (CoreCLR and NativeAOT lanes), the black-box smoke test and the production boundary test pass.
- The M1b budgets are measured and recorded. (done: every one met, decision "M1b budgets measured at the exit")
- Each section 3c default is verified on the published executable with its opt-in.
- Evidence is recorded for each result.

#### M1c: the Linux host

**Decide first:**
- how the host detects a software GPU, and the name of the C# option that turns acceleration back on (section 3, "Software GPUs");
- the `connect-src` value for `spar://app` (section 3b);
- whether Spar publishes the Linux test image or only its Dockerfile, and whether Windows machines may use WSLg for window tests (section 5, issue D).

**Build:**
1. **The host,** the same as M1b over WebKitGTK 6.0: the main-loop thread, the `spar://app` scheme handler, the script-message bridge in an isolated script world with a relay in the top document only (RR), document scoping, teardown with the main loop kept running until the web processes exit, and recovery on `web-process-terminated`. Foreign iframes are tested against the bridge. (built: `src/Spar.Linux`, wired by `Spar.Sdk` for `linux` in `SparPlatforms` and handed to `app.Run()` behind `OperatingSystem.IsLinux()`, so the Notebook's Linux executable keeps no Windows host; GTK 4 and WebKit on one main-loop thread with its `SynchronizationContext` over `g_idle_add_full`; `spar://app` served from the shared `PageResponder` (moved out of the Windows host with `HostLog`), `Content-Type` repeated in every header set, `connect-src spar://app`; the relay in the isolated world `spar`, top frame and app origin only, meeting the page's SDK as `spar:send`/`spar:receive` events on the top window, with `webKitChannel()` behind `hostChannel()`; documents closed at `LOAD_STARTED` and opened at `LOAD_COMMITTED`; the backend's close guard and the teardown with the loop kept until the WebKit processes exit; one reload after a lost web process, exit 5 on a second loss before `ui-ready`; four host tests in a real window under Xvfb in WSL (calls, a second document, the close, a foreign frame that cannot reach the bridge, recovery, exit 5), run by `docs/evidence/m1c-host/wsl.sh`; the Notebook 4,676,160 B, `ui-ready` 210–212 ms median with step 2's software-GPU settings and 577–582 ms without them, round trip 0.23–0.26 ms (page-timed mean); decision "The Linux host, first slice (implementation record; choices for review)", `docs/evidence/m1c-host.md`. Left: the page's close guard with the heartbeat (step 3), the software-GPU default (step 2), the session end through logind, the Linux Window surface (step 7).)
2. **Start-up:** the prerequisite checks, with the trial `bwrap` run, the messages and the same exit codes; single instance through the lock file and the Unix socket; the theme layers of section 3d; the software-GPU default. (built: on the process's main thread before GTK, WebKit or GDBus start a thread, the display (exit 6), single instance, the libraries, GTK 4.10 and WebKitGTK 2.48 (3, 4), the helpers and the trial `bwrap` run (3, 5), each with its line on standard error and in `app.log`, the app's hook, and `GtkAlertDialog` drawn with cairo, or kdialog, zenity or xmessage without GTK 4; `StartupProblemKind.NoGraphicalSession` for exit 6, its hook called too; single instance as `instance.lock` plus a Unix socket named from the lock's device and inode, in `XDG_RUNTIME_DIR` or the abstract namespace, both ends checking `SO_PEERCRED`, Windows' frame with the launcher's activation token, `spar.OnRelaunch` as on Windows; the theme from the saved choice, the Settings portal (followed live) or GTK's settings, with the CSS provider, the dark preference, the opaque view background and, beyond 3d, the X window's background pixel, after which ten alternating launches showed 0 frames of the other scheme; the software-GPU default by the render node, then surfaceless EGL, set through `setenv` without overwriting, and `spar.Browser(b => b.HardwareAcceleration(Auto | Always | Never))`, Linux only, logged with its cost (0.0–0.1 ms where no node opens); every exit code forced in WSL through bubblewrap mount namespaces, messages shown in 77–207 ms, a relaunch handed over in 1.6–1.9 ms, a stopped first instance exit 8 at 2.06–2.09 s; the Notebook 4,864,944 B, `ui-ready` 223.9 and 226.1 ms median with the default on, close 25–44 ms; decision "Linux start-up: prerequisites, single instance, theme and the software-GPU default (implementation record; choices for review)", `docs/evidence/m1c-startup.md`. Left: the journal, exit 9, a real desktop and GPU, the message programs, containers.)
3. **Hangs:** the heartbeat, with `webkit_web_view_terminate_web_process` before the one reload, and a hung web process terminated before quitting. (built: the hang handling as one implementation for both hosts, `PageWatch` and `ShutdownWatch` moved from the Windows host into the core's `src/Spar/Hangs/` behind `IPageWatchHost`, with `WindowsPageHost` and `LinuxPageHost`; on Linux the relay answering `ping` in its own world and the pong read on the loop, so the heartbeat is armed at `LOAD_COMMITTED`, also for a page that never connects; "Wait / Reload page" and "Wait / Close anyway" as `GtkAlertDialog`s the host takes down, with the Wait schedule; "Reload page" ending the web process and reloading on `TERMINATED_BY_API`, without using up the automatic reload; the page's close guards (`close-request`) before the backend's; a hung page's web process ended before its window is destroyed; `spar.OnPageUnresponsive`; the stall probe on the main loop; the shutdown prompt from the teardown's start, with the main loop kept running until the shutdown is done, "Exit now" exit 10 with the app's WebKit processes ended; Windows' Development triggers on Linux and `SPAR_DEV_PROMPT_ANSWERS`; alarms 19.9 s after a hang and after a hung document opened, reload to `ui-ready` 68–72 ms, no false alarm on idle pages or work up to 10 s, the Wait schedule 1.9/3.9/7.9/15.9/15.9 s at 500 ms, the shutdown prompt at 10.0 s and 40.5 s; the Notebook 4,960,320 B; decision "Linux hangs: heartbeat, reload and shutdown prompt (implementation record; choices for review)", `docs/evidence/m1c-hangs.md`. Left: real input on the dialogs, WebKit's own unresponsive report in a run, the visibility gate under a window manager, a real desktop.)
4. **Page security:** the navigation lock in `decide-policy`; the same CSP and headers, with `Content-Type` repeated in the header set; the `permission-request` gate, which is the only one on Linux; the data and cache folders passed to the network session explicitly. (built: `PageGuard` on `decide-policy`, `permission-request` and `query-permission-state`: navigations only to the app's origin and to `FrameSrc` addresses (a frame's `about:blank` and `about:srcdoc` refused too, since WebKitGTK cannot tell the window from a frame and commits them in the window; a declared address in the window stopped at its start and its response, with the document and its bridge kept), every new window refused, an allowed external address opened by `g_app_info_launch_default_for_uri` off the loop after WebKit's gesture flag and real input on the view within 5 s; requests granted only when declared and from the app's page; the shared `NavigationRules` in `src/Spar/Security/`; the relay's violation listener with Windows' limits, `report-uri` read asynchronously within them, one log, and a violation without a source file kept as one; the profile folder `WebKit` on Linux (`SparFolders.ProfileFolderName`), the session's folders read back into `BrowserProfile`, an absolute `Profile(…)` required; web processes left with no window ended after 3 s; 6 script navigations ignored and the page kept, 2,000 distinct violations in 1 batch, 100 lines, 20 reports read and 1,980 refused, 100,000 with no hang alarm, a user's click reaching a stub handler, worker violations seen by neither channel; the Notebook 5,073,776 B with 0 violations, `ui-ready` 217–225 ms median; decision "Linux page security (implementation record; choices for review)", `docs/evidence/m1c-page-security.md`. Left: `srcdoc` frames, the autoplay gate, page error reports on Linux, camera and microphone requests.)
5. **WebAssembly and worker follow-ups** (`docs/evidence/webkit-wasm-off`): `JSC_useWasm` set through libc `setenv` before GTK starts, `false` by default and `true` with the opt-in; a real-host test that asserts `typeof WebAssembly` both ways, in the page and in a worker; shared and service workers and web-process restarts. (built: `EngineEnvironment` writes `JSC_useWasm` with `setenv`'s overwrite after the prerequisite checks and before the GPU check, from the page security the host now resolves there (the build's copy, so no app code runs twice), replacing an inherited value with or without `AllowBrowserEnvironmentOverrides()`, logged at start-up; every other inherited `JSC_*` passes, named in a warning (superseded in step 6: a Production build removes them); real-host tests on the probe and on its own `AllowWebAssembly()` build: `"undefined"` in the page, a dedicated and a shared worker by default, `"object"` with a module returning `add(2, 3) = 5` in all three with the opt-in, the same after a lost web process and after "Reload page", the web process's environment and the policy matching; service workers never register from `spar://app` (`register()` asks for HTTP or HTTPS); the setting and the GPU check 0.2 ms of the start; the Notebook 5,094,768 B, `ui-ready` 224.4 ms median, no WebAssembly in its web processes; decision "Linux WebAssembly off by default (implementation record; choices for review; 2026-11-20)", `docs/evidence/m1c-wasm.md`. Left: frames, worklets and nested workers, a second window, WebKitGTK 2.54 with Spar's host.)
6. **Security defaults (section 3c)** on the published executable: no developer extras, the ignored environment overrides, and the GPU workaround variables still working. (built: `EngineEnvironment.Filter` before any WebKit library loads, removing `WEBKIT_INSPECTOR_SERVER`, `WEBKIT_INSPECTOR_HTTP_SERVER` and `WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS` with libc `unsetenv` (and from .NET's copy) unless `AllowBrowserEnvironmentOverrides()`, and, by the user's decision of 2026-11-20, every inherited `JSC_*` option from a Production build (Development keeps them; `JSC_useWasm` always follows `AllowWebAssembly()`), each named in the log without its value; in-process removal is enough on the NativeAOT probe: no inspector port, the web process under `bwrap`, no override or `JSC_*` in the web or network process, and with the opt-in each in force; the GPU workarounds and Spar's software-GPU default reach the web process; a release WebKitGTK refuses `JSC_useDollarVM` ("invalid option"), so no `$vm` reaches the page either way; `BrowserDefaults` on Linux with Windows' opt-ins: developer extras only in Development or with `AllowDevTools()`, script clipboard, script windows, `file://` access and top-level `data:` off, downloads cancelled, the page's picker cancelled, the context menu cut down as on Windows, back and forward to another document cancelled (the host's own reload after a lost web process, which WebKit decides as one, let through), and GTK's own inspector keys (Ctrl+Shift+I, Ctrl+Shift+D, on by default in GTK 4) stopped outside Development; WebKitGTK binds no browser key, so `AllowAcceleratorKeys()` and `AllowPasswordSaving()` change nothing on Linux; real-host tests with XTEST on the Development probe and its Production NativeAOT build, steps 1–5's Linux tests again, and the production boundary test on Linux; the Notebook 5,095,056 B, `ui-ready` 228.3 ms median, 0 violations; decision "Linux security defaults (implementation record; choices for review; 2026-11-20)", `docs/evidence/m1c-security-defaults.md`. Then, by the user's decision, a Production build also removes `GTK_DEBUG`, whose `interactive` opens GTK's inspector, unless the opt-in (decision "GTK_DEBUG removed in Production"). Left: Linux Development's reload keys (M1d), and a real desktop's picker, downloads, full menu and inspector.)
7. **Tests:** the `Window` surface on Linux (the GTK thread owned by the test process, under Xvfb, XTEST for trusted input), with the engine prerequisite check before the first window test; the same host-lifecycle suite as Windows; one Linux CI image (non-root, user namespaces, Xvfb), built from the two spike Dockerfiles and `spikes/test-host/linux/Dockerfile` (M0 close-out step 8); the page's `online` and `offline` events in a container or VM. (built, the Window surface: `ISparTestWindow` now host-neutral (engine requests in the isolated world, page script, navigation, trusted key and pointer events, screenshots, the page's events), Windows' DevTools transport moved into `Spar.Windows/Testing/TestPage`; `Spar.Linux/Testing`: per test process a private Xvfb on an abstract socket, a private D-Bus session, home and XDG folders under `artifacts/linux-homes/test-host/`, `XDG_RUNTIME_DIR` in `/dev/shm`, the engine check and the browser environment once before GTK, one shared main loop; per window an ephemeral network session and a web context of its own, the engine in the world `spar-automation` through `call_async_javascript_function`, console and errors from a page-world script relayed to that world, dialogs in `script-dialog`, snapshots, XTEST input through one lock with each window on a place of its own, each event acknowledged by the page, a spare keycode per off-layout character; one colour scheme at a time (WebKitGTK follows the process's GTK dark preference); a missing prerequisite skips Spar's window tests with the check's message and fails them with `CI=true`; `SPAR_TEST_DISPLAY=session` uses the session's display; `tests/Spar.WindowTests` on both OSes, Windows-only mechanisms skipped on Linux with their reason; Linux 124 tests, 94 passed and 30 skipped, in about 49 s; decision "Linux window tests (implementation record; choices for review; 2026-11-20)", `docs/evidence/m1c-window-tests.md`. Left: the Linux black box (after the AT-SPI spike), the out-of-process host tests' move to it, the CI image, `online`/`offline`, the page's error reports on Linux.) (built, the CI image and `online`/`offline`: `eng/linux-ci/Dockerfile`, Ubuntu 24.04 by digest, the SDK of `global.json` and Node 24 checked by hash, WebKitGTK 6.0, Xvfb, XTEST, D-Bus, at-spi2-core, bubblewrap, clang, uid 1000, 2.41 GB, 314 s cold; the workflow's `linux-window` job builds it with buildx's GitHub Actions cache and runs `eng/linux-ci/run.sh` in one container (`--init`, `seccomp=unconfined`, Docker's AppArmor profile, the tree read-only and copied in): the window tests on CoreCLR and NativeAOT and the Notebook's window journeys under `eng/linux-ci/network-switch.sh`, then the black-box tests, a skip failing that step; `NetworkStatusTests` switches the default route of an unprivileged network namespace, `offline` 3,086 ms and `online` 2,949 ms after the request (medians of 13), Echo working offline; locally 66 window tests (57 passed, 9 skipped) and the Notebook's 10 on both lanes, with two fixes of the black-box work applied in the container only; decision "The Linux CI image and job; online and offline on Linux (implementation record; choices for review; 2026-11-20)", `docs/evidence/m1c-ci-image.md`. Left: those two fixes in the tree and the black-box step's Linux tests, both built in the next part.) (built, the black box and the session end: `SparBlackBox` on Linux over AT-SPI through GDBus, with a private Xvfb per test process, a private D-Bus session per launch, `KillOnParentExit` and the data root through `HOME`, `XDG_*` and `TMPDIR`; `app.Window`, `WaitForDialogAsync` with the dialog's title the app's name, `EndSessionAsync` as `SIGTERM`; `SIGTERM` and `SIGINT` the Linux host's session end (4 s, exit 0; a second signal 128 + its number); `BlackBoxFixtureTests`, `SessionEndHostTests` and the black-box budget on both hosts; the Linux host tests moved from `tests/Spar.Tests` to `tests/Spar.WindowTests/Linux/` on the black box, five of the Development-only hang checks now on the Production probe too; the CI image's two fixes (the scheme gate, the exit at `ProcessExit`) in the tree; decision "The Linux black box and SIGTERM (implementation record; choices for review; 2026-11-20)", `docs/evidence/m1c-blackbox.md`. In CI: green at `308364a`, run 44888383564 (decision "M1c budgets measured at the exit"). Left: the fixture's real input on Linux.)

**Exit:** (met, decision "M1c budgets measured at the exit", `docs/evidence/m1c-exit.md`)
- The Notebook sample runs on Linux as a single-file NativeAOT executable, with its size recorded. (done: 5,141,248 B, run alone in an empty folder to `ui-ready` under a private Xvfb)
- The host tests and the window tests (CoreCLR and NativeAOT lanes) pass on Linux, headless in a container in CI, and both hosts pass the same host-lifecycle suite. (done: CI run 44888383564 at `308364a`; the shared suite `tests/Spar.WindowTests`, 87 tests, 86 passed on Windows and 81 on Linux, the rest one host's with the reasons in the evidence)
- The M1c budgets are measured and recorded. (done: every one met; the Notebook's own launch, 306–311 ms, was the black box starting the desktop portal inside each launch, about 75 ms; with the fixture starting it first, as a desktop has it, the Notebook takes 226 ms and WindowHost 146–153 ms, decision "The Notebook's Linux launch: the portal started inside the launch"; CI's 391.5 ms is not explained)
- The start-up check refuses a WebKitGTK older than the provisional minimum (2.48) with exit code 4. (done: `LinuxStartupUnitTests.WebKitGTK_2_48_is_the_oldest_supported` and `LinuxStartupTests.A_WebKitGTK_older_than_required_is_exit_4_with_a_message`, in WSL and in CI's `blackboxdev` step; no older WebKitGTK was run)
- Evidence is recorded for each result. (done: `docs/evidence/m1c-exit.md`)

#### M1d: the development loop, loopback, the template and the tools

**Decide first:**
- where page tests run (section 5, issue B): settled 2026-11-16, in Node with Vitest (decision "Page tests: @spar/app/testing");
- whether typed page-side mocks generated from the contracts land here or in M2 (RR): built in M1a, `fakeSpar()` keyed by the generated commands (same decision);
- whether the build identity (a publish receipt, or an identity embedded in the executable) lands here or in M2 (RR): a minimal embedded identity here, the publish receipt in M2 (decision "M1d's decide-first questions").

**Build:**
1. **Debug through the app's own origin** on both hosts (section 4): the host fetches from the Vite dev server, with the proxy rules, Vite's nonce under the strict CSP through the proxy, the CSP header on worker scripts from the Vite plugin, and the Linux path through the custom scheme. `SparDevServer=false` keeps the embedded path. (built after the user decisions of 2026-11-21, decision "M1d step 1's shape: Debug through the app's own origin": the core's `src/Spar/DevServer/` behind the feature switch `Spar.DevServer.IsSupported` (Development builds with a frontend only), used by `PageServer` and `SchemeServer`; `SPAR_DEV_SERVER_URL`, then `SparDevServerUrl` (a runtime configuration value from the build), then the server `obj/spar-dev-server.json` records when its process is alive and it answers its instance, then `npm run dev` on a free 127.0.0.1 port, ready once the Spar Vite plugin records its real address; the server outlives the app, its output in `obj/spar-dev-server.log`, read into `app.log` under `Spar.DevServer` and standard output, ending with the app's piped input or after 60 s unused; the proxy forwards `Accept` and `Sec-Fetch-*` only, refuses other methods, `/_spar/` paths, other hosts, redirects and encoded bodies, and puts the host's own policy on every response, worker scripts included; the Debug policy is composed by the host (`PagePolicy` with the HMR socket in `connect-src` and each document's fresh nonce, swapped for the plugin's `html.cspNonce` placeholder, in `script-src` and `style-src`), not by the plugin; the Development error page with Vite's last output and Retry, the app running on; exit 3 without Node; on the Notebook 0 violations on both hosts, Fast Refresh 36 ms median on WebView2 and 32 ms on WebKitGTK with state kept 5 of 5, CSS 47 ms on both (Tailwind's rebuild included), a backend restart reusing Vite (checked in 25–29 ms), Vite killed to the error page in about 1 s and Retry to a new server in 0.7 s, `SPAR_DEV_SERVER_URL` and `SparDevServerUrl` working, `SparDevServer=false` embedding the bundle; the Production Notebook 5,243,904 B (512 B less) with none of it, by the boundary test's new markers; decision "Debug through the app's own origin (implementation record; choices for review)", `docs/evidence/m1d-dev-server.md`. a module worker's own response carrying the policy in a real Debug window on both hosts (`eval` refused inside it). Left: `dotnet watch`'s restarts (step 3), the loopback dev session (step 2), the plugin's own policy header for a page served straight from Vite.)
2. **Loopback in the development loop,** on the bridge M1a built: the dev session (one address and token across restarts), and the `Desktop` and `Loopback` launch profiles. (built after the user decisions of 2026-11-21, decision "M1d step 2's shape: loopback in the development loop": `SPAR_HOST=Loopback` from the `Loopback` profile, read by `Spar.Loopback.SparLoopbackHost`, which the generated `Run` asks first in Development builds only (Spar.Sdk adds the reference and the ASP.NET Core framework at build time, so the shared restore never changes, and Production has none of it); the loopback run with the same folders, log, development server proxy (or the packed page with `SparDevServer=false`) and page security as the window; the dev session's record `obj/spar-loopback.json`, owner-only, held while a run lives, continued within 4 hours, a new session keeping the port with a new token and opening the browser once (`SPAR_LOOPBACK_BROWSER`, a command or `none`, the system's handler otherwise); `SPAR_LOOPBACK_PORT` and `SPAR_LOOPBACK_TOKEN` for an orchestrator; the page waits for its backend's next run (`X-Spar-Run`, `POST /_spar/session`) and reloads once, never in a loop; Linux's no-display message names `dotnet run -lp Loopback`; the Notebook's `Desktop` and `Loopback` profiles; on both OSes in headless Chromium: one browser request per session, the reload 771 ms (Windows) and 891–906 ms (Linux) after the new run listened, wrong tokens and hosts refused, the overrides used, 0 violations; the Production Notebook 5,244,416 B (512 B more) with none of it; decision "Loopback in the development loop (implementation record; choices for review)", `docs/evidence/m1d-loopback.md`. Left: the system's default-browser handler (never run), `dotnet watch`'s restarts (step 3; it did not restart in three tries), Ctrl+C in a Windows console.)
3. **`dotnet watch` and Hot Reload:** the Hot Reload signal with its toast, and a check that contract and DTO edits always restart instead of patching (RR). F5 debugging of the `Desktop` profile in Visual Studio and VS Code (RR). (built after the user decisions of 2026-11-22, decision "M1d step 3's shape: dotnet watch and Hot Reload": the core's `Spar.HotReload.BackendUpdates`, named by `[assembly: MetadataUpdateHandler]` and acting only in a Development build on a runtime that applies updates, numbering each applied update and naming its types; both desktop hosts send `backend-updated` to the current document and loopback to every open one, each logging `Hot Reload applied revision N (types)`; the SDK's `onBackendUpdate(handler)` and the development overlay's toast (a shadow root with a constructed stylesheet, 8 s, dismissable, three at most), turned off by `configureSpar({ backendUpdateToast: false })`, all behind `import.meta.env?.DEV === true`, so `vite build` drops them; `fakeSpar().backendUpdate` for page tests; the Notebook fetching its list again on each update. Contract edits restart: in a Development build the generator adds the enum `SparContractShape` whose one member is named from a hash of the generated contract code, so any edit that changes it (a DTO's or an error case's properties, a command's name, request, result or limit, the page security) is Hot Reload's rude edit `ENC0020`, and `dotnet watch` rebuilds (the TypeScript client regenerated) and restarts; without it such an edit was only the warning `ENC0118`, which an interactive `dotnet watch` patched. On the Notebook, both OSes: a method body applied, the page told, the toast shown and turned off, in the window (WebView2, WebKitGTK) and on loopback (Chromium); 0.07–0.23 s from the save to the event once warm (0.7–2.7 s for the first edit), against the 4 s budget; 8 contract restarts per OS (4 edits and their restores), each with `ENC0020` and a regenerated client, 9.1–14.6 s to the new run on Windows (5 s of it `dotnet watch` waiting for a `WinExe` app that cannot see its Ctrl+C, then killing its tree, Vite included) and 3.1–4.8 s on Linux (`SIGTERM`, a clean exit); F5's profiles checked as an IDE starts the apphost, and a 30 s process suspension with no hung-page dialog; the Production Notebook 5,244,928 B with none of it, by the boundary test's new markers; decision "dotnet watch and Hot Reload (implementation record; choices for review)", `docs/evidence/m1d-hot-reload.md`. Follow-up built after the user decisions of 2026-11-22 (decision "Step 3's two follow-ups"; implementation record "Step 3's follow-ups: the parent's console and the reload guard"): a Development `WinExe` app attaches to its parent's console when it has one and closes on its Ctrl+C as on the close button, so `dotnet watch` restarts it at once and Vite is reused (Windows contract restarts 4.3–5.4 s to the new run, from 9.1–14.6 s; exit 0 in about 80 ms); and the loopback page's reload counts against the loop guard only when its document gets no `open`, so quick restarts always reload. Left: F5 in both IDEs (the user's table), interactive `dotnet watch` on Windows, a contract library's edit under `dotnet watch`, a real terminal's Ctrl+C.)
4. **Tests in the template:** the two test projects of the consumer model with the template defaults of section 5, and `@spar/app/testing` for page tests. (built after the user decisions of 2026-11-22, decision "M1d step 4's shape: tests in the template": the template's content in `src/Spar.Templates/content/spar-app/`, where step 6's package and `template.json` will go: `MyApp` (one contract, `GreetingService` with a declared error, and its React + TypeScript + Vite page in `frontend/` with the fixed `@spar/app` `file:` dependency, the Spar Vite plugin and a committed lockfile), `MyApp.Tests` (command tests through `SparTestApp` and the typed client), `MyApp.EndToEndTests` (a browser test with a class fixture's Chromium, a window test and a black-box test, each class with its `Surface` trait; the browser files left out of the NativeAOT lane) and page tests in `frontend/src/greet.test.ts` (Vitest, `@spar/app/testing`, `npm test`); results under the test project's `obj/test-results/` from packages (Spar.Sdk's `--results-directory`, `SparTestResultsDirectory`; TRX in source mode only), no `TestResults/` left; `[assembly: CaptureConsole]` in each test project's own `TestSettings.cs`; xUnit1051 a warning that the template's `TreatWarningsAsErrors` and `MSBuildTreatWarningsAsErrors` make an error; the trait check: `SparTestApp.StartAsync` refuses the Window or Browser surface for a test without `[Trait("Surface", "Window")]` or `[Trait("Surface", "Browser")]` (method, class or assembly, as xUnit merges them, read by the teardown hook in both lanes), Spar's browser tests given the trait; `Spar.PackageTests`' main consumer is now that content with `MyApp` renamed `Notes` (the string-built end-to-end and black-box projects are gone; the central and library consumers keep the string-built app), running the fast tests, their NativeAOT lane, `npm test`, and the browser, window and black-box invocations, and a window test without its trait failing: 18 of 18 in 3 min 1 s on Windows and in 4 min 35 s on Linux (WSL), the window and black-box runs included; decision "Tests in the template (implementation record; choices for review)", `docs/evidence/m1d-template-tests.md`. Left: `template.json`, `dotnet new`, the launch profiles and the guide (step 6); the Linux package tests' window and black-box runs on CI's hosted runner, which has no WebKitGTK and skips them.)
5. **The page side of start-up (section 3d):** the theme style and the optional splash in the Vite plugin, with the animation-frame mechanism confirmed. (built after the user decisions of 2026-11-22, decision "M1d step 5's shape: the page side of start-up": the client step reads `spar.Window(w => w.Background(light, dark))` from `Program.cs` as it reads the page security (`WindowColorsAnalysis`, SPAR106 for a colour it cannot read) and writes `theme.json` into `@spar/app`; the Vite plugin adds, in an `order: "post"` HTML transform, `<meta name="color-scheme">` unless the page has one and `<style id="spar-theme">` (the window colours under `:where(html)`, the dark one under `prefers-color-scheme`) to every page, and to a page with `#spar-splash` `<style id="spar-splash-style">` (an opaque cover in the window colour whose children fade in after the delay, `step-start` under reduced motion) and `aria-busy` on `<body>`, the defaults 350/400/120/150 ms set with `spar({ splash: { … } })`; every host hashes both styles from the served HTML by their exact opening tags into `style-src` (Vite's nonce on the development server); `connection.ready()` is the only readiness, once per document, at once without a splash, else after the splash's removal and two frames, so the host's `ui-ready` came 16–32 ms (WebView2) and 9–17 ms (WebKitGTK) after it left; the frame mechanism, measured frame by frame on both engines (22 starts × 5 runs each, 0 wrong-colour frames, the mark never twice): WebView2 animates the mark on its compositor through long tasks, WebKitGTK under Xvfb only in the page's frames, where the spike's timeline count left a mark due during 600 ms of work on screen 111–126 ms and one frame request at the bundle's start did not change that, so the SDK requests frames from `connectSpar` while the page has a splash until the one that renders the mark and counts the minimum from it (or from now), every start then keeping it at least 512 ms on screen, at a cost of up to 400 ms after a slow bundle; the SDK's `setColorScheme` as the host's own command `spar.setColorScheme` (declared error `notSaved`), saved and applied at once on both hosts (window colour, title bar, WebView background, `prefers-color-scheme`), saved only on loopback, answered by `fakeSpar()`; the Notebook's own splash; the template's commented-out example; the start-up probe `tests/apps/StartupProbe` with `StartupTests` (6 on each OS) and the explicit `StartupFrameTests`; `docs/app-model.md` 6.3 without the manual mode and its open question; decision "The page side of start-up (implementation record; choices for review; 2026-11-22)", `docs/evidence/m1d-page-startup.md`. Left: an on-screen window and a real Linux desktop with a GPU (the user's table), WebView2's first-frame hold of the spike (not reproduced in test windows), a real slow download, reduced motion on the engines.)
6. **User project and tooling:**
   - the template `dotnet new spar-app` (React + TypeScript + Vite first, `--platforms windows,linux`), with `TreatWarningsAsErrors` and `MSBuildTreatWarningsAsErrors` on: `frontend/` inside the app project (`SparFrontendPath`), `Spar.Sdk` in `global.json`, the launch profiles, the local tool manifest;
   - the fixed `@spar/app` `file:` dependency and the Spar Vite plugin;
   - the two test projects;
   - the basic `spar doctor`, which also finds a Node installed through a version manager (RR), and `spar init frontend`;
   - a from-scratch guide.

   (6a built after the user decisions of 2026-11-22, decision "M1d step 6's shape: the template package and the spar tool": the package `Spar.Templates` (`src/Spar.Templates`, `PackageType` Template, packed with the seven others at their version, nothing compiled), whose `dotnet new spar-app` takes `--platforms both|windows|linux` (`SparPlatforms`, always written; `both` by default), `--app-id` (`SparAppId`, by default `com.example.<name>` made valid) and `--no-end-to-end-tests`; the new app's `global.json` names the .NET SDK (11.0.100, `latestFeature`) and `Spar.Sdk` at the package's own version, which the template engine writes from two constants the pack fills into `template.json`; `Properties/launchSettings.json` (`Desktop` first, `Loopback`), `<name>.slnx` with the projects the options chose, a `.gitignore`, no `nuget.config`; one derived name for files and paths (`-n my-app` is `my_app` throughout, where `sourceName` broke the solution's paths); `Spar.PackageTests` installs the packed template into a hive of its own and makes its main consumer with `dotnet new spar-app -n Notes`, plus a new app without the end-to-end project (its `dotnet test`, 2 tests) and one for one OS (it builds): 23 of 23 on Windows in 3 min 33 s and on Linux in 4 min 47 s; the guide `docs/guide/getting-started.md`, its commands run from packages outside the repository on both OSes (a new app's window `ui-ready` 12.7 s after `dotnet run` with its first build on Windows, its `dotnet watch` body edit applied in 0.75 s (Windows) and 0.39 s (Linux), the loopback page greeting through the backend in headless Chromium, the published executables 4,739,072 B (Windows) and 4,671,672 B (Linux) at `ui-ready` in 356 and 220 ms); decision "The template package (implementation record; choices for review; 2026-11-22)", `docs/evidence/m1d-template-package.md`. Left: 6b, the `spar` tool (`spar doctor`, `spar init frontend`) with the minimal build identity, the template's local tool manifest (`.config/dotnet-tools.json` naming the tool at the package's own version, added with the tool so that `dotnet tool restore` never names a package that does not exist yet; `NewAppTests` then expects it) and the guide's short tools section; the template's CI workflow (proposed with the record); F5 of a new app in both IDEs (the user's table).)

   (6b built after the user decisions of 2026-11-22, decision "M1d step 6b's shape: the spar tool": the minimal build identity, a marked block `[spar-build-identity/1 variant=… revision=… dirty=… fingerprint=…]` the generator writes into every app as a UTF-8 literal (`Spar.BuildIdentity.g.cs`, its own file, so Hot Reload's shape never changes with it), from the variant, the SDK's `SourceRevisionId` and one `git --no-optional-locks status --porcelain` of the work tree per build (none outside a work tree; a design-time build reads the last build's record), read from a NativeAOT executable, a CoreCLR assembly and through an apphost's DLL, and written by every host in its first line; the no-op build of the Notebook +0.14 s (0.695 s against 0.555 s, warm), the Production Notebook +5,632 B; the tool `src/Spar.Tool`, package `Spar.Tool`, command `spar` (`dotnet spar …` through the template's new `.config/dotnet-tools.json` at the package's own version, `dnx Spar.Tool …` without it), framework-dependent and AOT-clean (365,974 B with the WebView2 loaders): `spar doctor` with the machine (the SDK against `global.json`, Spar.Sdk and the tool's version, Node and npm and a version manager's Node off `PATH`, WebView2 through the loader and NativeAOT's C++ tools on Windows, GTK 4, WebKitGTK 6.0, the sandbox tools, ICU, OpenSSL, `clang` and zlib on Linux with apt and dnf commands), the project (the frontend folder, `@spar/app`, the plugin, the scripts, the lockfile and `node_modules` by the build's own rule, the type-check's scope, the snapshot, the profiles) and the identity (`--app`, or the newest build under `bin/`), stable ids, `--json`, exit codes 0/1/2/64/70; `spar init frontend` wiring a Vite frontend as text edits shown as a diff and asked about (`--yes`; nothing without a terminal), `SparFrontendPath` when needed, `npm install --ignore-scripts`, the snippet when `vite.config` is too unusual (exit 3), and `--framework react|vue` through `npm create vite@9.3.4` staged under `obj/`; the guide's section 8, its commands run from packages on both OSes; `Spar.Tool.Tests` (79), `ToolTests` in the package tests (28 of 28 on Windows); decision "The spar tool (implementation record; choices for review; 2026-11-22)", `docs/evidence/m1d-spar-tool.md`. Left: the template's CI workflow (still proposed), the build's type-check following a scaffold's project references (proposed: Vite's `tsconfig.json` gives `tsc --noEmit -p .` no file), NativeAOT tool packages, doctor on machines that really lack something, init's question in a real terminal.)
7. **Runtime choices:** documented and tested. They are per-app settings in the app's own project file; Spar never turns them on for an app (user, 2026-11-14). The SqlClient items are the SQL Server tool's settings, shown as a documented recipe, not Spar defaults.
   - CoreCLR publication (framework-dependent, and self-contained single file);
   - an app accepting its own AOT warnings. With the SDK default `TrimmerSingleWarn=true`, SqlClient 7.1.2 reports only 4 assembly-level warnings (IL2104 ×3, IL3053), so a suppression of those hides whole assemblies (`docs/evidence/sqlclient-aot`);
   - `InvariantGlobalization=false`;
   - **SqlClient as a single file on Windows** (`docs/evidence/sqlclient-aot`): `<RuntimeHostConfigurationOption Include="Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows" Value="true" Trim="true" />` plus `<PackageReference Include="Microsoft.Data.SqlClient.SNI.runtime" ExcludeAssets="all" PrivateAssets="all" />`. The publish folder is then the exe alone, and every feature check passed. Without the switch the SNI DLL is a mandatory sidecar: the exe alone fails at the first `Open` with `DllNotFoundException` for `Microsoft.Data.SqlClient.SNI.dll`, and the package has no static library. Not tested with managed networking: integrated authentication, named pipes, shared memory.

   (built after the user decisions of 2026-11-23, decision "M1d step 7's shape: runtime choices": the guide `docs/guide/publishing-choices.md`, linked from the getting-started guide's section 7, with six project blocks each marked `<!-- project-snippet: name -->` (`coreclr-framework-dependent`, `coreclr-single-file` with `IncludeNativeLibrariesForSelfExtract`, `accept-aot-warnings` (`WarningsNotAsErrors` `IL2104;IL3053`, which reaches ILC as `--nowarnaserr` and MSBuild as `MSBuildWarningsNotAsErrors`'s default, so the accepted IDs print as warnings on every publish), `globalization`, `sqlclient-package`, `sqlclient-single-file`, the SNI package with its own `Version`), read from the page and added to new apps by `Spar.PackageTests`; three SDK changes the shapes needed: the WebView2 loader's item `ExcludeFromSingleFile` unless the app sets `IncludeNativeLibrariesForSelfExtract` (a single-file publish was NETSDK1236), a black-box test project copies the app's whole publication but its debug symbols (it copied the executable alone), and Spar's test projects skip the .NET SDK's self-contained reference check (a self-contained app's tests were NETSDK1151), as the SDK does for VSTest projects; the package tests' new consumers, run beside the main one: a framework-dependent and a single-file app, each published, its identity read by `dotnet spar doctor --app` and started to `ui-ready` through its own black-box tests with a start-time test (the NativeAOT row from the main consumer's), and a SqlClient 7.1.2 app whose NativeAOT publish fails without the accepted warnings, passes with the recipe showing `IL2104` ×2 and `IL3053` as warnings, is the executable alone, and whose probe gets `SqlException` against a closed loopback port (`NotSupportedException` in invariant mode, and on Windows `DllNotFoundException` for the executable alone without managed networking): 38 tests on Windows in 2 min 37 s to 3 min 16 s and on Linux (36 passed, 2 Windows-only skipped) in 3 min 30–38 s; the template's app 4.7 MB with NativeAOT (378 ms to `ui-ready` on Windows, 201 ms on Linux), 1.8/1.6 MB framework-dependent (423/263 ms), 81.2/79.0 MB as a single file (441/265 ms), culture data +218,112/+185,424 B; decision "Runtime choices (implementation record; choices for review; 2026-11-23)", `docs/evidence/m1d-runtime-choices.md`. Left: Spar's test and development code in a CoreCLR publication, switched off by its runtime configuration but not removed (accepted for now; to look at: moving it into assemblies that only the Development and Test variants reference, decision "Step 7's two findings"), integrated authentication, named pipes and shared memory with managed networking (not tested; SqlClient's documentation calls the switch one for testing and debugging), a real SQL Server (by decision), a machine without .NET for the single file, CoreCLR cross-publishing, CI.)

**Exit:**
- `dotnet run`, `watch`, `test` and `publish` work in the repo and in the package-only consumer, on Windows and Linux.
- A new app made from the template builds, runs, tests and publishes from packages only, and F5 starts it under the debugger in Visual Studio and VS Code.
- The template's command, browser and window tests pass on both OSes, and its NativeAOT lane publishes and passes.
- The M1d budgets are measured and recorded.
- Evidence is recorded for each result.

(Exit work done 2026-11-24, after the user decisions "M1d exit's shape": every budget measured on both OSes (decision "M1d budgets measured at the exit (implementation record; 2026-11-24)", `docs/evidence/m1d-exit.md`): the no-op build met (1.32 s Windows, 0.48 s Linux); **Hot Reload's first edit of a session on the Notebook missed on Windows** (4.70 s median, 3 of 4 over 4 s; Linux 2.93 s), so by the user's decision the budget is read on a new app from packages, 0.85 s, met, with the Notebook's figure recorded beside it; **the browser test at its budget on Windows** (247.8 and 250.3 ms), with the M1a commit measuring the same on this machine today, recorded as met with the machine's slowdown as the cause; every other line met. The template's CI workflow built and run from packages (decision "The template's CI workflow (implementation record; choices for review; 2026-11-24)"), accepted as built (decision "M1d exit's budgets and the CI workflow (user decisions, 2026-11-24)"). Left: the user's checks, prepared in `docs/evidence/m1d-exit/user-checklist.md` (the Notebook's F5 in both IDEs, a new app's F5, `spar init frontend` in a real terminal, the start-up page on an on-screen window); M1d closes when they are reported. Reported on 2026-11-24, passed, with what they left in two rows of the table (decision "The checks at the PC at the M1d exit"). The IDE checks were run by the agent on 2026-11-24 at the user's request (decision "The IDE checks at the M1d exit"): passed but for what it could not see in the app windows and VS Code's Hot Reload, which applied nothing; eight findings recorded there. The checklist's new app is in `%TEMP%\spar-guide-m1d6b\work\Notes`, the 6b script's folder, which has the tool manifest's package, not 6a's in the table's row.)

### M2: agent facilities

- Devtools endpoint, `spar dev` with reload, `spar snap`, scenes and `TimeProvider`, the agent guide, and the evaluation. Exactly one interactive surface was to survive; after the evaluation both are kept, the CLI primary and MCP opt-in (decision "Both devtools surfaces kept").
- The optional OpenTelemetry layer, client telemetry through the backend, and the Aspire dev experience.
- If M1 shows agents need it sooner, a minimal `spar dev` (build plus reload) can move into M1.

**Decide first** (settled with the user 2026-11-25, every recommendation taken; decision "M2's decide-first questions"):
1. **The slices.** Decided: M2a the devtools core and its first surface; M2b `spar dev`; M2c `spar snap` and scenes; M2d the optional OpenTelemetry layer, client telemetry and Aspire; M2e the agent guide, the app-author plugin and the evaluation. Each slice has its own exit, as in M1. Not taken: one M2 branch.
2. **The surfaces before the evaluation** (section 6, "Only one interactive surface survives"). Decided: one devtools core in C#, with the `spar` CLI and an MCP server as thin adapters over the same commands, so the evaluation compares them on equal terms and the loser is deleted. Not taken: the CLI only, with MCP built only if the evaluation shows a gap; or MCP only.
3. **How a tool reaches the running app.** Decided: a local socket with an owner-only ACL (a named pipe on Windows, a Unix socket in the app's runtime folder on Linux), found through the session lockfile with its bearer token. A browser cannot reach it, and it opens no port. Not taken: HTTP on loopback with the `Host` check (decision "Wrong `Host` on loopback: 403") and the token; or the relay the app connects out to (research review, "Discuss (M2)").
4. **Page input from the devtools on the developer's own desktop.** Decided: in-process CDP `Input.*` on Windows (trusted, as the Window surface does), and the injected DOM script on Linux, with each result saying the input was synthetic. XTEST stays in tests: on a real desktop it moves the user's own pointer, and it does not exist on Wayland. Not taken: the DOM script on both, for identical behaviour.
5. **What `spar dev` is.** Decided: Spar's own supervisor, not a wrapper of `dotnet watch`. It builds, starts the app with the development server kept across restarts, and on `reload` builds again and returns the compiler diagnostics at file and line in-band, or restarts the app. Every process it starts goes in a job object (or a process group on Linux) from creation, with a closed stdin (research review, "Child processes"). Hot Reload stays with `dotnet watch` and the IDEs. Not taken: drive `dotnet watch` and report what it applied; or offer both modes.
6. **Where scenes live.** Decided: in the app's test project, as C# beside the tests, run by `spar snap` through the test host (the app's own `Program.cs` with service overrides, the safety defaults and a fixed `TimeProvider`), so the app's own builds carry no scene code (the production boundary rule). Not taken: Development-only code in the app; or data files that the app loads.
7. **The Aspire experience.** Decided: first a documented recipe (an Aspire AppHost that starts the Spar app as an executable resource with the dashboard's OTLP variables), and a hosting package only if the recipe needs more than a few lines. Not taken: a `Spar.Aspire.Hosting` package from the start.
8. **The evaluation's runs** (section 6, "Evaluation"). The agent and its version, the task set, repeats per profile and the token budget were the user's call. Decided: Claude Code headless, 10 tasks on the Notebook and a new app, 3 profiles (plain `dotnet`, `spar` CLI, `spar` MCP), 3 runs each, reporting pass rate, tokens and time.
9. **M0's leftover: deleting `spikes/`** after moving its evidence to `docs/evidence/` (M0 close-out, item 8). 65 spikes remain, cited by 34 files under `src/`, `tests/`, `eng/` and `samples/` (mostly comments naming their evidence) and 17 more in the design records and skills. Decided: early in M2, as its own change: move each `RESULTS.md` and `results/` to `docs/evidence/`, point every citation there, then delete. Not taken: leave it to M4. (Done: decision "`spikes/` deleted".)

#### M2a: the devtools core and the CLI

The tools of section 6 (`tree`, `screenshot`, `click`/`fill`/`waitFor`, `contracts`, `call`, `calls`, `logs`, `version`) in one C# core inside the app, reached over the local socket, with the `spar` CLI as the first surface; the research review's devtools rules apply (target identity and `stale_target`, `duplicate_id` never replayed, a timeout means unfinished, password fields redacted, bounded results, images as content, each UI action linked to the calls it caused, errors at file and line, schemas).

**Decide first** (settled with the user 2026-11-25, every recommendation taken; decision "M2a's decide-first questions"):
1. **Which builds carry it, and when it is on.** Decided: Development builds only, behind a feature switch trimmed from every other variant and checked by the production boundary test; on in every Development run, since the owner-only socket and the token are the gate, with `SparDevtools=false` in the project to leave it out. Not taken: off unless the run is started with it (by `spar dev`, or a variable or launch profile for the IDE's F5); or also in Test builds.
2. **Where a tool finds the running app.** Decided: `obj/spar-devtools.json` in the app's project, owner-only like `obj/spar-loopback.json`, holding the process id, the run id, the socket's path, the token and the build identity, removed at exit and recognized as stale by its process and run; the CLI looks from the current folder or `--project`, as `spar doctor` does. Not taken: the app's per-user data folder, which also finds an executable started away from its project.
3. **The protocol on the socket.** Decided: newline-delimited JSON-RPC 2.0 (one request per line, ids unique per connection), since the MCP adapter of M2e maps onto it almost one to one; bounded results, an image as base64 PNG inside the result. Not taken: HTTP/1.1 over the socket; or the bridge's own message encoding.
4. **One page engine for tests and devtools.** Decided: the window tests' engine (`PageEngine.js`: roles and accessible names, labels, text, test ids, actionability, in an isolated script world on both hosts) moves from `Spar.Testing` into the hosts, behind the devtools and test switches, so `tree`, `click`, `fill` and `waitFor` find elements exactly as the tests' locators do. Not taken: a separate script for the devtools.
5. **How a command names an element.** Decided: `tree` gives each element a short reference (`e12`) valid for the current document, a reference from an earlier document answers `stale_target`, and every action also takes a locator (role and name, label, text, test id) as the tests do. Not taken: locators only; or references only.
6. **`call`, `calls` and `logs`.** Decided: `call` runs any command of the app's contracts through the page's own dispatch (a DI scope of its own, `ISparCall` saying the caller is the devtools), needing no page; `calls` lists the last 200 calls with timing, outcome, origin and the UI action that caused them; `logs` merges the backend log, the page's console and errors, and CSP violations, each tagged by source, in UTC, bounded, with `--since`. Not taken: no `call`, so the backend is reached only through the page.
7. **The CLI's shape.** Decided: flat commands, `spar tree`, `spar screenshot [--out file]`, `spar click <target>`, `spar fill <target> <text>`, `spar wait <target>`, `spar contracts`, `spar call <contract.command> [json]`, `spar calls`, `spar logs`, `spar version`; text by default and `--json`, with the exit codes of `spar doctor`. Not taken: grouped as `spar devtools <tool>`.
8. **What `screenshot` captures.** Decided: the page as PNG (CDP `Page.captureScreenshot` on Windows, `webkit_web_view_get_snapshot` on Linux), which includes a page-drawn title bar; no other window or desktop pixels. Not taken: the whole window from the OS, native frame included.

**Build** (all five built 2026-11-26; decision "M2a: the devtools (implementation record; choices for review; 2026-11-26)", `docs/evidence/m2a-devtools.md`):
1. **The core's frame:** the `Spar.Devtools.IsSupported` switch and `SparDevtools` in Spar.Sdk (on in Development, off and trimmed elsewhere); the local socket (a named pipe on Windows, a Unix socket on Linux) with owner-only access and a peer check; `obj/spar-devtools.json`; newline-delimited JSON-RPC 2.0 with `initialize` and its token; `version`.
2. **The backend tools:** `contracts` (the catalog's commands and the contract snapshot, embedded in Development builds), `call` (the dispatcher with the devtools as caller, which `ISparCall` gains), `calls` (the last 200 calls with their origin) and `logs` (the backend log, the page's console and errors, and CSP violations).
3. **The page tools on both hosts:** the page engine moved into Spar, the hosts' page automation shared with the window tests; `tree` with references, `click`, `fill`, `wait` and `screenshot`; trusted input through CDP on Windows, synthetic events from the engine on Linux; each action with the calls it caused.
4. **The CLI:** the flat `spar` commands with text and `--json`.
5. **Tests and evidence:** unit tests of the core and the CLI, the tools against a Development app on both hosts, the production boundary, the AOT lane, the static-state list, `docs/evidence/m2a-devtools.md`, a user guide page.

**Exit:** every tool answers from the `spar` CLI against a Development build on Windows and Linux (the backend tools on loopback too), the refusals carry their reasons, a Production executable carries none of it (the production boundary test), and the evidence and the user guide are written.

#### M2b: `spar dev`

Spar's own supervisor (decision "M2's decide-first questions", 5): it builds the app's Development variant, starts it, and on request builds again and either restarts the app or returns the compiler diagnostics at file and line; the development server is kept across restarts (the app already reuses the one `obj/spar-dev-server.json` records), every process it starts is in a job object (Windows) or a process group (Linux) from creation, with a closed stdin. Hot Reload stays with `dotnet watch` and the IDEs.

**Decide first** (settled with the user 2026-11-26, every recommendation taken; decision "M2b's decide-first questions"):
1. **How a reload is asked for.** Decided: an explicit `spar reload`, which reaches the running `spar dev` over an owner-only local socket of its own, found through `obj/spar-dev.json` with a token (the devtools' transport and protocol), so an agent reloads when its edits are complete and never gets a build of a half-saved change. Not taken: `spar dev` also watches the project's files and reloads on save (`--watch`); or only file watching.
2. **What happens to the running app while it rebuilds.** Decided: the app keeps running until the new build succeeds. `spar dev` builds the ordinary Development output in `bin/`, starts the app from a copy of it (so on Windows the build never meets a locked file, and the IDE can build meanwhile), and swaps only after a successful build; a failed build leaves the old app running and answers with the diagnostics. Not taken: stop the app, build, start it again, so a failed build leaves nothing running.
3. **How the app is stopped for a restart.** Decided: a devtools request that runs the host's own session end (the path Windows' `WM_ENDSESSION` and Linux's `SIGTERM` take: close guards within their budget, the services disposed, 4 s at most), then the app's process tree is killed if it is still there; an app built with `SparDevtools=false` is killed at once. Not taken: kill at once always; or the OS's session end from outside (`WM_ENDSESSION` to the window, `SIGTERM`), which a loopback app on Windows lacks.
4. **Where the app's window appears.** Decided: on the user's desktop; later restarts take the previous window's place and size and do not take the focus; and `spar dev --private` runs the app where the user cannot see it (a desktop of its own on Windows, as M2a's evidence did; a private Xvfb on Linux), where the devtools still work. Not taken: the desktop only, with restarts not taking the focus; or the desktop with plain restarts.
5. **Which run it starts.** Decided: a launch profile from `Properties/launchSettings.json`, as `dotnet run` and the IDEs read it (`spar dev -lp Loopback`; by default the first profile that runs the project), so the environment and arguments match F5; `spar dev` starts the built executable itself, not through `dotnet run`. Not taken: a `--host window|loopback` option and no profiles.
6. **When `spar reload` answers, and with what.** Decided: after the build and, when it succeeded, once the new run reports `ui-ready` (or exits, or 60 s pass), so the next `spar tree` finds the new page; the answer lists the errors and warnings at file, line and column (C#, Spar's diagnostics and the TypeScript type-check, all from MSBuild's own diagnostics), the build's time, the new run id and the start time, or the app's exit code and last output lines when it failed to start; text or `--json`, with `spar doctor`'s exit codes (0, 1 warnings, 2 errors). Not taken: answer right after the build, without waiting for the page.
7. **`spar dev`'s lifetime.** Decided: one `spar dev` per project (a second one says where the first runs and exits 64); it runs in the foreground, printing the app's output and each reload's result, until Ctrl+C or `spar dev --stop`, which ends everything in its job; when the app exits on its own (its window closed), `spar dev` keeps running and says so, and `spar reload` starts it again. Not taken: `spar dev` ends with the app.

**Build** (all four built 2026-11-26; decision "M2b: spar dev (implementation record; choices for review; 2026-11-26)", `docs/evidence/m2b-spar-dev.md`, user guide `docs/guide/spar-dev.md`):
1. **The host side:** the devtools' `stop`, which runs each host's own session end (Windows' `WM_ENDSESSION` sent to its own window, Linux's `SIGTERM` path, loopback's Ctrl+C path); a Development build's Windows host takes `SPAR_DEV_WINDOW` (the previous window's place and size) for its first window.
2. **Processes:** one job object for the session on Windows (every child joins it at creation, in a process group of its own, with `NUL` as its input), a process group per child on Linux (`setsid`, killed with its parent); `--private` on a desktop of its own (Windows) or a private Xvfb (Linux).
3. **The supervisor:** the build (`dotnet build` with MSBuild's own file loggers for the diagnostics, its nodes and compiler server the session's own), the run's copy under `obj/spar-dev/`, launch profiles, the start and its `ui-ready`, the stop, the socket and `obj/spar-dev.json`; `spar dev`, `spar dev --stop` and `spar reload` with text and `--json`.
4. **Tests and evidence:** the tool's unit tests, the devtools' `stop`, the production boundary's marker, the smoke runs on both hosts, `docs/evidence/m2b-spar-dev.md`, the user guide.

**Exit:** `spar reload` answers on Windows and Linux with a failed build's diagnostics at file and line while the previous run keeps running, and with the new run at `ui-ready` after a good one; the restart goes through the session end; nothing `spar dev` started outlives it; a Production executable carries none of it (the production boundary test); the evidence and the user guide are written.

#### M2c: `spar snap` and scenes

A one-shot capture (section 6, `docs/design/agents.md`): `spar snap` runs a named scene of the app, writes a PNG of its page, its accessibility tree and the bridge calls it made, then exits; no session, no port. Scenes are C# in the app's test project, run through the test host with its safety defaults and a fixed clock, so the app's own builds carry no scene code (decision "M2's decide-first questions", item 6). Determinism (risk F in `docs/design/testing.md`: clock, fonts, scale) is what makes a capture worth comparing.

**Decide first** (settled with the user 2026-11-26, every recommendation taken; decision "M2c's decide-first questions"):
1. **How a scene is written.** Decided: a static method in the end-to-end test project marked `[SparScene("new-page-dialog")]`, taking a `SparScene` whose `StartAsync<Program>(o => …)` starts the app on the Window surface with the scene's defaults (the fixed clock, light theme, a fixed window size) and the test's own options (service overrides, data), then drives the page with `app.Page` as a window test does; the capture is taken when the method returns, and the scene disposes the app. Spar's generator lists the scenes (no reflection, so the NativeAOT lane works), and every scene also runs as a window test, so a broken scene fails `dotnet test`. Not taken: an ordinary xUnit test that calls `app.SnapAsync("name")`, run by `spar snap` through `dotnet test --filter`; or a scene class with separate setup and steps methods.
2. **How `spar snap` runs one.** Decided: it builds the end-to-end project (Debug, so the app as its Test variant) and runs the built test executable with `--spar-scene <name> --spar-snap-out <folder>`, which Spar's generated code answers before the test framework starts (run the scene, write the files, exit with its own codes), so a capture costs one app start and no test platform. Not taken: through `dotnet test --filter-trait SparScene=<name>`, the files written by the test; or a separate scene runner project.
3. **Steps beyond the scene's own.** Decided: none: the steps are the scene's C#, and exploring the page by hand is `spar dev` with the devtools (`spar click`, `spar screenshot`). Not taken: `spar snap <scene> --steps <file>`, a list of devtools actions (`click`, `fill`, `wait` with the same targets) run after the scene, so an agent can capture a variation without writing C#.
4. **The fixed clock.** Decided: one instant per scene (`2026-01-15T09:30:00Z` unless the scene sets `scene.Time`), given to the backend as the test host's `TimeProvider` and to the page through the host-injected script (`Date`, `Date.now`), both advancing in real time from that instant, so timers and timeouts work and "edited 5 minutes ago" reads the same every run; timers are not frozen or fast-forwarded. Not taken: a frozen clock that the scene advances by hand; or the backend only.
5. **What keeps the image the same.** Decided: on the same machine and OS a scene gives the same PNG every run: the page at a fixed size (1280 × 800 CSS pixels) and a device scale of 1, light theme, `prefers-reduced-motion: reduce`, the caret hidden, and the capture taken once the page has been idle (no bridge call running, no animation, fonts loaded) for 200 ms; checked by a test that snaps twice and compares the bytes. Across machines and between Windows and Linux nothing is promised (fonts and rendering differ). Not taken: also bundle fixed fonts for scenes; or no idle wait.
6. **What it writes, and where.** Decided: `obj/spar-snap/<scene>/` in the end-to-end project (or `--out <folder>`): `page.png`, `tree.txt` (the devtools' tree format) and `tree.json`, `calls.json` (every bridge call with its timing and outcome), `problems.txt` (`app.Problems`, the page's errors and console messages); the command prints the folder and a one-line summary per scene. No comparison with a stored image in M2c. Not taken: write next to the test project as committed baselines and compare (`--check`); or print the files' contents.
7. **The command line.** Decided: `spar snap --list`, `spar snap <scene>...`, `spar snap --all`, with `--project` (the app or its end-to-end project; from the app, the end-to-end project is the one beside it whose `SparTestedApplication` names it and that has scenes), `--out` and `--json`; exit codes 0 written, 2 a scene failed (its exception and the last lines of its log), 64 a wrong command line. Not taken: grouped as `spar scene list` and `spar scene snap`.

**Build** (all four built 2026-11-26; decision "M2c: spar snap and scenes (implementation record; choices for review; 2026-11-26)", `docs/evidence/m2c-spar-snap.md`, user guide `docs/guide/spar-snap.md`, `docs/app-model.md` 6.15):
1. **The scene API** in Spar.Testing: `[SparScene]`, `SparScene` with its clock (the backend's `TimeProvider` and a script of the page's world), the fixed viewport at scale 1, reduced motion and software rendering for its window, the call recorder from the app's first call, and the capture (still, idle, PNG, tree, calls, problems).
2. **The generator:** the scenes' registration in a module initializer, the `--spar-scene-list` answer, one window test per scene, and SPAR110 to SPAR112.
3. **`spar snap`:** the end-to-end project found from the app or its own folder, its Debug build (or `--no-build`), the list, one capture per scene through the test executable's xUnit runner, `tree.txt`, the summary and `--json`.
4. **Tests and evidence:** the generator's and the tool's tests, `Spar.WindowTests`' scene tests (two captures the same bytes, both clocks), the Notebook's scenes, the smoke runs on both hosts.

**Exit:** `spar snap` captures the Notebook's scenes on Windows and Linux, two captures of each are the same bytes on the same machine, every scene runs as a test, a broken scene is a build error, Production builds carry none of it, and the evidence and the user guide are written.

#### M2d: the optional OpenTelemetry layer, client telemetry and Aspire

Section 6b (`docs/design/agents.md`): an opt-in layer that exports the backend's traces, metrics and logs over OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, a page module that sends the page's spans through the backend (each host serves `/_spar/otlp/*` on the page's own origin, 404 without the layer, and the layer forwards the bytes unchanged), `traceparent` from each page call to its backend span, and the Aspire dashboard as the development viewer. Settled since M0 (decisions "Optional OpenTelemetry layer", "Browser telemetry through the host: confirmed", "Browser telemetry: how the page starts it" and "M2's decide-first questions", item 7): the OpenTelemetry SDK and OTLP exporter in the layer; the relay's 503 for 5 s after a failure and no replay; the settings in the host-injected script on desktop hosts and `POST /_spar/otlp/config` beside the mount on loopback; the page chunk loaded lazily, only with the layer; no click spans and no `zone.js`, `traced(name, fn)` to group an interaction's calls; a bounded flush before a window closes; `OTEL_SERVICE_NAME`, with `-page` for the page; an Aspire recipe first, a hosting package only if it needs more than a few lines.

**Decide first** (settled with the user 2026-11-26, every recommendation taken; decision "M2d's decide-first questions"):
1. **How an app turns the layer on.** Decided: a package reference to `Spar.OpenTelemetry` and one call in `Program.cs`, `spar.Telemetry(otel => …)`, whose lambda takes the OpenTelemetry builder so the app adds its own instrumentation (HttpClient, SqlClient) and resource attributes; the build sees the reference and gives the page its module, so the page needs no code; nothing is exported until `OTEL_EXPORTER_OTLP_ENDPOINT` is set at run time. Not taken: the package reference alone, with fixed defaults and no code; or an MSBuild property (`<SparOpenTelemetry>true</SparOpenTelemetry>`) that adds the package.
2. **What the backend exports.** Decided: traces (Spar's `Spar` activity source, each bridge call's span, and what the app adds), metrics (Spar's `Spar` meter, `spar.call.duration`, and what the app adds) and logs (the app's and Spar's `ILogger` lines through Spar's logger factory, at the levels the app's log file has), with OpenTelemetry's standard variables honoured (`OTEL_TRACES_SAMPLER`, `OTEL_EXPORTER_OTLP_PROTOCOL`, `OTEL_EXPORTER_OTLP_HEADERS`, `OTEL_RESOURCE_ATTRIBUTES`). Not taken: traces only, metrics and logs as the app's own additions.
3. **What the page sends.** Decided: traces only: one span per bridge call (the parent of its backend span), the spans of `traced(name, fn)`, and the document's load; the page's errors and console messages already reach the backend's log (and so its OTLP logs) through the host, so the page exports no logs of its own. Not taken: the page's logs as well, through `/_spar/otlp/v1/logs`, as the spike did.
4. **The relay's limits.** Decided: only `POST /_spar/otlp/v1/traces` with `application/x-protobuf` (or JSON) is forwarded, behind the same origin, frame and token checks as the bridge; a body over 1 MiB is refused (413); each document may send 20 requests a second at most (429 past that); the bytes go unchanged to the endpoint with `OTEL_EXPORTER_OTLP_HEADERS` added. Not taken: the spike's 4 MiB and no rate limit; or every `/v1/*` signal.
5. **The Aspire recipe and its check.** Decided: a guide page with the AppHost (Aspire 13.x, the app started with `AddProject` and its launch profile, the dashboard's OTLP variables passed through), for the window and loopback profiles, with loopback advertising `127.0.0.1` rather than `localhost`; checked by a test outside the solution, like the package tests, that builds the recipe's AppHost against Spar's packages, runs the app headless under it and reads the app's and the page's spans from the dashboard's OTLP endpoint, run on demand and in CI's package-test job. Not taken: the recipe with a one-off evidence run only; or a `Spar.Aspire.Hosting` package from the start.
6. **The size it may cost.** Decided: accept the official SDK's cost, measured and recorded on the Notebook (the spike: about +4.3 MB for an app that already uses HTTPS, 27 KB gzip for the page chunk), with a budget line in the plan's table and the Spar-owned minimal exporter left parked. Not taken: build the minimal exporter now.

**Build** (all four built 2026-11-26; decision "M2d: the optional OpenTelemetry layer, client telemetry and Aspire (implementation record; choices for review; 2026-11-26)", `docs/evidence/m2d-telemetry.md`, user guide `docs/guide/telemetry.md`, `docs/app-model.md` 3.18 and 6.16):
1. **The core and the hosts:** `/_spar/otlp/*` on every host's origin (the route and its limits in `Spar`, the request answered on WebView2's `WebResourceRequested` with a deferral, on WebKitGTK's scheme handler with an asynchronous body read, on loopback behind the token), the page's settings in the host-injected script on the desktop hosts and `POST /_spar/otlp/config` on loopback.
2. **The layer:** `Spar.OpenTelemetry` with `spar.Telemetry(otel => …)`, the backend's traces, metrics and logs, the relay over OTLP/HTTP and gRPC with the configured headers and the 503 pause; `Spar.Sdk` giving the reference the SDK's version (a project reference from source) and telling the page's build.
3. **The page:** the core SDK's tracing hook (a span and `traceparent` per call, `traced`), the start beside `connectSpar`, and the chunk prebundled with OpenTelemetry's browser packages and their licences, loaded lazily only with the layer and an endpoint.
4. **Tests and evidence:** the route, relay and loopback tests, the SDK's tests against the shipped chunk, the Notebook's black-box test against an OTLP endpoint of its own on both hosts, the app model's check with the layer, the Aspire check in `Spar.PackageTests`, the size measured, the guide.

**Exit:** with the layer and an endpoint, a page call and its backend span share one trace on Windows and Linux; without an endpoint nothing is exported and the page loads none of the code; without the layer the bundle has none of it; the relay's limits hold on every host; the guide's Aspire recipe shows the app and its page in the dashboard from Spar's packages; the size is recorded; the evidence and the user guide are written.

#### M2e: the agent guide, the app-author plugin, the MCP adapter and the evaluation

Section 6 (`docs/design/agents.md`): the agent guide in Agent Skills format, shipped in the SDK and as the `plugins/spar/` plugin from a marketplace at the repository's root, its version following the SDK's; the MCP server as the second thin adapter over the devtools core (decision "M2's decide-first questions", item 2); the evaluation of 10 tasks on the Notebook and a new app, 3 profiles (plain `dotnet`, `spar` CLI, `spar` MCP), 3 runs each, reporting pass rate, tokens and time, in the .NET skills' `eval.yaml` format (item 8); the surface that loses deleted. What is known since: dotnet/skills keeps one `eval.yaml` per skill (`stimuli` with a prompt, deterministic graders such as `run-command`, `file-contains`, `output-matches` and `tool-calls`, an optional LLM-judged rubric, and `constraints` on turns, tokens and time), but its runner (Vally, not public) drives the GitHub Copilot CLI, not Claude Code; the official C# MCP SDK (`ModelContextProtocol.Core` 2.4.0, 2026-11-07) is marked AOT-compatible, with a stdio server transport and no hosting dependency.

**Decide first** (settled with the user 2026-11-26, every recommendation taken; decision "M2e's decide-first questions"):
1. **How the MCP server is built.** Decided: `spar mcp`, a command of the same `Spar.Tool`, serving MCP over stdio with `ModelContextProtocol.Core` (the low-level server, tools registered by hand, no reflection), each tool forwarding one JSON-RPC request to the running app's devtools socket or to `spar dev`'s, and the publish checked for zero AOT and trim warnings. Not taken: a hand-written MCP server over stdio (the socket's JSON-RPC maps onto it almost one to one, but the protocol's versions and its handshake are then Spar's to follow); a separate package.
2. **What the two surfaces cover.** Decided: the same set on both, so the evaluation compares surfaces and not features: the devtools' commands (`tree`, `screenshot`, `click`, `fill`, `waitFor`, `contracts`, `call`, `calls`, `logs`, `version`), `spar dev`'s `reload`, `spar snap` and `spar doctor`; `spar dev` itself is started by the agent in both profiles (MCP has no long-running command). Not taken: the devtools only on MCP.
3. **The guide's skills.** Decided: four skills, each written from the user guides and `docs/app-model.md` with compiled examples, under 500 lines: `spar-app` (contracts, `Result`, `Program.cs`, the page's calls, page security), `spar-dev-loop` (`spar dev`, `reload`, the devtools, `spar snap`, `spar doctor`; the surface the evaluation keeps), `spar-testing` (command, browser and window tests, the black box, scenes) and `spar-shipping` (publishing choices, telemetry, the size). Not taken: one large skill; one skill per guide page.
4. **How an app finds the guide.** Decided: the plugin in `plugins/spar/` with the marketplace file `.claude-plugin/marketplace.json` at the root, its version written from the SDK's at pack time; the same skills in the `Spar.Tool` package, which `spar skills` copies into the app's `.agents/skills/` for agents without plugins, writing only on change; the template's app gets a short `AGENTS.md` that names the commands and the plugin. Not taken: the skills inside `Spar.Sdk` only (a NuGet cache path is no place an agent looks); the plugin only.
5. **The evaluation's runner.** Decided: the `eval.yaml` format as dotnet/skills writes it (stimuli, deterministic graders, constraints; no LLM judge in the first run), run by a small runner of Spar's own (`eng/eval/`, a C# file-based app) that drives `claude -p` with JSON output per run, records pass, tokens, turns and time, and writes a Markdown and JSON report under `artifacts/eval/`. Not taken: Vally (not public, and it drives the Copilot CLI); an LLM judge for every task.
6. **The ten tasks and their graders.** Decided: five on the Notebook (find and fix a seeded bug seen only on the page; add a command and its button; explain a failing call from the logs; fix a CSP violation; change a layout and confirm it on a scene) and five on a new app from the template (add a contract with a declared error and handle it on the page; add a window test; add a scene and capture it; turn on telemetry; publish with NativeAOT and report the size), each graded by hidden checks run after the agent ends (a test file it never saw, a build, a command's output), never by the agent's own words. Not taken: tasks graded by an LLM judge.
7. **Where the 90 runs happen and what they may cost.** Decided: in Spar's Linux CI image with Node and Claude Code added, one container per run on a fresh copy of the task's app, no network but the model's API, the user's credentials passed by the user through the environment (never written to a file), a model the user picks (default: the current Sonnet), and a cap of 300k tokens and 20 minutes per run; Windows runs only for the tasks the Linux host cannot do, if any. Not taken: on this desktop in temporary folders (an agent with tool permissions on the developer's own machine); in Windows Sandbox (no GPU and slow starts, and the credentials would have to enter it the same way).
8. **How the surviving surface is chosen.** Decided: the higher pass rate wins; within one task (10 points), the one with fewer median tokens; within 10 % of those, the CLI (no client configuration). The loser's code, docs and tests are deleted in M2e, and the result recorded with every run's numbers. Not taken: keeping both.
9. **Spar's own skills (`.claude/skills/`).** Decided: their evaluations wait for M4 (performance and Sandbox skills come then); M2e evaluates the app-author skills only, each skill on at least 5 stimuli with and without the skill loaded, as dotnet/skills does. Not taken: evaluate every skill now.

**Build** (built 2026-11-26; decisions "M2e: the agent guide, the plugin, the MCP adapter and the evaluation (implementation record; choices for review; 2026-11-26)" and "Both devtools surfaces kept", `docs/evidence/m2e-evaluation.md`, user guide `docs/guide/agents.md`):
1. **`spar mcp`:** the devtools, `reload`, `snap` and `doctor` as MCP tools over stdio, each running the CLI's own command; opt-in.
2. **The skills and the plugin:** `spar-app`, `spar-dev-loop`, `spar-testing` and `spar-shipping` in `plugins/spar/`, their code blocks checked excerpts of built code; the marketplace at the root; `spar skills`; the template's `AGENTS.md`.
3. **The evaluation:** `eng/eval/`, fifteen tasks in two rounds, 135 runs; both surfaces kept.

**Exit:** the skills ship in the plugin and the tool at the SDK's version, with checked examples; the MCP server and the CLI give the same results; the evaluation is recorded with every run's numbers and the surfaces' outcome decided; the user guide is written. (Met 2026-11-26; the skills' own effect is not shown by the evaluation, see the evidence's "Not verified".)

### M3: communication breadth and the SQL Server tool

- **Streams and subscriptions** on both hosts, on the message kinds M1a defined: credits, in-band failures, the `events` slot, coalescing and resumption (section 2c and the table below), with trace context on them (section 6b).
- **Native services on both hosts,** each built from its decided API in section 3 and its example in `docs/app-model.md`:
  - file and folder dialogs with grants, drag and drop, the clipboard, credentials;
  - the page-drawn title bar, window placement, secondary and modal windows, zoom and find in page, screen-capture protection; with several windows on one UI thread, the session end held once per thread (one window's held `WM_ENDSESSION` holds every other under it), and a hung page's renderer ended without ending another window's page (windows of one profile can share a renderer once the browser's limit is reached; decision "Renderer sharing between test windows and the long-path failure");
  - the tray and close to tray; actions, context menus and shortcuts; native and JavaScript dialogs; opening links and files outside the app;
  - printing and print to PDF, taskbar progress and badges, power and session events, network status, resource usage;
  - log rotation, crash records and `diagnostics.collect()`, on the log file M1b added.

  The order follows what the SQL Server tool needs first. Each one's remaining host checks are listed with it in section 3.
- **Decided when M3 starts** (decision "Remaining decisions wait for their milestones"): serial groups for commands that must not overlap, a binary wire type, settings files, and the features still marked "to discuss" in section 3 (a native menu bar, notifications, deep links and file associations).
- **Windows Sandbox tests for app authors** (section 5, issue J, a proposal): the Sandbox trait, the fixture and one-off guest tasks on top of Spar's runner, decided with the user when M3 starts, because the tray, notifications and deep links register themselves with the system and must not be tested on the developer's machine.
- **The second consumer is the SQL Server tool** (its own repository, Spar through packages only). It shows that no framework code is app-specific, and exercises long cancellable copies, large result sets, live monitoring and credentials.
- **Its own settings stay in its own project** (user, 2026-11-14): `InvariantGlobalization=false`, the single-file SqlClient switch and SNI exclusion, and the AOT warnings it accepts are the SQL Server tool's choices. They are not Spar defaults or assumptions. Spar documents them as a recipe for apps that use SqlClient.
- Its data-layer findings are already known (see `docs/pitfalls.md`):
  - transactions for cancellable bulk copies. `BatchSize = 0` is not atomic: without a transaction a cancel still kept about 310,000 rows, and it was slow to cancel (0.8–1.0 s, 0.3–0.4 s with `TableLock`) against 34–51 ms with 50,000-row batches. A large copy that must cancel quickly uses bounded batches (`docs/evidence/sqlclient-tool`);
  - `SqlCommand.Cancel()` on the source;
  - `nvarchar` parameters;
  - Kerberos-only integrated authentication on Linux;
  - the ICU and OpenSSL checks.

**Decide first** (settled with the user 2026-11-27, every recommendation taken; decision "M3's decide-first questions"):
1. **M2 before M3.** Decided: PR #6 leaves draft and you merge it (all checks green, every commit signed), and M3 branches from `main` as `m3`; until then the drafts sit on `m3` cut from `m2`'s tip and are rebased. Not taken: building M3 on top of an unmerged M2.
2. **The slices,** in the order the SQL Server tool needs them, each with its own exit as in M2. Decided: M3a streams and subscriptions (the wire, both hosts, the SDK, the typed test clients, resumption, trace context); M3b serial groups, binary data and settings files; M3c files (file and folder dialogs with grants, drag and drop, the clipboard, credentials); M3d windows (the page-drawn title bar, placement, secondary and modal windows, zoom and find, screen-capture protection, the session end and renderer isolation across windows); M3e menus and dialogs (actions, context menus, shortcuts, native and JavaScript dialogs, opening links and files, the tray and close to tray, the Sandbox tests for app authors); M3f system and diagnostics (printing and PDF, taskbar progress and badges, power and session events, network status, resource usage, log rotation, crash records, `diagnostics.collect()`). Not taken: three large slices; one per service.
3. **The SQL Server tool.** Decided: a repository of its own that you create, using Spar only as packages from a local feed this repository packs (a script in `eng/`) until Spar is published; it starts after M3a with saved connections and a cancellable copy with progress, and gains each slice's features as they land, its own findings becoming pitfalls and decisions here. Not taken: a folder in this repository (it must prove Spar works from packages alone); building it only at the end of M3.
4. **Serial groups.** Decided: `[SparSerial("recipes")]` on a command or a contract; calls in one group run one at a time per app, in arrival order; a call waiting its turn that is cancelled leaves the queue as `cancelled` / `notStarted`; streams and subscriptions cannot join a group (a diagnostic). Not taken: refusing a call while its group is busy (`rejected` / `busy`); groups per window.
5. **Binary data.** Decided: a spike first, on both hosts, comparing `byte[]` (base64 in the message) with an opaque handle: a contract returns `SparBlob` (a stream or a file in C#), and the page gets a handle it reads on the app's own origin (`/_spar/blob/<id>`, one use, behind the bridge's origin, frame and token checks) or saves; then decide from the numbers, keeping `byte[]` for small values either way. Not taken: binary frames on the bridge (WebView2 sends strings only); base64 for everything.
6. **Settings files.** Decided: `ISparSettings<T>` for a C# record, written with Spar's generated serializer to `settings.json` in the app's data folder, with a schema version and a migration step, a staged write then an atomic replace, and an unreadable file kept aside with a log line while the app starts on defaults; the page reaches settings only through the app's own contracts. Not taken: a page-side settings API; a key-value store.
7. **The features still "to discuss"** (section 3). Decided: no native menu bar (the page-drawn title bar, actions, context and tray menus as decided cover it, until a consumer needs one); notifications, deep links and file associations wait for the installer decision of M4, since each needs the app registered with the system. Not taken: a native menu bar in M3; unpackaged notifications now.
8. **Windows Sandbox tests for app authors** (section 5, issue J). Decided: in M3e, a public layer over Spar's internal runner: the `Sandbox` trait (`System`, `UserSession`), a fixture that publishes the app's end-to-end tests with NativeAOT and runs the tagged ones in one sandbox, each reported as a test, the user-session lane only with an explicit opt-in as in Spar's own; documented as a recipe rather than added to the template. Not taken: keeping it internal; a project in the template.

**Subscription resumption** (user decision):

| Level | Who | Setting | Default |
|---|---|---|---|
| Contract | Backend author, in C# | `[SparSubscription(Resume = SubscriptionResume.Automatic \| Manual)]` | `Automatic`: a subscription must not have side effects. Anything that does, such as draining a queue or creating server-side sessions, is marked `Manual`. |
| Call | Page, in TypeScript | `{ resume: "automatic" \| "manual" }` | The contract's value. The page may only be more cautious: `Manual` subscriptions are typed as `resume?: "manual"`. |
| App | SDK configuration | `configureSpar({ resume: "manual" })` | Lowers the default; it never raises it above a contract's value. |

- **Automatic resume:** re-subscribe with backoff (for example 250 ms doubling to 5 s) when the bridge is back. Emit `reconnecting`, then `reset` before the first new event, then `resumed`. Give up after a limit (for example 30 s) with an outcome-unknown `CallError` (`lost`).
- **One-shot streams are never resumed, and unary commands are never retried.**
- **A resume cursor** is a later, author-opt-in extension.

#### M3a: streams and subscriptions

Section 2c (`docs/design/bridge.md`) and the table above: `IAsyncEnumerable<T>` and `IAsyncEnumerable<Result<T, TError>>` commands as one-shot streams and `[SparSubscription]` ones as subscriptions, on both hosts and loopback, through the generated dispatch, serializers, TypeScript client and typed C# test clients; credits on every host, in-band failures, the `events` slot, coalescing, resumption at three levels, trace context. Already in place since M1a: the message types (`stream`, `credits`, `items`, `end`, `event`, `failure`, `cancel`) in the codec and the SDK's protocol, with nothing dispatching, generating or serving them. Settled since M0: the drop-oldest subscription buffer with `gap` events, the required `events.reset`, a coalesced subscription's capacity of 1, a pull stream stopping at its next `yield`, `cancelled` only on the backend's confirmation, and no replay.

**Decide first** (settled 2026-11-27: the user accepted every recommendation; decision "M3a's decide-first questions"):
1. **The coalesced subscription's name** (left "to settle in M3"). Recommended: `[SparSubscription(LatestOnly = true)]`, which says what the page gets. Not taken: `Coalesce = true`; `Mode = SubscriptionMode.Latest`.
2. **Flow control's numbers.** Recommended: a stream starts with 256 items of credit, which the page tops up once half is used; items travel in batches of at most 64 items or 64 KB, or what a 16 ms window collected; a subscription's buffer holds 256 items by default (`Capacity`), dropping the oldest with a `gap` that counts them. Each number is measured at the slice's exit against the plan's round-trip budgets. Not taken: one item per message; unbounded subscription buffers.
3. **When a subscription resumes.** Recommended: when the same document's channel comes back (loopback's reconnect, and the backend's restart under `dotnet watch` or `spar reload` while the page stays), with the table's backoff (250 ms doubling to 5 s) and its 30 s limit, ending `transport` / `lost`; a new document (a reload, a renderer's recovery) starts with no subscriptions, as every call does. Not taken: resuming across documents.
4. **The typed C# test clients** (plan section 5). Recommended: a stream is `IAsyncEnumerable<Result<T, TError>>` (or of `T`), a subscription an `IAsyncEnumerable` of an item that is a value, a declared error or an event (`Reset`, `Gap(count)`, `Reconnecting`, `Resumed`), and the test host can drop and restore the channel to test resumption. Not taken: subscriptions without events in tests.
5. **Tracing** (section 6b). Recommended: one span per stream or subscription, from its start to its end, with its item count, drops and resumes as attributes, the page's span its parent as for a call, and no span per item. Not taken: a span per batch.
6. **The exit's proof.** Recommended: the contracts of `docs/app-model.md` with streams and subscriptions (`copyJobs`, `status`) leave `tests/AppModel/Real`'s exclusions and build through real Spar; the Notebook gains one live feature (pages changed by another window, as a subscription) with its window test; budgets: 20,000 subscription events a second delivered whole, and 100,000 stream rows within the browser test's budget. Not taken: proof through Spar's own tests only.

**Built** (2026-11-27, on `m3`; decision "M3a: streams and subscriptions (implementation record; choices for review; 2026-11-27)", `docs/evidence/m3a-streams.md`): `IAsyncEnumerable` commands as streams and `[SparSubscription(Capacity, Resume, LatestOnly)]` ones as subscriptions (SPAR017, SPAR018), through the generated dispatch, the bridge (credits in items, batches, the drop-oldest buffer, `StreamsOpen`), the generated TypeScript and the SDK's iterator, typed C# test clients with `DropChannel` and `RestoreChannel`, page-test fakes (`spar.stream`), resumption on a new loopback channel for the same page, one span per stream or subscription; `copyJobs` and `status` built through real Spar; the Notebook's live changes with window and browser journeys; on Windows and Linux. Budgets measured over loopback, Release: 100,000 rows 294.50 ms / 506.20 ms, 20,000 events a second all delivered; two table lines proposed, not added. Left: a resume across a backend restart (the page reloads, as M1d decided), the "yield after an error" diagnostic, stream timings on the desktop bridges.

#### M3b: serial groups, binary data and settings files

Plan items 4, 5 and 6 of M3's "Decide first" (decision "M3's decide-first questions"): `[SparSerial("name")]` groups, binary data decided from the spike's numbers (`docs/evidence/binary-data/RESULTS.md`: a `byte[]` crosses the bridge at 35–39 MB/s on both hosts; the same bytes read from the app's own origin 4 to 5 times faster on Windows and about 10 times on Linux from 1 MB up, equal below about 64 KB), and `ISparSettings<T>`.

**Decide first** (settled 2026-11-27: the user reshaped questions 2 and 4, added 6, and accepted all six; decision "M3b's decide-first questions"):
1. **How a call waits for its group.** Recommended: a call waiting for its group holds no call slot (`CallsInFlight`); it waits in its group's own queue, counted in the bridge's `QueuedCalls` and `QueuedBytes`; its time limit (`TimeoutSeconds`) starts when it runs; every caller of the app shares the group (every window's pages, the typed test clients, the devtools); its span records the wait (`spar.serial.wait`). Not taken: holding a slot while waiting, which lets 16 waiting calls stop the document's other calls.
2. **Binary data from the backend, in two kinds** (rewritten with the user, 2026-11-27: a gallery of images from a database must not need the backend to keep anything, and a fixed count of handles would break it). Both are served on the app's own origin, so an `<img>` shows them under the default policy with no `blob:` source to allow, with `nosniff`, their declared type for images, audio, video, text and PDF, and as an attachment otherwise. `byte[]` stays for small values; the docs advise one of these above about 64 KB.
   - **Resources, for data the backend can fetch again by a key.** Recommended: a command marked `[SparResource]` takes a small request (a scalar or a record of scalars, which travels in the address) and returns a `SparBlob`; the page does not call it but gets its address, `photos.photo.url(42)` (`/_spar/resource/<contract>/<command>?…`), and every load runs the command in its own scope like a call, with nothing kept between loads, so a page may show any number of them and the browser may load them again at will. On loopback the address carries a per-document key, since an `<img>` request cannot send the page's token. Not taken: a handle per image, which the backend would have to keep.
   - **Handles, for data that exists once** (an export, a generated report). Recommended: a `SparBlob` made in C# from a `byte[]`, a `Stream` or a file (`SparBlob.From…`, with a content type and an optional name), allowed in results and inside result records, not in requests. The page gets an object with `url` (`/_spar/blob/<128-bit id>`), `contentType`, `size`, `name`, `bytes()`, `blob()` and `release()`; it stays valid until the page releases it or its document goes. A file handle keeps only its path, and a stream is copied to a temporary file in the app's folder, so neither holds memory; the bytes of `byte[]` handles count against 512 MB per document, past which a new one fails its call (`response` / `too-large`) and none is released silently; at most 10,000 handles per document. Not taken: one read only (an image that renders again would fail); a count limit that releases the oldest (a gallery would break); `blob:` URLs (they need the policy widened).
3. **Binary data to the backend.** Recommended: a `byte[]` request, as today, up to the bridge's `MaxMessageBytes` (4 MiB); a file the user picks or drops arrives as a grant in M3c, never as bytes through the page; an upload route is decided with a measurement when a consumer needs one. Not taken: an upload route now, unmeasured.
4. **Settings: declared, read, written and placed** (extended with the user, 2026-11-27, from the SQL Server tool's settings and a Citrix setup where the executable runs from a share and the settings live on it).
   - **Declared, read and written.** Recommended: `spar.Settings(new ToolSettings(…))` in `Program.cs` declares the record and its defaults, so the generator writes its serializer (the wire rules apply) and registers `ISparSettings<T>`: `Current`, `UpdateAsync(Func<T, T>, token)` and `WatchAsync(token)`, which an app turns into a subscription in one line. The file is `{"version":N,"settings":{…}}`; a property missing from it takes the default's value, an unknown one is dropped with a log line; `s.Version(2).Migrate(from: 1, json => …)` rewrites an older file's `JsonObject` before it is read. One update at a time; each written at once, staged in the same folder then atomically replaced; an unreadable file is kept as `<name>.json.bad-<time>` with a log line, and the app starts on the defaults. Settings never hold secrets: passwords go to the credential store (M3c). Not taken: finding settings types by their use; writing on a timer.
   - **Placed.** Recommended: `settings.json` in the app's data folder by default (`%LOCALAPPDATA%\<app id>\data` on Windows, `~/.local/share/<app id>/data` on Linux, `.Development` appended in a Development build, under its own root in a test); `spar.Folders(f => f.Data(…))` moves it with the data folder, and `s.File(path)` moves this file alone, an absolute path, checked as the profile's is. A second record takes a name, `spar.Settings(new WindowLayout(…), s => s.Name("layout"))`, and its own file, `layout.json`. A test host moves every settings file under its root, a chosen path included. Not taken: one record for everything.
   - **On a network share, only when asked.** Recommended: `s.File(…)` refuses a network path unless `s.AllowNetworkFile()`, whose documentation says what changes. The share may be unreachable: a network error is never taken for a broken file, nothing is set aside or overwritten with defaults; the app starts on the last copy Spar keeps in the local data folder and reports the settings unavailable, an update meanwhile fails with a clear error, and the next read takes the share's file again. Two machines may write it (the single-instance lock covers one machine): each update reads the file again just before writing, and when it changed since, runs the change function again on the newer value, so one session's new connection and another's new batch size both stay. Whoever can read the share can read the file. Not taken: a network settings file without asking; last writer wins.
5. **The exit's proof.** Recommended: the three features in `docs/app-model.md`, compiled through real Spar; the Notebook keeps its view mode and last open page in settings, and gains images in pages (a pasted or dropped image sent as a `byte[]`, stored beside the page, shown in the preview through a `SparBlob`); a serial group in the app model's recipes and in the test apps; budget: a 12 MB `SparBlob` read by the page on the desktop bridge, Release, median, at most 150 ms on both hosts (the spike: 70.7 ms on Windows, 31 ms on Linux). Not taken: proof through Spar's own tests only.
6. **Leaving nothing behind, and an installation file** (added with the user, 2026-11-27, for a Citrix setup where the executable runs from a share on several servers, each of which keeps the app's local folders).
   - **Browser data never written.** Recommended: `spar.Folders(f => f.EphemeralBrowserData())`: WebView2's InPrivate profile and WebKitGTK's ephemeral network session keep cookies, storage and cache in memory, so the page's own storage starts empty each run. Not taken: deleting a written profile as the only means.
   - **Folders removed at exit.** Recommended: `spar.Folders(f => f.RemoveOnExit(SparFolder.Profile, SparFolder.Cache, SparFolder.Data, SparFolder.Logs))`, any of them; removal waits for the browser's processes to exit (WebView2 holds its files until then), is skipped while another instance of the app runs for the same user on that machine, and what a crash or a killed session left is removed at the next start there. A settings file elsewhere stays; its local fallback copy goes with the data folder. Not taken: removing the data root whole, which an app may share with its own files.
   - **The installation file.** Recommended: `<app>.spar.json` beside the executable, read only when `Program.cs` calls `spar.InstallationFile()`, so a file dropped beside an app that did not ask does nothing. It sets deployment choices only: the folders and their removal, ephemeral browser data, where settings live and `allowNetworkFile`, log levels; never security (the page's policy, permissions, devtools, browser defaults stay in the code). Environment variables (`%USERNAME%`, `%LOCALAPPDATA%`) are expanded on both OSes; an unknown key or a bad value stops the start with a clear message; the file wins over the code's defaults, and the code can lock a key (`i => i.Locked("settings.file")`). The path read and the values used go in the first log lines and in `spar doctor`. Whoever can write the executable's folder can change it, which is why it is opt-in and limited. Not taken: reading such a file by default; letting it set security.
   - **Proof:** a black-box test on both OSes that leaves no profile, cache or data behind after a close and after a kill and the next start, and one that applies an installation file and refuses an unknown key.

**Built** (2026-11-27, on `m3`; decision "M3b: serial groups, binary data and settings files (implementation record; choices for review; 2026-11-27)", its seventeen choices accepted by the user (decision "M3b's choices accepted"), `docs/evidence/m3b-binary-data-settings.md`): `[SparSerial]` groups in the dispatcher (SPAR019); `spar.Settings(…)` with generated serializers, `ISparSettings<T>`, migrations, named records, `s.File` and `s.AllowNetworkFile` with its local copy; `f.EphemeralBrowserData()` and `f.RemoveOnExit(…)` on both hosts; the installation file with folders, settings, logging and locked keys, in the start-up log and `spar doctor`; `SparBlob` handles in results (`FromBytes`, `FromFile`, `SparBlobs.FromStreamAsync`) with their per-document limits, and `[SparResource]` commands (SPAR026, SPAR027), served on WebView2, WebKitGTK and loopback (with the page's key), with the SDK's `SparBlob`, resource addresses, typed test clients and page-test blobs; the Notebook's remembered view and last page and its images; `docs/app-model.md` 3.19–3.21 and 6.17 through real Spar. Budget: a 12 MB handle in 70.90 / 67.60 ms on WebView2 and 34.00 ms on WebKitGTK. Left: streams of blobs, range requests, a removal at a Windows session end, a network settings file on a real share.

#### M3c: files, drag and drop, the clipboard, credentials

Plan section 3, "Native services" (`docs/design/hosts.md`): file and folder dialogs with grants, drag and drop of files from the OS, the backend's clipboard, and credentials, on both hosts, through `docs/app-model.md` 3.6 and 3.7 as decided on 2026-11-14. Known from M0: the Windows dialogs and Credential Manager work under NativeAOT (`docs/evidence/native-services`); GTK 4's file pickers always go through the XDG portal (cancelled from code in about 710 ms); the page's clipboard gate is built on both hosts. Not measured yet: how either host receives files dropped from the OS, and the Linux secret store in a test run.

**Decide first** (settled 2026-11-27: the user accepted all eight recommendations; decision "M3c's decide-first questions"):
1. **A spike first, for what is not measured.** Recommended: one spike, `spikes/file-drop`, on both hosts: how dropped files reach the host with their paths (WebView2's `chrome.webview.postMessageWithAdditionalObjects` from the page's `drop` event, folders included; a GTK drop target on WebKitGTK's view, and whether the page's own `drop` event still fires to tell the area), and the Linux file dialog through the portal in Spar's CI image and under WSLg; then the drop design is settled from its numbers. Clipboard and credentials need no spike. Not taken: designing the drop path unmeasured.
2. **Grants on the wire and their lifetime.** Recommended: a grant is `{"id":"fg_<128 bits>","name","size","access"}` (`fd_…` for a folder, without `size`), in results and requests and inside their records; a command's `FileGrant` or `FolderGrant` parameter is resolved to the window's own grant before the command runs, and an unknown id or another window's is `rejected` / `invalid-request`. A grant belongs to the window: it outlives a reload of the page (a command may still be writing the file) and is revoked when the window closes; at most 1,000 per window, past which the new pick fails `busy` and none is revoked silently; `GrantOptions.Expiry` in C# for a shorter life. C# reads `grant.Path`; the page never sees a path. Not taken: grants tied to the document (a reload would break a running export); paths on the page.
3. **The page reading and writing a grant.** Recommended: `file.readText()` and `file.readBytes()` within the bridge's 4 MiB message, `tooLarge` above; `file.blob()` gives a `SparBlob` handle on the file for any size, read on the app's own origin (M3b); `file.writeText()` and `file.writeBytes()` within the same 4 MiB, as a safe write (a temporary file beside the target, then a replace); a larger write goes through a command that takes the grant. Not taken: an upload route (M3b item 3).
4. **The Linux file dialog.** Recommended: GTK 4's `GtkFileDialog`, owned by the window, which goes through the XDG portal; `unavailable` with the portal's reason when no file-chooser portal answers (a headless server, a minimal desktop), never a fallback dialog of Spar's own. Not taken: calling the portal over D-Bus ourselves; GTK's in-process chooser.
5. **The backend's clipboard** (`IClipboard`, text only, as decided). Recommended: on Windows, a clipboard thread of its own with a message-only window, never the UI thread, since another program's delayed rendering can hold a read; `Busy` after three tries over about 100 ms; `TooLarge` above 4 MiB of text. On Linux, `GdkClipboard`'s asynchronous calls on the loop, which never block it. Not taken: images and files on the clipboard (a consumer first).
6. **Credentials** (`ICredentialStore`). Recommended:
   - C# only: `SetAsync(name, secret)`, `GetAsync(name)` (`Result<string, CredentialError>`), `ExistsAsync`, `DeleteAsync`; the cases `NotFound`, `TooLarge`, `Unavailable`. The page has no SDK API: it sends a secret to the app's own command, which stores it after its own checks, and never reads one back.
   - Windows: Credential Manager generic credentials, target `<app id>/<name>`, at most 2,560 bytes (`TooLarge` above: passwords and connection secrets fit), persisted for this machine; `c => c.Roaming()` in `spar.Credentials(…)` for `CRED_PERSIST_ENTERPRISE`, which travels with a roaming profile, for a Citrix farm whose users move between servers.
   - Linux: libsecret's Secret Service, a schema named by the app id; `Unavailable` with the reason when there is no Secret Service or it is locked, never a plain-text fallback.
   - Not taken: the page-facing write-only `secrets.set/has/delete` the design listed, since any script in the page could overwrite a secret; DPAPI files for larger secrets (no consumer).
7. **Tests.** Recommended: under the test host every one of these services is a fake the test drives (decided in plan section 5): `app.FileDialogs` answers the next dialog with a path or `Dismissed`, `app.Clipboard` holds text, `app.Credentials` keeps secrets in memory, and the Window surface drops files on an area (`page.DropFilesAsync(area, paths)`). The real services run in black-box tests: dialogs driven in-process through their events (the M0 spike's way, no window on screen), the Credential Manager only in Windows Sandbox (an entry is a per-user registration), libsecret in Spar's Linux CI image with a keyring on its private session bus. Not taken: real stores on the developer's machine.
8. **The exit's proof.** Recommended: `docs/app-model.md` 3.6 and 3.7 through real Spar (`recipes`, `csvExport` and the scripts' clipboard leave `tests/AppModel/Real`'s exclusions), a credentials example for the SQL Server tool's saved connections; the Notebook imports Markdown files (the open dialog and a drop on its list), exports a page (the save dialog), and copies a page as Markdown (the backend's clipboard); the spike's drop numbers as the evidence. No budget: dialogs and drops are paced by the user. Not taken: proof through Spar's own tests only.

**Built** (2026-11-27, on `m3`; decisions "The drop design, from the file-drop spike" and "M3c: files, drag and drop, the clipboard, credentials (implementation record; choices for review; 2026-11-27)", `docs/evidence/m3c-files-clipboard-credentials.md`, the spike's `docs/evidence/file-drop/RESULTS.md`; its sixteen choices accepted by the user, decision "M3c's choices accepted"): grants per window (`FileGrant`, `FolderGrant`, at most 1,000, an optional expiry, none inside the browser profile) on the wire (SPAR028 for one in settings), `IFileDialogs` (`OpenAsync`, `OpenManyAsync`, `SaveAsync`, `OpenFolderAsync`) on the Windows STA and through `GtkFileDialog` after the portal check, the page's `files` API (dialogs, reads and safe writes within 4 MiB, `blob()`, folders, drop areas) under the host contract `spar`, drops on WebView2 (`postMessageWithAdditionalObjects`) and WebKitGTK (the motion controller and the relay's trusted drop), `IClipboard` on both hosts, `ICredentialStore` over Credential Manager and libsecret with `spar.Credentials(c => c.Roaming())`, the test host's fakes, drops in window tests, page-test files; the Notebook's import (dialog and drop), export, copy as Markdown and dropped images; `docs/app-model.md` 3.6, 3.7 and 3.22 through real Spar. Credential Manager passed in Windows Sandbox's SYSTEM lane. Left: the OS's own drag (Windows Sandbox's user-session lane), a portal-present dialog, Wayland and WSLg, the user-session lane's clipboard and dialog tests.

#### M3d: windows

Plan section 3, "Native services" (`docs/design/hosts.md`), and `docs/app-model.md` 2, 6.7, 6.8 and 6.9 as decided on 2026-11-14:
- window kinds the page opens by name (`spar.Window("settings", w => w.Route(…).Modal().SingleInstance().Commands(…))`, `windows.open`, `windows.showModal`, `windows.closeWith`);
- the page-drawn title bar;
- remembered placement;
- zoom and find in page;
- screen-capture protection;
- `IWindows`;
- with several windows on one UI thread: the session end held once per thread, and a hung page's renderer ended without ending another window's page (M3's list).

Known:
- **The Windows title bar,** from M0 (`docs/evidence/windows-titlebar`): a windowed controller, the page's layout cached for `WM_NCHITTEST`, a transparent child window for the caption codes, Snap Layouts, and UI Automation cleaned up; 4 KB, no start-up cost.
- **The Linux title bar:** a 4 px threshold, then `gdk_toplevel_begin_move`.
- **WebView2's find API** on the minimum Runtime, with its own dialog suppressed (M1b step 9).
- **Test windows** each have a renderer of their own (decision "Renderer sharing between test windows and the long-path failure").

None of it is built: Spar opens one window, and `WindowOptions` has only `Background`, `Size` and `MinSize`.

Not measured:
- what a second window costs on each host;
- whether an app's windows on one profile share a renderer: they are one site, and "Reload page" now ends every renderer of the app's environment;
- modality on Linux;
- zoom and find on WebKitGTK.

**Decide first** (settled 2026-11-27: the user accepted all nine recommendations; decision "M3d's decide-first questions"):
1. **A spike first, for what is not measured.** Recommended: one spike, `spikes/windows`, on both hosts, using the app's own profile rather than test windows. It measures:
   - the time from `windows.open` to the second window's first frame and to `ui-ready`, and its memory;
   - how many renderers 1, 2, 4 and 8 windows on one origin get, and what ending one window's renderer does to the others;
   - a modal on GTK 4 (`gtk_window_set_modal` and `gtk_window_set_transient_for`), with and without a window manager;
   - zoom (`webkit_web_view_set_zoom_level`, and WebView2's `ZoomFactor` with Ctrl+wheel) and find (`WebKitFindController`) on WebKitGTK.

   The renderer rule (item 7) and a budget for opening a window are then decided from its numbers. Not taken: designing the window path unmeasured.
2. **One slice, built in steps, with one exit.** Recommended, in this order:
   1. window kinds and several windows (the bridge, grants and allow-lists are already per window);
   2. modals and closing;
   3. `IWindows`;
   4. placement and zoom remembered;
   5. the page-drawn title bar on both hosts;
   6. find in page;
   7. capture protection;
   8. the session end and the renderer rule.

   Each step lands with its tests on both hosts. Not taken: splitting M3d into two slices. The title bar does not depend on the rest, but every other step needs the window kinds first.
3. **Opening a window.** Recommended:
   - **Route:** a kind's `Route` is a path of the same frontend.
   - **Params:** `windows.open(kind, params)` and `showModal(kind, params)` send `params` as JSON, at most 64 KB. The host keeps them for that window, and the page reads them with `windows.params<T>()`. They are not in the address, so a reload keeps them and history never shows them.
   - **Instances:** a kind may have several instances by default; with `SingleInstance()` the call focuses the open one and answers with that window.
   - **Kinds:** an unknown kind does not compile (the generated union), and a duplicate kind fails at start, as decided.
   - **A modal's result** is the JSON of `closeWith(value)`, typed by the page as in 6.7. Closed any other way, it is `dismissed`. If the opener's document went away meanwhile, the result is dropped and logged.

   Not taken: params in the query string; parameter and result types declared per kind in C# (more generator work, no consumer yet).
4. **Modals and closing.** Recommended:
   - **Modal to its opener only:** the opener is disabled (`EnableWindow` on Windows, GTK's transient modal window on Linux), and the modal stays above it, centred on it. A modal may open another modal. Other windows stay usable.
   - **Each window's close** runs its own two-stage close: its page's guard, then `OnCloseRequested` with the window's kind in the request.
   - **Closing the main window** closes the others first, each through its own guard. A window that refuses keeps the app open.
   - **A window with a modal open** closes the modal first.
   - **The session end** is handled once per UI thread: every window's page hears it within the one deadline, and no window's hold nests inside another's.

   Not taken: app-modal windows; closing the main window without asking the others.
5. **Placement and zoom, remembered.** Recommended:
   - **One file,** `windows.json` in the app's data folder, keyed by kind. It is written on a background thread once a move, resize or zoom settles (500 ms).
   - **The main window and every single-instance kind** remember size, position, maximized state and zoom.
   - **A kind with several instances** remembers its last size and zoom, and opens each new window offset from the last.
   - **A modal** remembers its size and zoom, and always opens centred on its opener.
   - **A remembered place on no visible screen** opens centred on the primary screen, or on the opener. Wayland restores size and maximized state only.
   - **Opting out:** `RememberPlacement(false)` per kind.
   - **Test runs** start from the declared size, since each has a fresh data root.

   Not taken: placement in the app's settings record; one file per window.
6. **What the SDK draws under the strict policy** (the standard caption buttons and the find bar). Recommended:
   - **Built and styled:** elements the SDK builds with DOM calls, styled by one stylesheet that the Spar Vite plugin adds to the bundle as a file of the app's own origin. There is no inline style and no `style` attribute, so the CSP needs no new source.
   - **Theme:** CSS variables (`--spar-caption-*`, `--spar-find-*`), and the page's `prefers-color-scheme`.
   - **The caption buttons** look like the OS's own (Windows 11, or GNOME's Adwaita) and have accessible names.
   - **The find bar** has a field, the match count, next, previous and close; Escape closes it.
   - **An app can replace either:** with its own markup (`data-spar-caption="close"`), or with `find.onRequest(handler)` instead of the SDK's bar.

   Not taken: a native find bar drawn by the host; styles set from script (`element.style`), which the CSP allows but the SDK's conventions forbid.
7. **A hung page among several windows.** Recommended, to be confirmed by the spike:
   - "Reload page" ends only the hung window's renderer, never the environment's. That renderer is found by the window's main frame (`GetProcessExtendedInfos` on Windows), or is the view's own web process on Linux.
   - Where the spike shows windows sharing a renderer, Spar asks the engine for a renderer per window where it can, and the dialog names every window it will reload.

   Not taken: keeping "every renderer of the environment" with several windows open.
8. **`IWindows` in C#.** Recommended:
   - **For the app:** an injectable service with `Main`, `All`, `OpenAsync(kind, params)` and `Opened`/`Closed` events.
   - **Per window:** `Kind`, `Focus`, `Minimize`, `Maximize`, `Restore`, `SetSize`, `SetTitle`, `CloseAsync` (through its guard), and `SetCaptureProtection`, which reports whether it took effect.
   - **A command** reaches its caller's window as `ISparCall.Window`.
   - **The page's `windows` module** offers the same for its own window.

   Not taken: window handles in the API; opening windows from C# only.
9. **Tests and the exit's proof.** Recommended:
   - **Window tests with several windows on both hosts:** a modal's result, its owner disabled, single instance, the close order, the allow-list, placement and zoom restored, find, and capture protection's report.
   - **The title bar with real input:** drag, double-click, edges and caption buttons, with XTEST on Linux and in Windows Sandbox's user-session lane (with the user's permission). DPI and Narrator go in "Checks that need the user at the PC".
   - **The Notebook** gets the page-drawn title bar, a page opened in its own window, a settings modal (the theme and the view mode), find in its pages, and its zoom remembered.
   - **The app model:** `docs/app-model.md` 6.7, 6.8 and 6.9 through real Spar, with the `PlannedWindow` stand-ins removed.
   - **A budget** for opening a window, from the spike.

   Not taken: proof through Spar's own tests only.

**Built** (2026-11-29, on `m3`; decision "M3d: windows (implementation record; choices for review; 2026-11-29)", its 23 choices accepted by the user, decision "M3d's choices accepted"; the windows spike's results in `docs/evidence/windows/`; `docs/evidence/m3d-windows.md`): window kinds with routes, params, single instance and allow-lists; modals with `showModal` and `closeWith`; the close order through each window's guard; `IWindows`, `IAppWindow` and `ISparCall.Window`, and the page's own window actions; placement and zoom remembered in `windows.json`; the page-drawn title bar on both hosts; find in page with the SDK's bar; capture protection; the session end once per app, held once per UI thread on Windows; "Reload page" ending only the hung window's renderer, its dialog naming any window that shares it; `setColorScheme` reaching every window of the app. The Notebook has the title bar, a page in its own window, a settings modal, find and remembered zoom. `docs/app-model.md` 6.7–6.9 build through real Spar, the page blocks too. The window budget is met on both hosts and lanes (Windows about 113 ms of 150, Linux about 97 of 300). Windows Sandbox's user-session lane passed 38 of 38, title bar and capture protection included. Left: the unexplained lost clicks and one start-up stall in full parallel Linux window runs.

#### M3e: menus and dialogs

Plan section 3, "Native services" (`docs/design/hosts.md`), and `docs/app-model.md` 2 (the tray and close to tray in
`Program.cs`), 3.5, 6.4, 6.5 and 6.6 as decided on 2026-11-14, with M3's decide-first item 8:
- actions declared once, with their shortcuts, in the page and in C#;
- native context menus;
- native dialogs: `dialogs.message`, `IDialogs`, and the browser's `alert`, `confirm` and `prompt` as the OS's own;
- opening things outside the app: `shell.openExternal`, a grant's `openWithDefaultApp` and `reveal`, `IShell`, and the
  allow-list of file types;
- the tray, `ITray`, and close to tray;
- Windows Sandbox tests for app authors.

Known:
- **Built already:** the WebView's default context menu is off, and text fields keep Cut, Copy, Paste and Select all
  (M1b; checked with real input in the Sandbox); a user's click on an `http(s)`, `mailto` or `tel` link opens the system
  browser (`PageGuard`, M1b); the browser's own accelerators are off.
- **Native confirmations exist:** the hung-page and close dialogs (a task dialog on a thread of its own on Windows,
  `GtkAlertDialog` on Linux), which `dialogs.message` can build on.
- **The Linux tray,** from M0 (`docs/evidence/linux-integration`): StatusNotifierItem plus dbusmenu written on GDBus,
  checked on a real xfce4-panel (icon, tooltip, left click, menu, updates, a panel restart) and with a fake watcher;
  with no watcher it reports unavailable. Close to tray restores to the first frame in 18–25 ms with the page's state.
- **The Windows tray's trap** (pitfall "Every notification-area icon leaves a permanent per-user entry"): an icon is
  remembered by its executable's path and `uID` (or its GUID), so a test that shows one leaves an entry; tests with a
  real icon run in Windows Sandbox.
- **Today the browser's `alert`, `confirm` and `prompt`** show each engine's own dialog, not the OS's.

Not measured:
- a native popup menu at a point of the page: `TrackPopupMenuEx` on the STA from CSS pixels (DPI and zoom), and GTK 4's
  `GtkPopoverMenu` on a WebKit view (placement, keyboard, dismissal, with and without a window manager);
- the Windows tray: `Shell_NotifyIcon` with a `uID` on a message-only window, an icon made from a PNG, left click and
  the menu, and Explorer's restart (`TaskbarCreated`);
- the browser's dialogs routed to the OS's: WebView2's `ScriptDialogOpening` with a deferral, and WebKit's
  `script-dialog` answered later; a native input box for `prompt()`.

**Decide first** (settled 2026-11-29: the user accepted all ten recommendations, with the tray's cleanup the user added; decision "M3e's decide-first questions"):
1. **A spike first, for what is not measured.** Recommended: one spike, `spikes/menus-tray`, measuring:
   - the popup menu on both hosts: its position at a page point, keyboard use, dismissal, the time to show it, and that
     the UI thread keeps serving the page meanwhile;
   - the Windows tray icon in Windows Sandbox: a PNG icon at the screen's DPI, left click, the menu, Explorer's restart;
   - what a Windows icon leaves behind, inside the sandbox only: a phantom icon after the process is killed, and the
     entries Settings lists under "Other system tray icons" (`HKCU\Control Panel\NotifyIconSettings`). With a `uID`, and
     with a GUID derived from the app's id and its executable's path: whether the next start can remove a killed run's
     phantom, how many entries a moved or rebuilt executable adds, and whether a build can remove its own entry at exit
     without Explorer writing it back;
   - the browser's dialogs as the OS's on both engines, answered without blocking the UI thread, and an input box for
     `prompt()`.

   Not taken: building the menus and the tray unmeasured.
2. **One slice, built in steps, with one exit.** Recommended, in this order:
   1. page actions and shortcuts;
   2. native context menus;
   3. native dialogs, the browser's included;
   4. opening things outside the app;
   5. C# actions, the tray and close to tray;
   6. Sandbox tests for app authors.

   Each step lands with its tests on both hosts. Not taken: splitting off the tray.
3. **Where shortcuts are handled.** Recommended: in the page, by the SDK: one `keydown` listener runs the action whose
   shortcut matches, while the window has the focus. The plain editing keys (Ctrl+C, V, X, Z, A) stay with a focused
   input or text area. A C# action's shortcut works the same way: the SDK asks the host to run it. Not taken: host
   accelerators (`WM_KEYDOWN`, a GTK shortcut controller), which would take keys from the page and differ by engine.
4. **C# actions.** Recommended: `spar.Action<TService>(id, label, run, shortcut)` in `Program.cs`, the service from the
   app's container. The build reads their ids as constants, like window kinds, and generates `@spar/app/actions`, whose
   objects a page puts in `menus.show` and its shortcuts; the tray's `.Item(id)` names one. A duplicate id, between C#
   actions or with a page action's, fails at start. Not taken: string ids in page menus.
5. **What a menu holds.** Recommended: actions, inline items (`{ label, run }`), separators (`"-"`), and one level of
   submenus; an item may be disabled or checked. `menus.show(event, items)` answers once the menu closes: `dismissed`
   when nothing was chosen, success once the chosen item's `run` has run. Not taken: icons in menus; deeper submenus.
6. **Dialogs.** Recommended:
   - `dialogs.message({ title, text, kind, buttons, default, cancel })`, the buttons typed as a union; `kind` is
     `info`, `warning` or `error`; `IDialogs.MessageAsync` in C# with `DialogError.Dismissed`.
   - The browser's `alert` and `confirm` become the same message box, and `prompt` a small native input box: on Windows
     a dialog from an in-memory template on a thread of its own; on Linux a GTK window with an entry. All three are
     answered through the engine's deferral, never on a blocked UI thread.
   - A test answers them as close confirmations are answered now.

   Not taken: dropping `prompt`; the engines' own dialogs.
7. **Opening files and folders.** Recommended:
   - `spar.Shell(s => s.AllowOpening(".csv", ".pdf").AllowDangerous(".reg"))`, read at start.
   - "Dangerous" is the OS's own judgement: `AssocIsDangerous` on Windows; on Linux GIO's
     `g_content_type_can_be_executable`, `.desktop` files, and files with an executable bit.
   - Opening runs off the UI thread: `ShellExecuteEx` on Windows, GIO's default handler on Linux.
   - `reveal` uses `SHOpenFolderAndSelectItems` on Windows and the `org.freedesktop.FileManager1` interface on Linux,
     falling back to opening the folder.
   - `shell.openExternal` takes the link schemes the navigation lock takes, only during a user activation (the SDK
     sends the page's `navigator.userActivation` with the call, a page-level limit as plan 3c's level 3).

   Not taken: a deny-list instead of an allow-list.
8. **The tray.** Recommended:
   - **Icon:** `Icon(path)` is a constant the build reads (a PNG of the app's), embedded in the executable; Windows makes
     an icon at the screen's DPI from it, and Linux sends it as `IconPixmap`.
   - **No phantom icons and no stray entries** (user, 2026-11-29):
     - the icon goes on every way out: a close, Quit, the session end, Ctrl+C, an unhandled exception;
     - a start removes the icon a killed run left before showing its own;
     - a Production app keeps the one entry Windows lists for it under "Other system tray icons", where the user chooses
       whether it shows, and that entry does not multiply across updates (M4's distribution keeps one executable
       path);
     - a Development or Test build removes its own entry once its icon is gone, so `spar dev`, debug runs and tests
       leave none.

     The icon's identity (a `uID` on a message-only window, or a GUID derived from the app's id and its executable's
     path) is chosen from the spike's numbers. Either way the icon is shown again on `TaskbarCreated`.
   - **Linux:** an icon is a StatusNotifierItem on the session bus, which goes with the process's bus name, so a killed
     process leaves nothing behind.
   - **Close to tray:** the close button hides the window; Quit closes through the guards with `CloseReason.App`; a
     session end still closes; with no tray (`ITray.IsAvailable` false) the window minimizes instead.
   - **Tests:** the test host has a fake tray (`SparTestTray`: the icon, the tooltip, the menu, a click). Windows'
     real tray runs only in Windows Sandbox; Linux's runs against a fake watcher on the test's private bus.

   Not taken: an identity chosen before the spike; tests that register an icon on the developer's desktop; leaving the
   cleanup to the user.
9. **Sandbox tests for app authors.** Recommended, completing M3's item 8: the public trait `[Sandbox(SandboxLane.System)]`
   or `[Sandbox(SandboxLane.UserSession)]` from `Spar.Testing`, the runner as `dotnet test` of the end-to-end project
   with `SPAR_SANDBOX=run` (the user-session lane only with `SPAR_SANDBOX_DESKTOP=allow`), each guest test reported as
   a test, and a guide page (`docs/guide/sandbox-tests.md`) instead of a template change. Not taken: a separate tool.
10. **Tests and the exit's proof.** Recommended:
    - window tests on both hosts for actions, shortcuts, menus (a test chooses an item, as it answers a close),
      dialogs, the browser's dialogs, the shell's allow-list and dangerous types, close to tray and the fake tray;
    - real input in the Sandbox's user-session lane: a context menu, a message box, the tray icon and its menu;
    - the Notebook: actions with shortcuts (its existing ones), a context menu on its page list, deleting through
      `dialogs.message`, and "Show in folder" for an exported page;
    - the app model: 2, 3.5, 6.4, 6.5 and 6.6 through real Spar, with `PlannedBuilder`, `PlannedWindow` and
      `tsconfig.real.json`'s four exclusions removed;
    - a budget for showing a context menu, from the spike.

    Not taken: proof through Spar's own tests only.

**Built** (2026-11-30, on `m3`; decision "M3e: menus and dialogs (implementation record; choices for review; 2026-11-30)", its 35 choices accepted by the user, decision "M3e's choices accepted"; the menus-tray spike's results in `docs/evidence/menus-tray/`; `docs/evidence/m3e-menus-dialogs.md`): page actions with shortcuts, scopes and per-OS keys; C# actions in `Program.cs`, read by the build into `@spar/app/actions`; native context menus with actions, inline items, separators and one level of submenus; `dialogs.message` and `IDialogs`, and the browser's `alert`, `confirm` and `prompt` as the OS's own; `shell.openExternal`, a grant's `openWithDefaultApp` and `reveal`, and `IShell`, with the allow-list of file types and the OS's judgement of dangerous ones; the tray on both hosts with `ITray` and close to tray, its Windows icon under a GUID that leaves no phantom and no stray entry; Windows Sandbox tests for app authors (`[Trait(SparSandbox.Lane, …)]`, `SPAR_SANDBOX=run`, `docs/guide/sandbox-tests.md`). The Notebook has actions with shortcuts, a context menu on its page list, deleting through `dialogs.message` and "Show in folder" for an exported page, checked with real input in Windows Sandbox. `docs/app-model.md` 2, 3.5, 6.4, 6.5 and 6.6 build through real Spar. The context-menu budget is met on both hosts (Windows about 36 ms of 50, Linux about 8). Spar's Sandbox suite passed 44 of 44, twice. Left: single tests failing under load in full parallel Linux window runs, as in M3d.

#### M3f: system and diagnostics

Plan section 3, "Native services" (`docs/design/hosts.md`), and `docs/app-model.md` 3.8 to 3.13 as decided on
2026-11-14:
- printing and print to PDF: `print.show()`, `print.toPdf()`, `window.print()`, `IPrinting`;
- taskbar progress and badges: `ITaskbar` and `taskbar`;
- power and session events: `ISystemEvents`, `system.on`, and `IPower.KeepAwake`;
- network status: `INetworkStatus` in C#, the web's own `navigator.onLine` on the page;
- resource usage: `IResourceUsage`;
- log rotation, crash records, `IAppHealth` and `diagnostics.collect()`, on the log file M1b added.

Known:
- **Built already:** `app.log` with its bounded queue, levels and `logging.json` (M1b), moved aside to `app.1.log` at
  start when over 5 MB (`LogFile.RolloverBytes`); the UI-thread stall probe and `KeepStallProbe()`; page errors in the
  log; the session-end close once per app (M3d step 8); a hidden top-level window that hears `TaskbarCreated` (the
  tray, M3e); the page's `online` and `offline` events on Linux, checked in a network namespace switched off and on
  (`eng/linux-ci/network-switch.sh`, M1c).
- **Measured:** resource usage (`docs/evidence/resource-usage`: the processes, "private memory" on both OSes, 0 bytes
  per sample with kept handles, the intervals and threshold); Linux print to PDF with no dialog in 82 ms and the
  Unity `LauncherEntry` signal sent and received (`docs/evidence/linux-integration`).
- **Declared but unused:** WebView2's `PrintToPdf`, `Print`, `ShowPrintUI` and `PrintToPdfStream` slots.
- **The stand-ins** in `tests/AppModel/Spar.Stubs` hold the decided shapes; `spar.Folders(…).Crashes(…)` is not built.

Measured by the spike (`spikes/system-services/RESULTS.md`, 2026-11-30; decision "M3f: the system-services spike's
proposals", which the user accepted and which changes items 4 and 5 below):
- **printing:** `ShowPrintUI` reports nothing back, so Spar shows `PrintDlgEx` itself and prints with `PrintAsync`; on
  Linux the view's `print` signal is taken and the dialog is GTK's asynchronous `GtkPrintDialog` through the portal
  (`unavailable` without one), not WebKit's `run_dialog` with its nested loop; print to PDF 48–200 ms on Windows,
  53–59 ms on Linux;
- **the taskbar:** progress and the overlay lost by an Explorer restart and set again on `TaskbarButtonCreated`; the
  badge "9+" at 16 px, where "99+" was unreadable;
- **power and session events:** lock, disconnect, reconnect and unlock reach the hidden top-level window in the
  Sandbox; `PowerCreateRequest` shows in `powercfg /requests`; logind's `PrepareForSleep`, delay inhibitor and
  `LockedHint` against a fake logind, with the `GUnixFDList` pitfall;
- **network status:** .NET wrong in the Linux namespace and by inference behind virtual adapters; the connectivity
  hint on Windows and GIO's monitor on Linux in 1–2 ms; the page's events about 1 s later on Windows, 3.45 s on Linux;
- **crashes under NativeAOT:** `UnhandledException` on every managed failure, native callbacks included; nothing in
  process for a stack overflow, `FailFast`, a native fault or `abort`, hence the run mark;
- **the zip:** `DeflateStream` with Spar's own zip writing, about 95 KB, against 1.1 MB for `ZipArchive`.

Still not measured (rows in "Checks that need the user at the PC"): real sleep and wake, Modern Standby, a real
printer, the Linux print dialog accepted, the idle inhibitor GNOME and KDE honour for `KeepAwake` on Linux, the badge
at other scales, a metered connection, Windows 10.

**Decide first** (settled 2026-11-30: the user accepted all eleven recommendations; decision "M3f's decide-first questions"):
1. **A spike first, for what is not measured.** Recommended: one spike, `spikes/system-services`, on both hosts,
   measuring the list above:
   - printing: Windows' print dialog with `Print` against `ShowPrintUI`, the outcome each reports, and the UI thread
     while a dialog is open; GTK 4's print dialog on a WebKit view; `window.print()` on both engines; print to PDF on
     Windows with options;
   - the taskbar in Windows Sandbox: progress states and a drawn badge at 100 % and 150 %;
   - power and session events: lock and unlock in Windows Sandbox, the messages a hidden top-level window gets, logind
     signals and inhibitors against a fake logind on a private bus; real sleep and wake only as a check that needs
     the user at the PC;
   - network: losing the network in Windows Sandbox (`netsh` in a networked guest) and in the Linux namespace, as the
     page, `NetworkChange` and each OS's own monitor see it;
   - crashes: each failure above in a NativeAOT executable, and what a start can tell about the run before it.

   Not taken: building the services unmeasured.
2. **One slice, built in steps, with one exit.** Recommended, in this order:
   1. log rotation, crash records, `IAppHealth` and `diagnostics.collect()` (every later step logs into them);
   2. power and session events, `KeepAwake`, and network status;
   3. taskbar progress and badges;
   4. resource usage;
   5. printing and print to PDF;
   6. the Notebook and the exit's proof.

   Each step lands with its tests on both hosts. Not taken: one slice per service.
3. **Which window a per-window service acts on** (`ITaskbar`, `IPrinting`). Recommended: in a command's scope, the
   calling window (`ISparCall.Window`); anywhere else, the main window; and `IAppWindow.Taskbar` and
   `IAppWindow.Printing` for a chosen window. Not taken: a window argument on every call; the main window only.
4. **Printing.** Recommended:
   - `print.show()` answers once the job is handed to the printer or the dialog is closed: success, or `dismissed`,
     `noPrinter`, `unavailable`, `failed`. On Windows Spar shows the system's print dialog itself, on a thread of its
     own, then prints with WebView2's `Print` and the chosen printer, copies, pages and orientation, if the spike
     shows `ShowPrintUI` cannot report the outcome (it showed that); on Linux GTK's asynchronous `GtkPrintDialog`
     through the portal, `unavailable` without one, and WebKit's print operation without its dialog (changed by
     decision "M3f: the system-services spike's proposals"; first recommended: WebKit's print operation with its
     dialog).
   - `window.print()` does the same as `print.show()` on both hosts.
   - `print.toPdf(options)` asks where to save through the save dialog and writes with a safe write;
     `IPrinting.ToPdfAsync(options, folderGrant, name, ct)` writes into a grant with no dialog. Options: paper (`A4`,
     `Letter`), landscape, margins and background, as in 3.8.
   - Printing only the page as it is, styled by `@media print` (3.8); a document in a hidden window stays for later.

   Not taken: the browser's own print preview; printing without asking from the page.
5. **Taskbar progress and badges.** Recommended:
   - Windows: `ITaskbarList3` progress and an overlay icon, set again after `TaskbarButtonCreated`; the badge a count
     Spar draws in the theme's accent colours at the DPI, "9+" above 9 at 16 px and "99+" above 99 at larger
     sizes (decision "M3f: the system-services spike's proposals"), or the app's own PNG; the overlay's
     description says the count, for screen readers.
   - Linux: the `com.canonical.Unity.LauncherEntry` signal for the desktop file named by the app id, which docks and
     panels that support it show; `IsAvailable` is true only when a desktop file with that id is installed, so before
     M4's installer it is false.
   - Tests: a fake `app.Taskbar` records the calls; the real one runs in Windows Sandbox.

   Not taken: a badge in the tray icon; `IsAvailable` true on Linux whatever is installed.
6. **Power and session events.** Recommended:
   - one source per app, on the main UI thread's hidden top-level window (a message-only one gets no broadcasts):
     `WM_POWERBROADCAST` and `RegisterSuspendResumeNotification` for sleep and wake, `WTSRegisterSessionNotification`
     for lock and unlock; on Linux logind's `PrepareForSleep` and the session's `LockedHint`.
   - `SessionEnding(Deadline)` comes from the session-end close M3d built, before the guards are asked, its deadline
     the end of that close.
   - The page's `system.on("suspending" | "resumed" | "locked" | "unlocked" | "sessionEnding", handler)`, returning
     a function that removes it.
   - `Suspending` waits for nobody: on Windows the system gives about 2 s; on Linux Spar holds a delay inhibitor
     only until its handlers have been called, within logind's limit.
   - `IPower.KeepAwake(reason)`: on Windows `PowerCreateRequest` and `PowerSetRequest` with the reason (it shows in
     `powercfg /requests`) rather than `SetThreadExecutionState`, which belongs to a thread and would end on another
     thread after an `await`. Like the Windows request, it stops the machine sleeping when idle but not a sleep the
     user asks for, and never keeps the display on; on Linux the spike picks between logind's `idle` inhibitor and
     the desktop portal's `Inhibit` by which one does that on GNOME and KDE (the spike could not tell without a
     desktop session; it is a check that needs the user at the PC).
   - Tests: fakes in the test host (`app.SystemEvents.Raise(…)`, `app.Power.Holds`); the real sources in window
     tests through posted messages on Windows and a fake logind on Linux; real sleep is a check that needs the user.

   Not taken: a cancellable sleep; a per-window source.
7. **Network status.** Recommended: `INetworkStatus` on each OS's own monitor rather than `NetworkChange`, if the
   spike shows `NetworkChange` misses a lost network behind virtual adapters: `GetNetworkConnectivityHint` and
   `NotifyNetworkConnectivityHintChange` on Windows, GIO's network monitor on Linux (the one WebKit follows). Then
   `IsMetered` is reported on both OSes, not only on Windows. `Watch()` stays debounced to about 1 s, and the page
   keeps `navigator.onLine` with no SDK API. Not taken: an SDK API for the page.
8. **Log rotation.** Recommended:
   - the file rotates during the run as well as at start: over 10 MB, `app.log` becomes `app.1.log`, the others
     move up, and the oldest of 5 is deleted;
   - `spar.Logging(l => l.Rotation(files: 5, megabytes: 10))` changes the numbers;
   - every process opens the file so it can be renamed while open (`FILE_SHARE_DELETE` on Windows), and only the
     instance that holds the single-instance lock rotates; another process writing at that moment finishes in the
     renamed file;
   - the rotation runs on the writer's task, never on a caller's thread.

   Not taken: a file per day; rotation only at start.
9. **Crash records.** Recommended:
   - an unhandled .NET exception writes one JSON file in the crashes folder (`spar.Folders(f => f.Crashes(…))`) with
     the time, the app's and Spar's versions, the OS and engine versions, the exception's type, message and stack
     with inner exceptions, and the thread; then the log line, then the process ends as .NET ends it;
   - a run that ends without a clean exit and without a record (a native fault, a stack overflow, `FailFast`, a kill)
     is found by the next start from a mark left by the run, and becomes a record with no exception: "ended
     unexpectedly";
   - a crash of the web engine's processes is logged, as now, and is not a crash record;
   - `IAppHealth.LastCrash` is the newest record written since the previous start, or none; the 10 newest are kept;
   - no memory dumps: their size and the data in them would need a decision of their own.

   Not taken: Windows Error Reporting's local dumps, which need a per-machine registration; dumps by default.
10. **`diagnostics.collect()`.** Recommended:
    - the zip holds the log files, the crash records, `logging.json` and a short `about.json` (versions, the OS, the
      engine, the folders' sizes); never settings, `windows.json`, credentials or the browser profile;
    - on the page it asks where to save through the save dialog, the suggested name `<app id>-diagnostics-<UTC
      date>.zip`, and answers with the file's name; it needs a user activation, as `openExternal` does;
    - `IAppHealth.CollectAsync(folderGrant, name, ct)` writes it with no dialog; both write with a safe write, off
      the UI thread;
    - the zip is written by .NET's `System.IO.Compression`, and its cost to the executable is measured against the
      harness budget.

    Not taken: an upload; a page API without a user activation.
11. **Tests and the exit's proof.** Recommended:
    - window tests on both hosts for each service, with the fakes above for what reaches the system;
    - in Windows Sandbox: the taskbar, printing to the "Microsoft Print to PDF" printer through Spar's dialog, lock
      and unlock, losing the network, a crash and the next start's record;
    - the Notebook: print a page and save it as PDF, "Send diagnostics" in its settings, and the export's progress on
      the taskbar;
    - the app model: 3.8 to 3.13 through real Spar, with their stand-ins removed from `Planned`;
    - checks that need the user at the PC: real sleep and wake, a real printer, a Linux dock showing the badge;
    - budgets from the spike where a number matters (a print to PDF, the resource sampler's cost).

    Not taken: proof through Spar's own tests only.

**Built** (2026-12-01, on `m3`; decision "M3f: system and diagnostics (implementation record; choices for review; 2026-12-01)", its 40 choices accepted by the user, decision "M3f's choices accepted"; the system-services spike's results in `spikes/system-services/RESULTS.md`; `docs/evidence/m3f-system-diagnostics.md`): log rotation during the run, crash records from `AppDomain.UnhandledException` and the run mark, `IAppHealth` and `diagnostics.collect()` with Spar's own zip; `ISystemEvents` and the page's `system.on` from a hidden top-level window on Windows and logind on Linux, `IPower.KeepAwake` through the power request, the portal or logind, and `INetworkStatus` on each OS's own monitor; `ITaskbar` and the page's `taskbar` on the taskbar button (a Spar-drawn badge) and the Unity launcher entry; `IResourceUsage` with WebView2's process list and the app's WebKit children; `print.show()`, `print.toPdf()`, `window.print()` and `IPrinting` through Spar's own print dialog on Windows and the print portal on Linux; the test host's fakes for each (`app.SystemEvents`, `Power`, `Network`, `Taskbar`, `ResourceUsage`, `Printing`). The Notebook prints its page's preview (Ctrl+P), saves it as a PDF, exports every page with its progress on the taskbar, and sends diagnostics from its settings. `docs/app-model.md` 3.8 to 3.13 build through real Spar with no stand-in left. Windows Sandbox's suite passed 52 of 52 (the taskbar on a real button and after an Explorer restart, lock and unlock, losing the network, crash records, printing without a printer). Budgets recorded: an A4 PDF in about 125 ms, a resource sample in 0.2 µs. Left: a real printer, real sleep and a Linux desktop's dock, portal and idle inhibitor (checks that need the user at the PC); the unexplained lost clicks of full Linux window runs, as in M3d and M3e; `WireShapes.Tests.GrantsClientTests`' intermittent failure; rounded, bordered buttons not drawn the same bytes in two captures (a pitfall).

### M4: release qualification

- **Production run:** the Sandbox test level (Windows), and a clean-machine Linux run.
- **Performance budgets:** measured with one protocol: the host's milestones, release builds, one change per comparison, medians and ranges. Regression suites (BenchmarkDotNet for runtime paths, a build-timing harness for builds) compare each change with stored baselines; see the test-framework topic.
- **Runtime support:** the minimum supported WebView2 Runtime and WebKitGTK versions, confirming or replacing the provisional minimums of M1b and M1c (WebKitGTK 2.48), with fallback when newer interfaces are missing. Also whether arm64 is qualified or documented as untested.
- **Distribution decision:** Windows (single exe, installer?) and Linux (deb, rpm, Flatpak or AppImage, with WebKitGTK as a dependency).
- **Signing and privacy (section 3c):** a signed executable and Linux packages; privacy defaults for telemetry and log redaction.
- **What a Production CoreCLR publication carries that is not production code** (user, 2026-11-26; decision "Review of non-production code in CoreCLR publications"): list every type, resource and dependency of Spar's that a framework-dependent or single-file Production publication contains only switched off (today the test session, the development server, Hot Reload's types and M2a's devtools in `Spar.dll`, `Spar.Windows.dll` and `Spar.Linux.dll`), and for each one decide how it leaves the publication, for example in assemblies only the Development and Test variants reference, as `Spar.Loopback` already is. Proved by a test on the publication, as the boundary test proves it for NativeAOT.

Also waiting for M4, from earlier decisions:
- **Upgrades and data migration** (the open question "Upgrades and data migration", to be decided before the
  distribution decision): an installed app's move to a new version, its data and settings folders, the web profile
  after an update, a downgrade, and a failed migration.
- **The features waiting for the installer** (decision "M3's decide-first questions", item 7): notifications, deep
  links and file associations, each of which needs the app registered with the system. The Linux launcher entry needs
  an installed desktop file (M3f).
- **Where Spar's packages are published,** with what version scheme and release steps (the open question; the SQL
  Server tool uses Spar through packages only, from a local feed until then).
- **The floors on real systems:** Windows 10 22H2 (provisional, never run), WebView2 Runtime 139 (provisional), WebKitGTK
  2.48 and the oldest supported distribution, and arm64 (mapped, never run).
- **Measurement:** the regression suites (BenchmarkDotNet for runtime paths, a build-timing harness, stored baselines,
  CI noise: section 5, issue K), a black-box launch budget (decision "The black-box fixture (implementation record; choices for review)", item
  18), a bound on `Invoke` on the hidden desktop (decision "Invoke on the hidden desktop and the Notebook's size
  steps", item 4).
- **Delivery and supply chain** (`docs/research-review.md` section 10): the WebView2 Runtime's delivery modes, an SBOM,
  `SHA256SUMS`, whether symbols ship.
- **Spar's own skills evaluated,** with the performance and Windows Sandbox skills added (decision "M2e's decide-first
  questions", item 9).

Known:
- **Built already:** NativeAOT single executables on both OSes; single instance, relaunch with arguments
  (`spar.OnRelaunch`); settings files with a schema version and migration per record (M3b); the installation file
  beside the executable and data removal at exit (M3b, the Citrix setup); third-party notices embedded; crash records,
  logs and `diagnostics.collect()` (M3f); a Production boundary test for NativeAOT; the Windows Sandbox runner with its
  SYSTEM and user-session lanes; the CI workflow on Windows and in the Linux image.
- **Measured:** the WebView2 Runtime's delivery modes and an AppImage's size only as reported by others (research
  review section 10), never in Spar; nothing yet on MSIX, an installer, deb, rpm or Flatpak.

**Decide first** (settled 2026-12-01: the user accepted all eleven recommendations; decision "M4's decide-first questions"):
1. **M3 before M4.** Recommended: `m3` goes to `main` as a pull request, ready once CI is green on both OSes and every
   commit is signed, and you merge it; M4 branches from `main` as `m4`. Not taken: M4 on top of an unmerged M3.
2. **A spike first: distribution.** Recommended: `spikes/distribution`, measuring on both OSes what each format gives a
   Spar app, with notifications, a deep link and a file association as the test of registration:
   - Windows: the single executable as today with a per-user registration Spar writes (Start menu shortcut with the app
     id as its AppUserModelID, `HKCU` protocol and file-type keys, an uninstall entry); MSIX (identity, its manifest's
     protocols and file types, App Installer updates, what it forbids); an MSI built with WiX. Each on a clean Windows
     Sandbox, a per-user and a per-machine install, Citrix-style deployment (the installation file beside the
     executable), size, signing cost, and how an update replaces a running app.
   - Linux: deb and rpm with WebKitGTK as a dependency, Flatpak on the GNOME runtime (portals, sandbox, size), AppImage
     (the size and glibc floor), each on a stock distribution container.
   Not taken: deciding the formats from documentation alone.
3. **Slices after the spike,** each with its own exit as in M3. Recommended, in this order:
   1. M4a distribution and upgrades: the formats chosen from the spike, built by Spar's SDK; upgrades and data
      migration; signing hooks for the app's executable and packages; Spar's own packages published;
   2. M4b registration features: notifications, deep links and file associations, and the Linux desktop file, on the
      chosen formats, each designed with a compiled `docs/app-model.md` example first;
   3. M4c platform floors: WebView2 Runtime 139, Windows 10 22H2, WebKitGTK 2.48 on the oldest distributions chosen,
      arm64;
   4. M4d measurement: the regression suites with stored baselines, the black-box launch budget, the release-build
      protocol for every budget in the plan's table;
   5. M4e release readiness: the Production run (Windows Sandbox and a clean Linux machine, installing the real
      package), CoreCLR publications without Spar's test and development code, privacy defaults and redaction, SBOM
      and checksums, Spar's own skills evaluated.

   Not taken: one slice; measurement first (the formats change what is measured).
4. **Upgrades and data migration.** Recommended: Spar records the app version that last ran in the data root; on a
   newer version it runs the app's `spar.OnUpgrade((from, to, services) => …)` once, before any window, the settings
   records migrating as M3b built; a failed upgrade is a start-up problem with its own exit code and the data left as
   it was; a downgrade (data newer than the app) refuses to start with the start-up message unless the app allows it
   in C#; the web profile is kept across updates. Not taken: no hook (each app on its own); migrating the web profile.
5. **Updates.** Recommended: Spar ships no updater in M4; an app updates through its package format (MSIX's App
   Installer, the distribution's repository) or its own means, with `spar.OnRelaunch` and the upgrade hook to finish
   the move. Not taken: a Spar update service now (signature checks, delta downloads and rollbacks are a product of
   their own).
6. **Signing and Spar's packages.** Recommended: an app's executable and packages are signed by the app's own command
   through an MSBuild hook after publish (`SparSign`, documented with Azure Trusted Signing and with a certificate);
   Spar signs nothing of an app's. Spar's own packages go to nuget.org from GitHub Actions with trusted publishing,
   versions `0.x` with SemVer prereleases until the first stable release, deterministic builds and SourceLink.
   Not taken: Spar holding a signing certificate for apps; a private feed only.
7. **Privacy defaults and redaction.** Recommended: Spar's logs and spans never carry a command's payload, a grant's
   path outside Development, or a credential; an app value reaches them only through the app's own log calls; a
   redaction pass in Spar's file logger masks connection-string secrets (`Password=`, `Pwd=`, `Authorization`) in every
   line, the app's included, on by default with a C# opt-out; telemetry stays off without an endpoint. An audit of
   what Spar logs today comes first. Not taken: a structured "sensitive" marker on contracts now.
8. **Platform floors.** Recommended: WebView2 139 checked with a fixed-version Runtime 139 in Windows Sandbox (a test
   build that allows the browser folder override); Windows 10 22H2 in a virtual machine you set up (a change to your
   machine, so yours to make); WebKitGTK in containers of the oldest distributions chosen (Debian 13, Ubuntu 24.04 and
   Fedora's current, each with its own WebKitGTK); arm64 qualified in CI on GitHub's arm64 runners (Linux, and Windows
   11 arm64) for the unit, window and black-box tests. Not taken: arm64 documented as untested.
9. **Measurement.** Recommended: BenchmarkDotNet for dispatch, the serializers, the codec and the bridge session, its
   baselines committed and compared with a tolerance, run locally and weekly in CI on one runner, a regression a
   warning in CI and an error locally; the build-timing harness extends the no-op build test; every budget in the
   plan's table measured once more in Release at M4d's exit. Not taken: benchmarks failing every CI run (runner noise).
10. **CoreCLR publications.** Recommended: the test session, the development server, Hot Reload's types and the
    devtools move into assemblies that only the Development and Test variants reference, as `Spar.Loopback` already
    is, proved by a test on a framework-dependent and a single-file Production publication. Not taken: switched off in
    place (decision "Step 7's two findings" accepted that only until now).
11. **The exit's proof.** Recommended: the Notebook installed from each chosen package on a clean Windows Sandbox and
    a clean Linux container, its black-box tests run against the installed app, an update to a newer version that
    migrates its data, a notification, a deep link and a file association opening it; the SQL Server tool built from
    Spar's published packages; the checks that need the user at the PC listed with M4's own (a real update on your
    machine, signing with your certificate, Windows 10).

#### M4a: distribution and upgrades

The formats chosen from the distribution spike (decisions "Windows distribution: MSIX, the single executable and an
MSI", "The bare executable registers itself only when the app opts in" and "The distribution spike's other proposals"),
built by Spar's SDK; upgrades and data migration (decision "M4's decide-first questions", item 4); the signing hook
(item 6); Spar's own packages published (item 6). The registration features themselves (notifications, deep links,
file types, the bare executable's self-registration, the Linux desktop file's use) are M4b's.

Known:
- **Built already:** NativeAOT single executables on both OSes; `SparAppId` (SPAR130) and `SparAppName` (the
  assembly's name by default) as project properties the generator sees; the exit codes 0 and 2–10 (plan section 3,
  "Missing prerequisites"); settings files with a schema version and migration per record (M3b); the installation file
  beside the executable (M3b); the tray's icon, a PNG the build embeds, identified in Production by a GUID made from the
  app id (M3e). No app icon: the executable carries none, and nothing makes the icons a package needs.
- **Measured** (`spikes/distribution/RESULTS.md`): each format's install, registration, update of a running app and
  removal on Windows Sandbox and stock Ubuntu 24.04, Debian 13 and Fedora 43 containers; sizes and signing times; MSIX
  moving the data root into the package; the signed MSI's 120 s offline; `desktop-file-utils` needed for GIO handlers;
  Spar's `bwrap` trial failing inside Flatpak; the Linux publish carrying `Spar.Windows.pdb`. The spike called
  makeappx and signtool from an installed Windows SDK and WiX 6.0.2 as a local .NET tool.
- **Not measured:** the MSIX manifest's opt-out of the data-root redirection; makeappx, signtool and WiX taken from
  NuGet packages in an app's build, with no Windows SDK installed; a moved bare executable's tray icon (Windows ties a
  tray GUID to the executable's path, pitfall "notification-area icon"); a standard user (M4b's check).
- **Names on nuget.org** (2026-12-03): `Spar`, `Spar.Sdk`, `Spar.Tool`, `Spar.Testing`, `Spar.Client` and
  `Spar.Windows` do not exist there; whether the `Spar.` prefix is reserved by someone was not checked. The client ships
  inside `Spar.Sdk`, so npm is not needed.

**Decide first** (settled 2026-12-03: the user accepted all ten recommendations; decision "M4a's decide-first questions"):
1. **A spike first: packaging.** Recommended: `spikes/packaging`, in Windows Sandbox:
   - the MSIX data root: the manifest's opt-out of file-system redirection for `%LOCALAPPDATA%\<app id>` (decided by
     the user, "The distribution spike's other proposals", item 1): where the data goes, whether the bare executable
     and the MSI then see the same data, and whether it survives the package's removal;
   - the tools from NuGet: makeappx and signtool from `Microsoft.Windows.SDK.BuildTools`, and WiX from
     `WixToolset.Sdk`, in a build with no Windows SDK installed (the guest has none), their sizes and times;
   - the bare executable's tray icon after the file is moved or copied to another folder, and what Spar does when
     `Shell_NotifyIcon` refuses the GUID.

   Not taken: building the formats on the spike's tools as they were (an installed SDK, a global WiX tool).
2. **Where a package's facts come from.** Recommended: the app's project, next to `SparAppId`: `SparAppName` (the name
   people see), the standard `Version`, `Company` (the publisher's name people see) and `Description`, and one new
   `SparAppIcon`, a square PNG of at least 256 px from which the build makes the executable's icon, MSIX's logos and
   the Linux icons. MSIX's `Publisher`, which must equal the signing certificate's subject, is `SparMsixPublisher`,
   needed only for MSIX. A missing or invalid fact a format needs is a build error naming the property. Not taken: a
   manifest file per format written by the app (an escape hatch can come later); facts declared in `Program.cs`.
3. **How the build makes the packages.** Recommended:
   - `dotnet publish -c Release -p:SparPackages=msix;msi` (Windows: `exe`, `msix`, `msi`; Linux: `deb`, `rpm`,
     `flatpak`), each package written to `bin/Production/packages/`, the executable signed first (decision 6) and each
     package after it; publishing for one OS only on that OS (NativeAOT does not cross-compile);
   - Windows' tools from NuGet packages Spar pins (makeappx and signtool from `Microsoft.Windows.SDK.BuildTools`, WiX
     through `WixToolset.Sdk` in a project Spar writes under `obj/` and builds in-process), if the spike shows they
     work without an installed SDK;
   - deb with `dpkg-deb` and rpm with `rpmbuild`, found on the build machine's path and reported by `spar doctor`
     (Spar's CI image gets `rpm`);
   - Flatpak: Spar writes the manifest, the desktop file and the metainfo file under `obj/`, and runs
     `flatpak-builder` when it is installed; a missing `flatpak-builder` is an error naming the package to install;
   - `exe` is the executable alone, signed, with its SHA-256 next to it.

   Not taken: Spar writing the MSIX, MSI, deb and rpm formats itself; a separate packaging command outside the build.
4. **WiX's version.** WiX 7 asks to accept its Open Source Maintenance Fee EULA before it builds; 6.0.2 asked nothing in
   the spike. Recommended: WiX 6.0.2 pinned by Spar, with a property `SparWixVersion` for an app that has accepted
   WiX 7's EULA itself; accepting it is never Spar's. Not taken: WiX 7 by default.
   **Replaced** (decision "The MSI needs the app's own WiX"): 6.0.2's package carries the same EULA, binding by use, so
   Spar brings in no WiX; `msi` needs the app's own `WixToolset.Sdk` reference and a property saying its owner
   accepted WiX's licence.
5. **The MSI's scope.** Recommended: one dual-purpose MSI (`HKMU`, as in the spike): per machine by default, which is
   what IT deploys, and per user with `msiexec /i … MSIINSTALLPERUSER=1` with no administrator rights; its upgrade
   code a name-based GUID of the app id, so every version upgrades the last; a major upgrade on every version, with
   the Restart Manager closing a running app as measured. Not taken: two MSIs; per user by default.
   **Changed** (decision "The MSI installs per user by default"): WiX's dual-purpose scope writes `MSIINSTALLPERUSER=1`,
   and only that scope marks the package as needing no elevation, so the MSI installs per user by default and per
   machine with `ALLUSERS=1`.
6. **Signing.** Recommended (shape of decision "M4's decide-first questions", item 6): `SparSignCommand`, the app's own
   command line with `{file}` in it, run for the executable before it is packed and for each package after, in
   Production publications only; a failure fails the publish. The guide documents it with Azure Trusted Signing
   (`dotnet sign`) and with a certificate file. Spar's own tests sign with a test certificate made under `obj/` and
   trusted only inside Windows Sandbox. An unsigned MSIX cannot be installed, so `msix` without `SparSignCommand` is a
   build error. Not taken: Spar holding certificates; signing Debug builds.
7. **Upgrades.** Recommended, as decided in "M4's decide-first questions", item 4, with these details:
   - the data root holds `app-version.json` with the version that last ran, written after a successful start;
   - a newer version runs `spar.OnUpgrade((from, to, services) => …)` once, before any window, after the settings
     records have migrated; on success the file is rewritten;
   - a failed upgrade is a start-up problem with exit code 11 and the data left as it was (the hook gets the services
     but no window, and its own failure is the app's to undo);
   - data newer than the app (a downgrade) refuses to start with exit code 12 and the start-up message, unless the app
     calls `spar.AllowDowngrade()`;
   - the WebView2 and WebKitGTK profiles are kept across versions untouched;
   - both codes are added to the table in plan section 3, like the others, the same on both OSes.

   Not taken: migrating the web profile; a version per settings file only.
8. **Spar's own packages.** Recommended (shape of decision "M4's decide-first questions", item 6): a release workflow
   on GitHub Actions that packs every package with SourceLink and deterministic builds and pushes them to nuget.org
   with trusted publishing when a tag `v0.x.y[-preview.n]` is pushed; the first version `0.1.0-preview.1`. You create
   the nuget.org account and its trusted-publishing policy, request the `Spar.` prefix's reservation and push the
   first tag: each is yours (an account, a publication). Until then the SQL Server tool uses the local feed. Not taken:
   publishing from a developer's machine; a private feed.
9. **One slice, built in steps, with one exit.** Recommended, in this order:
   1. the spike (decision 1);
   2. the package facts and the app icon (decision 2), the executable's icon on Windows; **built** (design, section 1, "The app's facts and icon"): `SparAppName` and `SparAppIcon`, the `.ico` and the window's icons, SPAR131; `Company`, `Description` and `SparMsixPublisher` are checked by the formats that need them (steps 4–7);
   3. upgrades and data migration (decision 7); **built** (`docs/app-model.md` 3.23; decision "Upgrades: the implementation's choices"): `app-version.json`, `spar.OnUpgrade`, `spar.AllowDowngrade()`, exit codes 11 and 12, `SparTestOptions.DataVersion`;
   4. signing and the `exe` and `msix` packages (decisions 3 and 6), with the data root as the spike decides; **built** (design, section 1, "The app's packages and signing"; guide `docs/guide/packages.md`; decision "Packages and signing: the implementation's choices"): `SparPackages`, `SparSignCommand`, SPAR141–SPAR145, the MSIX installed in Windows Sandbox with the data root kept (`docs/evidence/m4a-packages.md`);
   5. the MSI (decisions 4 and 5); **built** (design, section 1, "The app's MSI"; guide `docs/guide/packages.md`; decision "The MSI: the implementation's choices"): `msi` from the app's own `WixToolset.Sdk` and `SparWixLicenseAccepted`, SPAR146, installed in Windows Sandbox per user and per machine, upgraded while running and removed (`docs/evidence/m4a-msi.md`);
   6. deb and rpm, with the Linux publication without `Spar.Windows.pdb`; **built** (design, section 1, "The app's deb and rpm"; guide `docs/guide/packages.md`; decision "The deb and the rpm: the implementation's choices"): `deb` and `rpm` from `dpkg-deb` and `rpmbuild` on the build machine, SPAR147, installed from the file on Ubuntu 24.04, Debian 13 and Fedora 43 in stock containers, started from the menu entry, upgraded while running and removed with the data kept (`docs/evidence/m4a-linux-packages.md`);
   7. Flatpak: the start-up check's Flatpak path and the `flatpak` package; **built** (design, section 1, "The app's Flatpak"; guide `docs/guide/packages.md`; decisions "Flatpak: the user's choices" and "Flatpak: the implementation's choices"): `flatpak` from `flatpak-builder` and the GNOME 51 runtime on the build machine, `SparAppCategories`, `SparFlatpakRuntimeVersion`, `SparFlatpakPermissions`, SPAR148, the host's Flatpak path (no bwrap trial, `C.UTF-8` under the C locale), installed per user in a container, started, upgraded while running, downgraded and removed with the data kept (`docs/evidence/m4a-flatpak.md`); the real desktop is a check that needs the user;
   8. Spar's own packages and the release workflow (decision 8); **built** (design, section 1, "Spar's own packages on nuget.org"; decisions "Spar's own packages: the user's choices" and "the implementation's choices"): `LICENSE` (MIT), the packages' metadata, readme and symbols, `.github/workflows/release.yml` and `eng/check-packages.cs`, packed and checked locally (`docs/evidence/m4a-release.md`); the dry run on GitHub runs with the pull request; the nuget.org account, the trusted-publishing policy, the `release` environment, the `Spar.` prefix reservation and the first tag are yours;
   9. the Notebook and the exit's proof; **built** (decisions "The Notebook and the exit's proof: the user's choices" and "the implementation's choices"; `docs/evidence/m4a-exit.md`): the Notebook 2.0 with its icon, its facts and `OnUpgrade` giving 1.0's plain pages a front matter, `SPAR_BLACKBOX_EXECUTABLE_<NAME>` for the black box against an installed app, the Sandbox job `notebook/Install` (bare executable, MSIX, MSI per user and per machine), `eng/notebook-packages/` (deb and rpm on Ubuntu 24.04, Debian 13 and Fedora 43, the Flatpak in the CI image), and every format published in CI; the black-box fixture assigns its job after a suspended creation, since Windows refuses a job at creation for a packaged app while another of its processes runs (`spikes/msix-relaunch`), so the MSIX's black box runs all seven tests and its kill on close is checked.

   Each step lands with its tests. Not taken: one slice per format.
10. **The exit's proof.** Recommended: the Notebook published into every format by the SDK in CI (Windows formats on
    the Windows runner, Linux formats in the Linux image); in Windows Sandbox the MSIX, the MSI per machine and per
    user and the bare executable installed, started, upgraded from 1.0 to 2.0 with an `OnUpgrade` that migrates a page
    file, refused on a downgrade, and removed, with the black-box tests run against each installed app; the same for
    deb on Ubuntu 24.04 and Debian 13 and rpm on Fedora 43 in stock containers; the Flatpak built and started in a
    container as far as a container allows, and on a real Linux desktop as a check that needs the user at the PC (or
    a VM with a desktop session, if you set one up); Spar's packages packed by the release workflow in a dry run.
    Signing with your own certificate or Trusted Signing account is a check that needs the user. Not taken: proof
    through Spar's own tests only.

#### M4b: registration features

Notifications, deep links, file types and the Linux desktop file's use, on the formats M4a built (decision "M4's
decide-first questions", item 3), with the bare executable's own registration as the user chose it (decision "The bare
executable registers itself only when the app opts in").

Known:
- **Built already:** single instance and relaunch with arguments (`spar.OnRelaunch`, `docs/app-model.md` 3.14), which a
  link or a file opened while the app runs would reach; the app id, `SparAppName` and `SparAppIcon`; the process's
  AppUserModelID, set by the Windows host; the MSIX manifest; the MSI's Start menu shortcut with the app id as its
  AppUserModelID, and its value `HKMU\Software\Spar\<app id>` `Installer` = `msi`; the deb, rpm and Flatpak desktop
  files (`Name`, `Comment`, `Exec`, `Icon`, no `MimeType`), the deb and rpm depending on `desktop-file-utils` and
  `shared-mime-info`; `spar.Shell(…).AllowOpening(…)` (6.6), which opens files with their own program and registers
  nothing.
- **Measured** (`spikes/distribution/RESULTS.md`, Windows Sandbox as an administrator, stock Linux containers): on every
  Windows format the protocol link and the `.sparnote` file started the app with the URI or the path; a toast through
  `ToastNotificationManager.CreateToastNotifier(<app id>)` showed with the app's name and icon on every format, and on
  the bare executable only with both the `AppUserModelId` key and the Start menu shortcut (with no registration nothing
  appeared); the bare executable's five `HKCU` entries and shortcut took 34 ms; on Linux GIO found the handlers only
  when `desktop-file-utils` was installed before the package.
- **Not measured:** a standard user and the installed-apps page hidden by policy (both required by the decision above);
  a click on a notification reaching the app, running or not; a toast from NativeAOT through hand-written WinRT COM
  (decision "CsWinRT 3.0 preview: not now"); any notification on Linux (no notification server in the containers or
  under WSLg); Flatpak's notification portal and its export of a scheme and file types.

**Decide first** (settled 2026-12-04: the user accepted all ten recommendations; decision "M4b's decide-first questions"):
1. **Where M4b is built.** Recommended: PR sotsera/spar#8 (M4a) is merged once its CI is green, by you; M4b branches
   from `main` as `m4b`, with its own pull request. Not taken: M4b stacked on the open M4a pull request.
2. **A spike first: `spikes/registration`.** Recommended:
   - in Windows Sandbox, as a standard user made in the guest: the bare executable's registration and removal (the
     installed-apps entry, the shortcut, the protocol, the file type, the `AppUserModelId` key), again with the
     installed-apps page hidden by policy; a toast from NativeAOT through hand-written WinRT COM, and its size; a click
     on a toast and on its button, through protocol activation (the app's own scheme, no COM server) and through a COM
     activator (`ToastActivatorCLSID` on the shortcut), with the app running and not running, on the bare executable,
     the MSIX and the MSI;
   - on Linux: `org.freedesktop.Notifications` against a real notification server in a container's session, its
     `ActionInvoked` while the app runs and what reaches an app that is not running; the portal's `Notification` and
     the export of a scheme and file types inside a Flatpak.

   Not taken: building from the documentation alone.
3. **How an app declares its links and file types.** Recommended: in `Program.cs`, read by the build as constants, as the
   window kinds and the CSP are, so every package lists them:
   - `spar.DeepLinks(d => d.Scheme("sqltool"))`, schemes in lower case, an analyzer refusing the ones the system or the
     browser owns (`http`, `https`, `file`, `ms-…` and the like);
   - `spar.FileTypes(f => f.Add(".sqlrecipe", "SQL Server recipe"))`, offered in "Open with" only unless
     `.Default()` asks to be the default program, with a MIME type on Linux (`application/x-<app id>-<extension>`
     unless given) and the app's icon unless given.

   Each designed with a compiled `docs/app-model.md` example first. Not taken: declarations in the project file; a
   manifest per format.
4. **How a link or a file reaches the app.** Recommended: Spar registers its own arguments for them (`--spar-link
   "%1"`, `--spar-file "%1"`), so they never mix with the app's, and calls one handler, `spar.OnOpen((request,
   services) => …)`, with `request.Link` (a `Uri`) or `request.Files`, on the first launch once the main window's page
   is ready, and on every relaunch; `OnRelaunch` keeps the other arguments. Links and files are untrusted input: Spar
   checks only that the scheme is declared and the file exists, and the documentation says the rest is the app's to
   check. Not taken: each app parsing raw arguments itself.
5. **Notifications.** Recommended: `INotifications.ShowAsync(notification, ct)` in C#, and `notifications.show({ title,
   body, buttons })` in the page only when the app declares `spar.Notifications()` (denied by default, level 2 of plan
   section 3c). A title, a body, the app's icon, up to three buttons and an id to replace or remove one; a click raises
   `spar.OnNotification((activation, services) => …)` with the id and the button, also when the click started the
   app. No images, sounds, progress or scheduling in the first version. The test host's fake records them
   (`app.Notifications`), as the tray's does. Not taken: the web `Notification` API in the page (no click into a closed
   app, and one more permission to gate).
6. **The bare executable's registration** (the decision above). Recommended:
   - `spar.Registration(r => r.OnFirstStart().InstalledAppsEntry())`, `IAppRegistration` (`RegisterAsync`,
     `RemoveAsync`, `State`) for a page button, and `--spar-unregister` on the command line;
   - it writes what items 3 to 5 need: the protocol and file-type keys, the `AppUserModelId` key and the Start menu
     shortcut, and the uninstall entry only with `InstalledAppsEntry()`, whose command runs `--spar-unregister`;
   - skipped with package identity, and where `HKMU\Software\Spar\<app id>` says `msi`; written again when the
     executable's path changed;
   - on Linux the same opt-in, for an app shipped as a plain archive, writes `~/.local/share/applications/<app
     id>.desktop` and the MIME types under `~/.local/share/mime/`, and runs `update-desktop-database` and
     `update-mime-database` when they are installed.

   Not taken: Windows only.
7. **The packages.** Recommended: the MSIX manifest gets `uap:Protocol` and `uap:FileTypeAssociation`, the MSI the same
   keys under `HKMU`, and both the toast activation the spike settles; the deb, rpm and Flatpak desktop files get
   `MimeType=` (`x-scheme-handler/<scheme>` and the file types) and `%u` or `%F` in `Exec`, with a shared-mime-info file
   for the file types; the Flatpak's permissions change only if the spike shows a need.
8. **Tests that leave the developer's machine as it was** (`AGENTS.md`). Recommended: the registration writes through
   an interface, faked in unit tests; the real writes and removals run only in Windows Sandbox (both lanes, and the
   standard user in a lane of its own) and in Linux containers with a private `HOME`; Linux notifications against a
   fake notification server on the test process's private D-Bus session; Windows toasts only in Sandbox.
9. **One slice, in steps, with one exit.** Recommended, in this order: 1 the spike; 2 the declarations and the packages
   (items 3 and 7); 3 `OnOpen` (item 4); 4 the bare executable's registration on both OSes (item 6); 5 notifications
   on Windows; 6 notifications on Linux; 7 the Notebook and the exit's proof. Each step lands with its tests.
10. **The exit's proof.** Recommended: the Notebook declares a scheme that opens a page by name, offers itself in "Open
    with" for `.md` without claiming the default, and notifies when an export finishes, the click opening the export.
    In Windows Sandbox on the bare executable (registered and removed as a standard user), the MSIX and the MSI per
    user and per machine, and on Linux on the deb, the rpm and the Flatpak: a link and a file open the app, running and
    not, and a notification shows and its click reaches the app, through its black-box tests. GNOME's and KDE's
    notifications and the Flatpak's exports on a real desktop are checks that need the user.

**Step 1, the spike:** run 2026-12-04 (`docs/evidence/registration/RESULTS.md`): every link, file type and toast click reached
the app as a standard user on the bare executable, the MSIX and the MSI, and the Flatpak got links, files and
notification clicks, running and not. The user accepted its ten proposals (decision "The registration spike's
proposals"): toast clicks through a COM activator, the bare executable's notification keys written on start, the portal
and an exported D-Bus service inside a Flatpak, fdo outside one, and the test lanes.

**Step 2, the declarations and the packages:** built 2026-12-05 (decision "M4b step 2: the declarations and the
packages"; `docs/app-model.md` 3.24). `spar.DeepLinks` and `spar.FileTypes` are read by the build (SPAR113) and
registered by the MSIX (`uap3`, packed by makeappx), the MSI (`HKMU\Software\Classes`, built by WiX), and the deb, rpm
and Flatpak (`MimeType=`, `--spar-open %U`, a shared-mime-info file). Still open: the Linux packages built with these
files by their real tools, and a link or file reaching the app (step 3).

**Step 3, `OnOpen`:** built 2026-12-05 (decision "M4b step 3: `OnOpen`"; `docs/app-model.md` 3.24). Spar's arguments
become `OpenRequest`s (a link, or a launch's files), checked only for a declared scheme and an existing file, handed to
`spar.OnOpen` once the main window's page is ready and in order with the relaunches; the test host starts the app with
them and relaunches it (`app.RelaunchAsync`). WindowHost's executable got a link at start and a file and a link from
later launches, on Windows and on Linux in WSL. Still open: the system starting the app from a registered scheme or file
type (steps 4 and 7).

**Step 4, the bare executable's registration:** built 2026-12-05 (decision "M4b step 4: the bare executable's
registration"; `docs/app-model.md` 3.25). `spar.Registration(r => r.OnFirstStart().InstalledAppsEntry())` writes the
declared schemes and types for the current user (`HKCU\Software\Classes` and the installed-apps entry on Windows; a
desktop file and a shared-mime-info file under `XDG_DATA_HOME` on Linux), off the UI thread, again when the executable
moved or the declarations changed, never where an installer registered the app, in a Development build or with a moved
`LOCALAPPDATA`; `IAppRegistration` and `--spar-unregister` remove exactly what it wrote. The stores were tested in a
private registry hive and a temporary folder, the test host's in memory, and WindowHost's Production executable in the
black box on both OSes. Still open: the real registry and a standard user (Windows Sandbox), and the app's icon in the
Linux desktop file (step 7).

**Step 5, notifications on Windows:** built 2026-12-05 (decision "M4b step 5: notifications on Windows";
`docs/app-model.md` 3.26 and 6.18). `spar.Notifications()` lets C# (`INotifications`) and the page
(`notifications.show`) show toasts, through hand-written WinRT COM off the UI thread, and `spar.OnNotification` gets a
click, also when the click started the app, through a COM activator whose keys the bare executable writes on start, the
MSIX declares and the MSI installs. The test host records them (`app.Notifications`); a black-box run with a moved
`LOCALAPPDATA` shows none. In Windows Sandbox, WindowHost's executable showed a toast from its page, and a real click
reached it running and started it after it ended. Still open: the same on Linux (step 6), and a click on an installed
MSIX's and MSI's toast (step 7).

**Step 6, notifications on Linux:** built 2026-12-05 (decision "M4b step 6: notifications on Linux"; `docs/app-model.md`
3.26). Outside a Flatpak the app calls the notification server's `Notify` with its desktop entry, its buttons as actions
where the server shows them, and gets a click through `ActionInvoked` while it runs; inside one it calls the
notification portal and answers `ActivateAction` on its id's bus name, which the Flatpak's exported service file lets
D-Bus start. WindowHost's executable, in the black box against a fake notification server on a private bus in WSL,
showed, replaced and closed a notification and got its body's and its button's clicks. Still open: dunst and the
Flatpak's portal in the exit's container lane (step 7), and GNOME's and KDE's own servers (the user's table).

**Step 7, the Notebook and the exit's proof:** run 2026-12-05 (decision "M4b step 7: the Notebook and the exit's
proof"; `docs/evidence/m4b-exit.md`). The Notebook opens a page from `spar-notebook:page/<id>`, imports a `.md` file
offered to it in "Open with", registers itself on first start, and notifies a finished export with "Show in folder".
In Windows Sandbox, on the MSI per user and per machine, the MSIX and the bare executable run as a standard user (and
removed by its installed-apps entry), and in containers on the deb (Ubuntu 24.04, Debian 13), the rpm (Fedora 43) and
the Flatpak, a link and a file opened the app, running and not, and a click on the export's notification reached it;
the Flatpak's click also started the app after it had ended, as the toasts' did on Windows. The exit found that an
MSIX must send its toasts under its package's AppUserModelID. The bare executable's Linux desktop file got the app's
icon afterwards (decision "M4b: the bare executable's icon on Linux"). Still open: the toast's "Show in folder" with
the app running on Windows, and a real file manager on Linux; GNOME's and KDE's notifications and the Flatpak's
exports on a real desktop (the user's table).

#### M4c: platform floors

The oldest systems a Spar app runs on, checked on those systems rather than read from documentation: the WebView2
Runtime, Windows 10, WebKitGTK and GTK on the oldest distributions, and arm64 (decision "M4's decide-first questions",
items 3 and 8). A floor Spar states is one a test has run on; the rest is documented as untested.

Known:
- **The floors today, all provisional:**
  - Windows build 19045, Windows 10 22H2 (decision "The Windows floor stays build 19045; LTSC 2021 is not supported",
    to be confirmed on the user's Windows 10 Enterprise 22H2 VDI, build 19045.6216);
  - WebView2 Runtime 139.0.3405.78 (decision "M1b's remaining questions without a spike"), with no fallbacks: find in
    page (`ICoreWebView2_28`) is the newest interface Spar needs;
  - WebKitGTK 2.48, for the `JSC_useWasm` option's name (the APIs need 2.40);
  - GTK 4.10, for `GtkAlertDialog` (decision "Linux start-up: prerequisites, single instance, theme and the
    software-GPU default"), which excludes Debian 12 (GTK 4.8) and Ubuntu 22.04 (GTK 4.6) whatever their WebKitGTK;
  - the deb and rpm require `libgtk-4-1 (>= 4.10)` and `libwebkitgtk-6.0-4 (>= 2.48)` (and the rpm's equivalents);
  - Windows 11 for the MSIX (decision "MSIX needs Windows 11; Windows 10 gets the MSI or the bare executable").
- **Where these are checked today:** each host's start-up check refuses an older system with its exit code (7 for the
  OS, 4 for a runtime too old), tested with faked versions; `spar doctor` reports the same. Spar has run only on
  current systems: Windows 11 26100 (the user's machine, Windows Sandbox), Windows Server 2025 (CI), the current
  evergreen WebView2 Runtime, and Ubuntu 24.04, Debian 13, Fedora 43 and the GNOME 51 runtime with their current
  WebKitGTK (2.50 or later).
- **arm64:** `win-arm64` and `linux-arm64` are mapped by `SparPlatforms`, and the Windows tools come from the
  build machine's `x64` or `arm64` folder, but nothing has been built or run on arm64 (plan, "Open questions").
- **Facts read 2026-12-06:**
  - Microsoft's WebView2 download page offers the Fixed Version Runtime only for the latest builds of the two newest
    majors, so a 139 Fixed Version is no longer there; the Microsoft Update Catalog lists WebView2 Runtime 139 builds
    (for example 139.0.3405.125, x64, x86 and arm64), not confirmed as Fixed Version packages;
  - GitHub's `windows-11-arm` and `ubuntu-24.04-arm` runners are free and unlimited for public repositories, which
    `sotsera/spar` is.

**Decide first** (open; recommendations for the user):
1. **Where M4c is built.** Recommended: on `m4c`, branched from `main` after PR sotsera/spar#9 (M4b) was merged, with
   its own pull request. Not taken: anything stacked on an unmerged branch.
2. **A spike first: `spikes/floors`.** Recommended, measuring before deciding:
   - **WebView2 139:** whether a Microsoft-signed 139 build can still be had (the Update Catalog, its Authenticode
     signature checked), and whether WindowHost and the Notebook run on it in Windows Sandbox through
     `BrowserExecutableFolder` in a test build; if no 139 can be had, the oldest Fixed Version Microsoft still offers,
     and which of Spar's interfaces that one has;
   - **WebKitGTK 2.48 itself:** a container of Debian 13 pinned to `snapshot.debian.org` at a date whose packages are
     WebKitGTK 2.48 and GTK 4.18, running the Linux window and black-box tests; GTK 4.10 itself the same way if a
     distribution archive has it with a WebKitGTK at or above 2.48;
   - **The distributions today:** the GTK and WebKitGTK 6.0 versions of Debian 13, Ubuntu 24.04 and 26.04, Fedora's
     current releases, RHEL 10 (through AlmaLinux or Rocky Linux 10) and openSUSE Leap 16, and whether each installs
     the Notebook's deb or rpm and runs it;
   - **arm64:** a trial run on `windows-11-arm` and `ubuntu-24.04-arm`: the build, the unit tests, a NativeAOT
     publication and one window test, with their times.

   Not taken: setting the floors from release notes and package pages alone.
3. **What "supported" means.** Recommended: a system is supported when a test ran Spar's black-box tests on it at
   M4c's exit and a lane keeps doing so (item 6); one Spar only expects to work is listed as untested, never as
   supported. A user-facing page, `docs/guide/platforms.md`, lists both, with the floors and the exit codes an older
   system gets, and `spar doctor` points to it. Not taken: listing what the documentation of WebView2 and WebKitGTK
   implies.
4. **The WebView2 floor.** Recommended: keep 139 if the spike runs Spar on a Microsoft-signed 139; otherwise raise the
   floor to the oldest Fixed Version Runtime that can be tested, since every interface Spar uses is older than that and
   the Evergreen Runtime updates itself on every supported Windows. Not taken: a floor below 139 with fallbacks for
   find in page (more code for machines whose Runtime updates are blocked by policy, and no consumer has asked).
5. **The Linux floors and distributions.** Recommended: WebKitGTK 2.48 and GTK 4.10 stay the floors the start-up check
   enforces; the supported distributions are the ones the spike runs the Notebook on among Debian 13, Ubuntu 24.04
   and 26.04, Fedora's current releases and RHEL 10, plus the Flatpak on the GNOME runtime Spar's package names; older
   ones (Debian 12, Ubuntu 22.04) are refused by GTK's version and documented as such. Not taken: lowering the GTK floor
   to 4.6 (a fallback for `GtkAlertDialog` and the window state, for distributions whose WebKitGTK 6.0 is backported).
6. **Keeping the floors tested.** Recommended: two lanes added to CI, both on every pull request:
   - Linux: the pinned WebKitGTK 2.48 container from the spike, running the window and black-box tests;
   - Windows: the window and black-box tests against the floor's WebView2 Runtime, kept in the Actions cache and
     loaded through `BrowserExecutableFolder` in the test build (the override stays refused in Production builds,
     level 2 of plan section 3c).

   Windows 10 has no hosted runner, so it is checked once at the exit on the user's VDI and again before each release
   (the user's table). Not taken: checking the floors once, at the exit only.
7. **Windows 10 22H2 on the user's VDI.** Recommended: the NativeAOT test executables (`Spar.WindowTests`,
   `Notebook.EndToEndTests`) and the Notebook's MSI and bare executable, copied as one folder, run by the user on the
   VDI (it is the user's machine: the user's table, with the steps written out). It covers the start-up checks, the
   window, the theme, the tray after a move (decision "The packaging spike's other proposals", item 2), toasts and
   their clicks, the registration, and the MSI per user. If the VDI's policy refuses unsigned executables, they are
   signed with the user's certificate first. Not taken: a Windows 10 virtual machine on this machine (the user chose
   the VDI, decision "The Windows floor stays build 19045; LTSC 2021 is not supported"); Windows 10 left untested.
8. **arm64.** Recommended: qualified, as decided (decision "M4's decide-first questions", item 8): the CI's `tests`,
   `aot` and Windows window lanes run on `windows-11-arm` too, and the Linux image is built for `arm64` with its unit,
   window and black-box tests on `ubuntu-24.04-arm`; the packages gain their arm64 forms (`win-arm64` MSIX and MSI,
   `arm64` deb, `aarch64` rpm, the Flatpak's `aarch64`), each built and installed once in the exit's lanes. Windows
   Sandbox runs only on the user's x64 machine, so the Sandbox lane stays x64. Not taken: arm64 documented as
   untested (the runners are free for this repository).
9. **One slice, in steps, with one exit.** Recommended, in this order: 1 the spike; 2 `docs/guide/platforms.md` and the
   floors the spike settles (items 3 to 5), in the start-up checks, the packages' dependencies and `spar doctor`; 3 the
   floor lanes (item 6); 4 arm64 in CI and the packages (item 8); 5 the exit's proof. Each step lands with its tests.
10. **The exit's proof.** Recommended: CI green on every lane, the floor lanes and arm64 included; the Notebook's
    packages installed and their black-box tests run on each supported distribution's container and on Windows 11
    arm64; the floor's WebView2 Runtime and WebKitGTK running the window and black-box tests; and the user's run on
    the Windows 10 VDI. A system Spar cannot reach (Windows 10 arm64, Linux on real arm64 hardware with a GPU) is listed
    as untested.

## Verification

Each milestone's exit lists observed results only. Each result has an evidence file in `docs/evidence/` giving the environment (SDK, Runtime, OS, hardware), the commands, the numbers, and what wasn't verified. Earlier results don't verify later changes.
