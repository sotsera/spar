# M3f: system and diagnostics

The slice's evidence, step by step (plan, M3f; decisions "M3f's decide-first questions" and "M3f: the system-services
spike's proposals"). The spike's own record is `spikes/system-services/RESULTS.md`.

## Log rotation, crash records, `IAppHealth` and `diagnostics.collect()` (step 1)

Built: the log file's rotation during the run (`src/Spar/Logging/LogFile.cs`, `LoggingOptions.Rotation`); crash
records, the run mark and `IAppHealth` (`src/Spar/Health/`), installed by both desktop hosts; `spar.Folders(f =>
f.Crashes(…))` and `SparFolders.Crashes`; Spar's own zip writer; the host command `spar.collectDiagnostics` and the
SDK's `diagnostics.collect()` (`src/Spar.Client/src/diagnostics.ts`), with its page-test fake. WindowHost ends itself on
request (`--crash-on-request`, then a `crash-request` file) for the black-box crash test. `docs/app-model.md` 3.13
describes it; `IAppHealth` left the planned stand-ins.

Choices made while building (for the M3f record):
- **The run mark stays after a clean exit,** saying `"ended": true`, instead of being removed: the next start needs the
  previous run's id and start to tell which records are new (`LastCrash`). An unended mark with no record of that run
  becomes the "ended unexpectedly" record, timed at the run's log's last write when that is after its start.
- **`LastCrash`** is the newest record of the previous run (by its run id) or one written by another process of the app
  since that run started (a relaunch); with no mark at all (a test run), the newest record.
- **A session end marks the run ended** (Windows may end the process once `WM_ENDSESSION` returns; Linux after its
  signal), so a logoff is not taken for a crash. "Exit now" from the shutdown prompt and a killed process leave the mark
  unended: the next start records them as ended unexpectedly.
- **Every process installs the crash handler,** a relaunch included; only the lock's holder writes the mark and rotates.
  The test host installs neither: the handler belongs to the process, which the tests share.
- **Rotation is checked before each batch** against the file's size on the disk, so other processes' lines count. A file
  that cannot be renamed (another program holds it without sharing deletion) is appended to and tried again after
  another tenth of the size. **Two files at least** (`Rotation(files: 2…100, megabytes: 1…1024)`): with one, rotating
  would be deleting the file under the other processes, which Windows keeps until they close it.
- **The loopback host** (Development only) passes the rotation but does not rotate: it holds no single-instance lock.
- **The zip** names its entries `logs/app.log`, `logs/app.N.log`, `crashes/…` (the run mark included), `logging.json`
  and `about.json` (app id, versions, OS, runtime, architecture, engine, time, and the bytes of the data, logs, crashes,
  cache and profile folders). Only those files are opened, so nothing else of the app's folders can reach it.
- **The page's errors** for `diagnostics.collect()` are the save dialog's and the write's that can happen, and
  `notAllowed` without a user's action: `DiagnosticsError` in the SDK (its `accessDenied` has a `path` from the dialog,
  none from the write). The dialog's title is optional; its filter is "Zip archive" (`*.zip`).
- **The engine's version** comes from the Runtime check on Windows (`WebView2 Runtime …`) and from WebKitGTK's version
  functions on Linux (`WebKitGTK …`).

Checked:
- **Unit tests** (`tests/Spar.Tests/Health/`, 19): rotation (a file not allowed to rotate grows; an allowed one rotates
  during the run and keeps its count, the newest lines first; a file over the size at start rotates with the first
  batch; another writer's line after the rotation is kept; the option's bounds), six runs in a row; crash records (a
  first start, an unended mark recorded as ended unexpectedly and not again after a clean end, a recorded exception not
  recorded twice, the thread and versions, the 10 kept, a test run's `Load`, the handler's record then log line, the
  JSON fields, the crashes folder's default and override); the zip (read back by `ZipArchive`: names, UTF-8, contents,
  CRC-32, compression, the time; the entries and nothing else, with the log open for appending; `CollectAsync` into a
  writable grant and refused by a read-only one; the page command refused without a user's action, then saved through
  the save dialog; the suggested name). The whole of `Spar.Tests` on Windows: 1,139 passed, 17 skipped; on Linux (WSL,
  the solution without window and black-box tests): 1,695 passed, 72 skipped.
- **SDK tests** (`test/diagnostics.test.ts`, 4): the request with the user's action read at the call and the title, the
  saved file, `notAllowed`, a dialog's and a write's `accessDenied`, the page-test fake. The whole SDK: 509 tests, the
  type check with TypeScript 6 and 7.
