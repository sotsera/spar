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