- **Black box on the real hosts** (`CrashRecordWindowTests`, WindowHost's Production executable): an exception on a
  thread of its own writes its record (exception, thread, details) and log line; a FailFast writes nothing and the next
  start records it as ended unexpectedly; a clean exit marks the run ended. Linux in WSL: passed, with the black-box
  fixture's and the session end's tests 26 of 27 (`An_invoke_as_the_first_action_after_the_launch_lands` once: the
  button had no AT-SPI Action interface yet; it passed alone twice). Windows in Windows
  Sandbox's user-session lane, published with NativeAOT: passed, the first run's exit `0xC0000409`; the Sandbox suite
  45 of 45. On Windows outside the Sandbox, the start-up, single-instance, session-end and black-box tests: 38 of 38.
- **`docs/app-model.md`** through stand-ins and real Spar, with `IAppHealth` out of the planned stand-ins.
- **Build tests** (a clean copy, the NativeAOT harness): 8 of 8.

Not checked: the zip's cost to an executable against the harness budget (the spike measured about 95 KB for
`DeflateStream`); a crash on the UI thread inside a native callback on the real hosts (the spike's console executable
showed it recorded); rotation with two real processes of the app; a session end's mark on a real logoff.

## Power and session events, `KeepAwake` and network status (step 2)

Built: `src/Spar/Machine/`, the public `SystemEvent`, `ISystemEvents`, `IPower`, `NetworkStatus` and `INetworkStatus`
with their shared parts (`SystemEventHub`, `PageSystemEvents`, `SparPower`, `SparNetworkStatus`); on Windows
`src/Spar.Windows/SystemServices/` (`SystemEventWindow`, `WindowsPower`, `WindowsNetwork`, with
`Interop/SystemNotifications.cs`), on Linux `src/Spar.Linux/SystemServices/` (`LogindEvents`, `LinuxPower`,
`LinuxNetwork`, `DBus`, with `Interop/GSystem.cs`); the page's event `system` through both bridges and the loopback host
(`LoopbackHost.SystemEvents.cs`); `SessionEnding` from the session-end close on both hosts; the SDK's `system.on`
(`src/Spar.Client/src/system.ts`) and the page-test fake's `spar.systemEvent(name)`; the test host's `app.SystemEvents`,
`app.Power` and `app.Network` (`src/Spar.Testing/Fakes/SparTestMachine.cs`). WindowHost's page lists the events it
hears and has a "Keep awake" button (`host.keepAwake`, `IPower` for a second). The black-box fixture can post a window
message to one of the app's top-level windows by its title, hidden ones included (internal, `PostMessageAsync`).
`docs/app-model.md` 3.11 and 3.12 describe it; their C# stand-ins left `Planned`.

Choices made while building (for the M3f record):
- **The hub hands on and returns.** Each watcher has a channel of 64 that drops the oldest; a page's bridge posts the
  event to its UI thread and sends it to its current document (a page between documents misses it, as with Hot
  Reload's event). `Raise` never waits for a handler; on Linux the sleep's delay inhibitor is closed right after.
- **`SessionEnding` once per app, at the top of the session-end close** (`SessionEndAsync`, which both the OS's session
  end and a close with `CloseReason.SessionEnd` run), before any guard; its deadline is the start of the close plus its
  4 s. A second one is dropped by the hub.
- **Windows: one more hidden top-level window,** "Spar system events" (`WS_EX_TOOLWINDOW`, never shown), made by the
  host on the UI thread at start and destroyed before the loop ends; the tray keeps its own. One `Resumed` per wake:
  the first of `PBT_APMRESUMEAUTOMATIC` and `PBT_APMRESUMESUSPEND` after a `PBT_APMSUSPEND`. Disconnect and reconnect
  are not events. `RegisterPowerSettingNotification` is not used: no event needs the display's state.
- **Linux: logind is reached off the main loop** (its calls wait for their answers), its signals then come on the loop.
  The session is `GetSessionByPID`, then `XDG_SESSION_ID`; without a system bus, logind or a session, the host logs
  why and raises nothing of that kind.
- **`KeepAwake` on Linux: the desktop portal first** (`Inhibit` with flag 4, suspend, and the reason; released by
  closing its request), **then logind's `idle` inhibitor in block mode** where no portal takes it (none on the bus, or
  one without an Inhibit backend, as WSL's `xdg-desktop-portal` with no desktop). Whether GNOME and KDE honour the
  portal's flag for their idle suspend stays a check that needs the user at the PC. The hold is taken on the thread
  pool, so `KeepAwake` never waits; a dispose before it is taken releases it once it is.
- **The reason** is required and at most 256 characters (the system's tools show it on one line).
- **Network: available unless the level is none or hidden** on Windows (unknown and a captive portal's constrained
  internet count as available: available is not reachable); metered when the cost is fixed or variable. Each change is
  logged once. Before a monitor reports, and in a host without one, available and not metered.
- **The test host reaches none of the machine:** `app.SystemEvents.Raise` feeds the real hub (watchers and pages),
  `app.Power` records holds (`Holds`, `Taken`), `app.Network.Set` feeds the real status, so the one-second wait is the
  real one (a fake `TimeProvider` controls it).

Checked:
- **Unit tests** (`tests/Spar.Tests/Machine/SystemServicesTests.cs`, 8): watchers and page listeners in order, the
  session end once with its deadline, a watcher 70 events behind keeping the newest 64, the page's names, the reason's
  checks, a flap within the wait yielding one change, the same status yielding none, a cancelled watch.
- **SDK tests** (`test/system.test.ts`, 4): each event to its own handlers, a removed one no more, a throwing handler
  leaving the others, an unreadable event ignored with a warning, the argument checks, the page-test fake. The whole
  SDK: 513 tests, the type check with TypeScript 6 and 7.
- **Window tests on both hosts** (`tests/Spar.WindowTests/SystemServices/SystemServicesWindowTests.cs`, 4): raised
  events on the page in order and at a watcher; `SessionEnding` before the window closes, its deadline within the 4 s;
  `KeepAwake` recorded by the fake and released; the network's status set by the test and seen by a watcher. Windows:
  4 of 4; Linux in WSL: 4 of 4.
- **Black box on the real sources** (`SystemServicesBlackBoxTests`, WindowHost's Production executable): on Windows,
  lock, unlock, suspend and both resumes posted to the hidden window reach the page and the log once each (one
  `Resumed`), keeping awake logs its power request on and off, and the connectivity hint is logged at start; on Linux,
  against a fake logind and a fake portal on private buses, sleep, wake, lock and unlock reach the page and the log, the
  delay inhibitor is let go on sleep and taken again on wake, and keeping awake takes logind's idle inhibitor while the
  portal has no Inhibit, then the portal's with flag 4 and the reason, each released.
- **The Linux network monitor** (`NetworkMonitorBlackBoxTests`, under `eng/linux-ci/network-switch.sh`, now the WSL
  runner's `windownet` step): the app logs "not available" and "available" as the namespace's route goes and comes
  back; with the page's online and offline test, 2 of 2.
- **`docs/app-model.md`** through stand-ins and real Spar, with the system events and network stand-ins out of `Planned`.
- **Windows Sandbox** (SYSTEM lane, `Sandbox/SystemServicesSandboxTests.cs`): `powercfg /requests` listed the hold's
  reason while it was held and not after the dispose; the offline guest's connectivity hint read level 1 (none), cost
  0, so not available. The whole Sandbox suite: 49 of 49.
- **Whole suites:** `Spar.Tests` on Windows 1,148 passed, 17 skipped; on Linux (WSL) 1,703 passed, 74 skipped. The
  window tests on Windows: 184 passed, 126 skipped, 2 failed in the full run (a modal's input and a find step, while
  WSL ran beside it; both classes 6 of 6 alone, twice); in WSL: 244 passed, 67 skipped, 1 failed (`PageApiTests`'
  covered button; the class alone 10 passed, 1 skipped). The build tests: 8 of 8. `eng/check-size.cs`: no errors or warnings.
- **Found and fixed while checking:** the System section first went in the middle of WindowHost's page and pushed the
  Timing section below the window, where WebKitGTK's accessibility tree marks elements not showing: three of the black
  box's own tests failed in WSL every time. It is now at the page's end, and the system-services black box waits for
  its lines in the tree rather than on screen.

Not checked: real sleep and wake, and Modern Standby (rows in "Checks that need the user at the PC"); a real lock and
unlock through the new window (the spike saw `WTS_SESSION_LOCK` in the Sandbox; the test posts the messages); the
Linux portal and logind against a real desktop (which one GNOME and KDE honour is in the same table); a metered
connection on either OS; losing the network on a real Windows machine (the Sandbox guest starts offline and cannot
switch).

## Taskbar progress and badges (step 3)

Built: `ITaskbar` and `TaskbarProgress` (`src/Spar/AppWindows/ITaskbar.cs`), `IAppWindow.Taskbar`, the per-window state
and the scoped service (`WindowTaskbar.cs`), the page's commands and start event (`TaskbarCommands.cs`); on Windows
`TaskbarButton`, `BadgeIcon` and `AppWindow.Taskbar.cs` (`src/Spar.Windows/SystemServices/`) with
`Interop/TaskbarList.cs`; on Linux `LauncherEntry` and `AppWindow.Taskbar.cs` (`src/Spar.Linux/SystemServices/`); the
SDK's `taskbar` (`src/Spar.Client/src/taskbar.ts`) and the page-test fake's part (`testingTaskbar.ts`:
`spar.taskbarCalls()`, `spar.taskbarAvailable(…)`); the test host's `app.Taskbar` (`SparTestTaskbar`). WindowHost's page
has "Show progress" (the page's `taskbar`) and "Pause on the taskbar" (`ITaskbar` in a command). `docs/app-model.md`
3.10 describes it; its C# stand-in left `Planned`.

Choices made while building (for the M3f record):
- **The app's own badge** is `ITaskbar.SetBadge(png, description)`, a PNG of at most 1 MiB drawn at the overlay's size;
  Linux launchers show counts only, so there it clears the badge.
- **The state is kept per window** on the handle the app's code holds, so a call before the window exists, or before
  its button does, shows once it can; it goes to the window only when it changes. A command's `ITaskbar` is the calling
  window's, else the main window's; with no window under the test host, the fake's "main".
- **Windows:** available for a window with a taskbar button: not a modal (owned by its opener) and not a test window.
  The first `TaskbarButtonCreated` applies only a state set before it; every later one applies the state again. The
  drawn badge: a disc in the accent colour Windows stores for the taskbar (`HKCU\Software\Microsoft\Windows\DWM`,
  `AccentColor`), else the highlight colour, its edge sampled 4 × 4; the count in bold Segoe UI, greyscale-smoothed,
  as large as fits 86 % of the width, white or black by the disc's luminance; "9+" above 9 at 16 px, "99+" above 99
  larger. Spar draws it itself: the spike's System.Drawing is not for NativeAOT.
- **Linux:** one launcher entry per app, sent only when `applications/<app id>.desktop` is installed (checked at
  start), the newest change of any window; paused shows its value, failed its value with `urgent`, indeterminate no
  bar. The state is read under the entry's lock, so of two changes made side by side the newest is sent last (found by
  the black-box test, where the page's two calls ran in parallel).
- **The page's calls answer nothing** (decoration): a refused one is dropped without an error, and a page in a browser
  changes nothing. `taskbar.isAvailable` is false until the host's start event says otherwise.

Checked:
- **Unit tests** (`tests/Spar.Tests/AppWindows/TaskbarTests.cs`, 14 on Windows): the state's changes, clamping and
  checks; a state kept before the window is made; the service on the calling window and with none on the fake; the
  page's commands and refusals; the badge's text at each size; the drawn badge's pixels at 16, 24 and 32 px (corners
  clear, centre opaque, text in another colour); on Linux the desktop file's lookup. `ITaskbarList3` sits in its header
  slots (the slot-order test, now with it). The whole `Spar.Tests` on Windows: 1,161 passed, 18 skipped.
- **SDK tests** (`test/taskbar.test.ts`, 4): availability from the start event, the commands sent and their refusals
  dropped silently, arguments out of range refused on the page, the fake. The whole SDK: 517 tests, the type check with
  TypeScript 6 and 7.
- **Window tests on both hosts** (`SystemServices/TaskbarWindowTests.cs`, 3): the page's calls on its own window and
  available; a command's `ITaskbar` on the calling window and `IAppWindow.Taskbar`; unavailable when the test says.
  Windows: the whole window suite 189 passed, 128 skipped; Linux in WSL: 248 passed, 68 skipped, 1 failed (the
  launcher test's first version, fixed as above; then 5 of 5 with the system services' black box).
- **Linux black box** (`SystemServicesBlackBoxTests`): with a desktop file in `XDG_DATA_DIRS`, the fake session bus
  heard `Update` for `application://com.example.tests.WindowHost.desktop` with 40 % and a count of 3, then paused at
  60 % with 4.
- **Windows Sandbox** (`Sandbox/TaskbarRealTests.cs`, user session): WindowHost's button showed 40 % and a badge of 3
  with no failed call, the page heard it is available, and after Explorer restarted (3.3 s) the window set both again.
  The Sandbox suite: 50 of 50.
- **Build tests:** 8 of 8. **`docs/app-model.md`:** 11 of 11. **`eng/check-size.cs`:** clean, after the taskbar's
  part of the page-test fake moved to `testingTaskbar.ts` (`testing.ts` had reached 818 lines).

Seen and not from this step: `WireShapes.Tests.GrantsClientTests` failed once in three runs on Windows and once in two
in WSL, a different test each time, with "The grant is not a file grant of this window" from `SparGrants`' thread-static
table; no M3f step touches that path.

Not checked: the badge on a taskbar at 125, 150 and 200 % (a row in "Checks that need the user at the PC"); a real dock
showing the launcher entry (same table); the app's own PNG badge on a real taskbar; Windows 10.

## Resource usage (step 4)

Built: `IResourceUsage`, `MemoryUsage`, `ProcessMemory` with its kind constants and `DiskUsage`
(`src/Spar/Machine/IResourceUsage.cs`); `SparResourceUsage` (the reads, the watch and the folder walk) and the memory
sources (`MemorySources.cs`: the app process's private memory, `IMemorySource`, `IEngineProcesses`); on Windows
`WebViewProcesses` (`src/Spar.Windows/SystemServices/`), fed by each window's view (`BrowserView.Processes.cs`) through
`ProcessInfosChanged`, now declared in `ICoreWebView2Environment10`'s slots 16 and 17; on Linux `WebKitProcesses`
(`src/Spar.Linux/SystemServices/`); the test host's `app.ResourceUsage` (`SparTestResourceUsage`). No SDK part: the page
sees it only through the app's own contract. WindowHost's page has "Show resources": its `memory` subscription
(`LatestOnly`) and `disk` command, both also written to the app's log. `docs/app-model.md` 3.9 describes it; its C#
stand-in left `Planned`, which now lists none.

Choices made while building (for the M3f record):
- **Kinds are strings with constants** on `ProcessMemory` (`browser`, `renderer`, `gpu`, `network`, `utility`,
  `other`), as the decided shape has `string Kind`: WebView2's kinds on Windows (its sandbox helper and plug-in kinds are
  `other`); on Linux WebKit's web process is `renderer`, its network and GPU processes `network` and `gpu`, and the
  sandbox's `bwrap` and `xdg-dbus-proxy` `other`.
- **What a watch yields:** the first sample, then a sample whose app or engine part moved by more than 1 % or 1 MiB,
  whichever is larger, since the last one yielded, or whose engine processes differ in number or kind. A sample is read
  only while the watch's reader waits for the next value (a pull, so a slow reader costs nothing); missed ticks are not
  made up.
- **An interval under 250 ms throws** `ArgumentOutOfRangeException` at the call rather than being raised to the floor:
  a contract that passes the page's interval gets a clear failure. `IResourceUsage.MinimumInterval` names the floor.
- **Every read starts on the thread pool** (`ForceYielding`), so a call from a window's thread never samples on it.
- **Windows:** every window's view lists the browser's processes on its UI thread, at start and on each
  `ProcessInfosChanged`, and publishes the list without a lock; the lists are merged by process id, since every window's
  environment is on the app's one profile and lists the same browser. A sample keeps one
  `PROCESS_QUERY_LIMITED_INFORMATION` handle per process between samples, opens one for a new id, closes those no list
  has, and reopens one whose id comes back with another kind. A test window publishes nothing. The crashpad handler is
  not counted (not in WebView2's list).
- **Linux:** the engine is the app's children in `/proc` whose `comm` is WebKit's, `bwrap` or `xdg-dbus-proxy`, with
  every process under those; a process the app starts itself is not counted. The tree is read from every
  `/proc/<id>/stat` (no dependence on the kernel's `children` files), found again every 5 s or at the next sample after
  a kept `statm` read failed; `statm` handles are kept open and read from offset 0.
- **Disk** walks the profile the browser reported (`BrowserProfile.InUse`, else the one asked for; 0 when the browser
  keeps its data in memory), the data folder and the cache folder, with a `FileSystemEnumerator` that skips no attribute,
  does not follow links, and skips a file or folder that disappears during the walk. A refused folder is
  `AccessDenied`, any other I/O failure `Failed(Reason)`. Logs and crash records are not counted, as decided.
- **Under the test host** memory is the test's (`app.ResourceUsage.Set(appBytes, engine…)`, 0 until then), and disk the
  real size of the test's folders.

Checked:
- **Unit tests** (`tests/Spar.Tests/Machine/ResourceUsageTests.cs`, 9): the real app process read on each OS (over
  1 MiB, the whole total without an engine); the threshold at 1 % and at 1 MiB, and a process more or of another kind;
  a watch yields its first sample, skips a small move and yields the renderer that starts; the interval's floor at the
  call; disk over the profile in use, data and cache with a hidden file, and no profile in memory; on Windows a
  published list read through a kept handle and closed once withdrawn, and the kind names; on Linux the engine's
  subtree without the app's own child, and a copy of `sleep` named `WebKitNetworkProcess` found as `network` and dropped
  once it ended. `ICoreWebView2Environment10`'s slots 16 and 17 match the header (the slot-order test). The whole
  `Spar.Tests` on Windows: 1,169 passed, 19 skipped; the Linux lane in WSL (every project but the window and black-box
  tests): 1,721 passed, 80 skipped.
- **Black box on both hosts** (`SystemServicesBlackBoxTests.Resource_usage_counts_the_engines_processes_and_the_profile`,
  WindowHost's Production executable): the page's subscription and command answered, and the log read back:
  - Windows: engine browser, gpu, renderer, utility; total 96 MB, engine 87 MB, app 8 MB; profile 4,317 kB, data 0,
    cache 0.
  - Linux (WSL, Xvfb, software rendering): engine network, other, renderer; total 73 MB, engine 33 MB, app 40 MB (the
    spike's small page: 70.7 MB); profile 0 kB, data 0, cache 12 kB.

  Its first version read the page's line through its accessible name, which held no such text on Linux (AT-SPI); the
  test now reads the values from the app's log.
- **Window suite on Windows:** 190 passed, 128 skipped. **Linux in WSL:** 248 passed, 68 skipped, 2 failed on time
  while the Windows build tests ran beside it (a session end in 3.1 s against 2 s; a black-box page that was not shown
  within 10 s); both passed when run again alone (`SessionEndHostTests` 6 passed, 1 skipped; the black-box press 1 of 1).
- **Build tests:** 8 of 8. **`docs/app-model.md`:** 11 of 11. **`eng/check-size.cs`:** clean.

Not checked: Task Manager's grouped total for a running app, and GNOME's and KDE's system monitors (rows in "Checks that
need the user at the PC", from the spike); several windows with renderers of their own; Linux with a GPU process; a
cold file-system cache; Windows 10, where `PROCESS_MEMORY_COUNTERS_EX2` may be missing. Windows Sandbox was not run for
this step: nothing in it needs a desktop or real input.

## Printing and print to PDF (step 5)

Built: `IPrinting`, `PrintError` (with `WriteFailed(FileAccessError)`), `Paper`, `PdfMargins` and `PdfOptions`
(`src/Spar/Printing/IPrinting.cs`); `PrintService`, `INativePrinter`, `IPrintRecorder`, `WindowPrinting` and the scoped
`SparPrinting` (`PrintService.cs`); `IAppWindow.Printing`; the page's commands `printPage` and `printToPdf`
(`src/Spar/Files/FileCommands.Printing.cs`); the bridge message `print` (C# codec, the SDK's list and the shared
vectors). Windows: `PrintDialog` (hand-declared `PrintDlgEx`, `EnumPrinters`), `WebView2.Print.cs`
(`ICoreWebView2PrintSettings2`, the two completions; `CreatePrintSettings`, `Print` and `PrintToPdf` declared in their
slots), `src/Spar.Windows/Printing/` (the dialog on its own STA thread, the view's print and PDF, the window's
`INativePrinter`), and `window.print` replaced by the injected script. Linux: `Interop/GtkPrint.cs`, `Portals` (the
portal check, now shared with the file dialogs), `src/Spar.Linux/Printing/` (the dialog, the print operation, "Print to
File", the view's `print` signal taken). The SDK's `print` (`src/Spar.Client/src/print.ts`) and the page-test fake's
part (`testingFiles.ts`); the test host's `app.Printing` (`SparTestPrinting`). WindowHost's System section has
"Print the page", "Window print", "Save as PDF" and "Save a PDF into a folder" (C#'s `IPrinting`). `docs/app-model.md`
3.8 describes it; its page block now builds against the real SDK (`tsconfig.real.json` leaves nothing out).

Choices made while building (for the M3f record):
- **`PdfMargins`** (`Default`, `None`) in C#, `margins` (`"default"`, `"none"`) on the page, as decision item 4 named
  margins and the spike measured them; `PdfOptions.Margins` joined the stand-in too.
- **A PDF is made in the cache folder** (`cache/print/<random>.pdf`), then copied through the target grant's safe write
  and deleted: the engines write to a path, and the grant's write keeps its checks and its temporary-file-then-replace.
- **One dialog per window:** a print dialog takes the window's dialog slot with the file dialogs; a second is
  `unavailable` ("another dialog of this window is open").
- **`window.print()`** is the bridge message `print` (Windows' injected script replaces `window.print`; Linux takes the
  view's `print` signal), run as `print.show()` with its outcome in the log only, since the page's call has returned.
- **The test host answers every print dialog** (`app.Printing.DialogAnswer`, printed by default; `app.Printing.Dialogs`
  lists them) and writes a stand-in PDF only for a window without an engine; a window test's real window writes real
  PDFs.
- **Windows:** with no printer at all (`EnumPrinters`, local and connections), `noPrinter` without a dialog: the first
  Sandbox run showed `PrintDlgEx` opening empty under Windows' "install a printer now?" box, which only Yes or No
  closes. `PrintDlgEx` is declared by hand (CsWin32 refuses it for AnyCPU: its packing is per architecture), 64-bit
  layout, 136 bytes, tested. The dialog's printer, copies, collation, orientation, duplex and page ranges go into the
  print settings; `PRINTER_UNAVAILABLE` is `unavailable`, any other status `failed`. The PDF: A4 8.27 × 11.69 in or
  Letter 8.5 × 11 in, no header or footer, zero margins for `None`.
- **Linux:** the print portal is checked first (`org.freedesktop.portal.Print`, as the file dialogs check theirs), so
  a desktop without one hears why at once; then `GtkPrintDialog`'s setup and a `WebKitPrintOperation` with its
  settings. The PDF through "Print to File" with `output-uri`; the view's print backgrounds setting is set for the PDF
  and put back when it finished.
- **WindowHost's System section** is laid out in two columns, so the Sandbox menu test's targets stay in view at the
  page's end; that test and the menu status lines it reads now wait for the text in the tree, not on screen.

Checked:
- **Unit tests** (`tests/Spar.Tests/Printing/PrintingTests.cs`, 7): the page's print and each error; no printer is
  `unavailable`; the PDF through the save dialog into the chosen file with the page's options, the cache's file gone;
  a dismissed dialog prints nothing and a wrong option is refused; the `print` message shows the dialog; C# into a
  writable folder grant, a read-only one refused and a failed print writing nothing; the dialog's layout and its choice's
  conversions. The slot-order test with the new slots; the shared vectors with `print`. The whole `Spar.Tests` on
  Windows: 1,178 passed, 19 skipped.
- **SDK tests** (`test/print.test.ts`, 4; `test/pageScript.test.ts`, 2 more): the commands and their errors, the options
  sent field by field, the fake; the injected script's `window.print`. The whole SDK: 525 tests; the type check with
  TypeScript 6 and 7.
- **Window tests on both hosts** (`SystemServices/PrintWindowTests.cs`, 3): the page's print and `window.print()`
  reach the test's dialog; real PDFs:
  - Windows: A4 108,805 bytes, MediaBox 594.96 × 841.92; Letter landscape 110,966 bytes, 792 × 612.
  - Linux (WSL, Xvfb): A4 1,552,556 bytes, 595 × 842; Letter landscape 1,553,855 bytes, 792 × 612 (the fonts embedded
    whole, as the spike found).
- **Linux black box** (`SystemServicesBlackBoxTests`, WindowHost's Production executable, no print portal in WSL):
  `print.show()` and `window.print()` are `unavailable` with the reason, no dialog, both in the log.
- **Windows Sandbox** (`Sandbox/PrintRealTests.cs`, user session, no printer in the guest): the first run showed the
  dialog open, owned by the window, under Windows' "install a printer now?" box that Escape cannot close (hence the
  printer check); after it, `print.show()` answered `noPrinter` in 317–375 ms and `window.print()` too, with no dialog.
  The menu test failed in those runs on targets the taller page had scrolled away, fixed as above. The Sandbox suite:
  51 of 51.
- **Window suites:** Windows 191 passed, 130 skipped, 2 failed on time in the full run (a hung app's process still
  running at its check; a find step not counted within 5 s), both passing 3 of 3 alone. Linux in WSL: 254 passed, 69
  skipped. **Linux lane** (every project but the window and black-box tests): 1,730 passed, 81 skipped.
- **Build tests:** 8 of 8. **`docs/app-model.md`:** 11 of 11, the printing page block against the real SDK.
  **`eng/check-size.cs`:** clean.

Not checked: a real printer on either OS and the Linux print dialog accepted (rows in "Checks that need the user at the
PC"); Windows' print dialog with a printer chosen; a PDF of a page longer than one sheet; Windows 10.

## The Notebook and the exit's proof (step 6)

Built: the Notebook prints its open page and saves it as a PDF ("Print…", Ctrl+P, and "Save as PDF…" in the page's menu;
`frontend/src/printing.ts`; print styles in `styles.css`, `App.tsx`, `PageView.tsx` and `Sidebar.tsx` leave only the
page's rendered preview on paper); exports every page into a folder with the export's progress on the taskbar
("Export all pages" in the sidebar; `TransferService.ExportAllAsync` with `ITaskbar`); and "Send diagnostics…" in its
settings window (`diagnostics.collect()`). A skill of the app-author plugin (`spar-app`, files) now quotes the export's
dialog-error helper as its own excerpt. Spar's budgets for this slice are in `BudgetTests.System.cs`. The plan's table of
checks that need the user already had this slice's rows; the printing row names the Notebook's printed page.

Checked:
- **The Notebook's command tests** (`TransferTests`, 15 in all): every page exported into the chosen folder, with the
  taskbar at 0 %, a step per page, 100 % and cleared.
- **The Notebook's page tests** (37): export all and a closed dialog, printing with and without a printer, the PDF
  named after the page.
- **The Notebook's window journeys** (`Window/SystemJourneyTests.cs`, 3): Ctrl+P reaches the test's print dialog and,
  without a printer, the notice; a real PDF through the menu's "Save as PDF…"; every page exported with the taskbar's
  four steps; "Send diagnostics…" in the settings saving a zip with `about.json`. Windows: 26 of 26 (47 with the
  browser journeys, one of which failed once on its reload right after a click and passed 3 of 3 alone). Linux in WSL:
  the new journeys 3 of 3 after the print journey opened the menu only once (its first version failed 2 of 4 runs on a
  click on "Page actions" that opened nothing); in three full runs, one other journey failed in each of two runs on such
  a click (the unexplained lost clicks recorded in `docs/evidence/m3d-windows.md`, seen on both trees then).
- **Windows Sandbox:** 52 of 52, with the Notebook's `PrintRealTests`: a real Ctrl+P in the Production executable
  reached its print action, and the guest, without a printer, showed the notice and no dialog.
- **Budgets** (recorded, Debug CoreCLR; rows in the plan's budgets table): a page saved as an A4 PDF through
  `print.toPdf()`, 124.6 ms median (108.7–197.6, 10 runs) on Windows and 180.9 ms (143.6–202.6) on Linux; one
  resource-usage sample, 0.2 µs (the app's own process) on Windows and 2.9 µs (with two WebKit processes) on Linux.
- **`docs/app-model.md` 3.8 to 3.13** build through real Spar with no stand-in left in `Planned`, the printing page
  block too (steps 4 and 5).
- **Spar's own suites on this tree:** Windows window tests 194 passed, 130 skipped; Linux 1,729 passed, 82 skipped in
  the lane (the skill's excerpt, fixed since, and the known `GrantsClientTests` failure); Linux window tests 254
  passed, 69 skipped, one black-box test failing on an element whose text interface was not there yet (passed alone).
  The tool's tests 149 of 149 after the skill's fix. **Build tests:** 8 of 8. **`eng/check-size.cs`:** clean.

Found, for the user (in the implementation record): `taskbar.SetProgress(0)` matches both overloads (CS0121), and
rounded, bordered buttons were not the same bytes in two captures.

Not checked: the Notebook's printed page on a real printer, and its PDF from the Linux print dialog (rows in "Checks that
need the user at the PC"); a taskbar showing the export's progress for real (the test host's fake took it; Windows
Sandbox's `TaskbarRealTests` shows WindowHost's).
