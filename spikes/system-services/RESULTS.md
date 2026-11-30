# Spike: printing, the taskbar, power and session events, the network and crashes

Run 2026-11-30 (decision "M3f's decide-first questions", item 1). Questions:
- Printing: can `print.show()` tell a printed page from a dismissed dialog on each engine? What does `window.print()` do,
  and can the host take it? Does a dialog hold the window's thread? Print to PDF with options: how fast, and right?
- The Windows taskbar: progress states and a drawn badge; what Explorer's restart does to them; Spar's test windows.
- Power and session events: what reaches a hidden top-level window and a message-only one; keeping the machine awake
  with a reason; logind's sleep, lock and inhibitors on Linux.
- The network: does .NET's `NetworkChange` see a lost network as the page and each OS's own monitor do?
- Crashes under NativeAOT: which failures can still be recorded, and what costs a zip of the logs.

## Windows (`Windows/`, `Driver.cs`, `Crash/`)

`dotnet run spikes/system-services/Driver.cs` publishes `Windows/` (WinForms and the WebView2 SDK's managed layer,
self-contained, CoreCLR Release) and `Crash/` (NativeAOT) and runs them in one fresh Windows Sandbox as Spar's runner
does (`wsb start`, the guest's WebView2 registration, `wsb connect`, each step with `wsb exec`), with networking on so the
guest's adapter can be switched off inside it, and printers not redirected from the host. The guest: Windows 11
Enterprise build 26100.10022, one screen at 100 % (96 DPI). Real input is `keybd_event`. Nothing ran on the host's
desktop. The one host step, `SystemProbe host-network`, only reads the interface list. Results: `results/windows-*`.

### Power and session events

| Measure | Result |
|---|---|
| Sleep states in the Sandbox (`powercfg /a`) | **none**: S1–S3, S0 low-power idle and hibernation all unavailable, so sleep and wake cannot be tested there |
| `RegisterSuspendResumeNotification`, `RegisterPowerSettingNotification` (`GUID_CONSOLE_DISPLAY_STATE`), `WTSRegisterSessionNotification` | all succeed for a hidden top-level window **and** for a message-only one |
| At registration | `PBT_POWERSETTINGCHANGE` with the display state (1, on), to both windows |
| `LockWorkStation` | `WTS_SESSION_LOCK` 0.6 s later (the time `wsb exec` took), to both windows |
| The client disconnected, then connected again | `WTS_REMOTE_DISCONNECT`, then `WTS_REMOTE_CONNECT` and `WTS_SESSION_UNLOCK` (the reconnection signed the session in again), to both |

A registered notification is sent to the window that registered, so a message-only window gets these; only broadcasts
(`TaskbarCreated`, the menus-tray spike) need a top-level window.

**Keeping awake:** `PowerCreateRequest` with a simple reason string and `PowerSetRequest(PowerRequestSystemRequired)`:
`powercfg /requests` (as SYSTEM) listed it under SYSTEM as `[PROCESS] \Device\HarddiskVolume2\spar\in\SystemProbe.exe`
with the reason "Copying tables (system spike)"; after `PowerClearRequest` the list was empty. A
`SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED)` from a thread that then ended was not listed at all
(not conclusive: a thread still alive was not tried).

### The taskbar

`ITaskbarList3` on a normal window after `TaskbarButtonCreated` (49.5 ms after the window's creation); every call returned
`S_OK`. `results/windows-taskbar-strip.png` shows the button at each step (3× zoom).

| Step | Seen |
|---|---|
| Normal 30 % and 70 %, indeterminate, paused 60 %, error 60 % | a blue bar at the value; a short moving segment; an amber bar; a red bar |
| A badge "3" drawn at 16 × 16 (`SM_CXSMICON` at 96 DPI) | a red disc with a white 3, readable, at the button's top right |
| A badge "99+" at 16 × 16 | drawn, but the text is too small to read |
| Overlay cleared, then progress cleared | both gone |
| Explorer killed and started again, with progress and a badge shown | `TaskbarButtonCreated` again 1.1 s later; **progress and badge lost** until set again, then both back |
| A tool window (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, as Spar's test windows) | no `TaskbarButtonCreated`; `SetProgressValue` on it returns `S_OK` and shows nothing |

The badges drawn at 20, 24 and 32 px (125, 150, 200 %) are in `results/windows-badges/`; only 100 % was on a taskbar.

### The network

The guest's one adapter disabled, then enabled, by `Disable-NetAdapter` as SYSTEM:

| | Off | On |
|---|---|---|
| `NotifyNetworkConnectivityHintChange` (level 3 internet → 1 none) | t = 16,564 ms | 36,104 ms (level 1), 36,656 ms (level 3) |
| `NetworkChange.NetworkAvailabilityChanged` | 16,569 ms, `false` | 36,111 ms, `true` |
| The page's `offline` / `online` (`navigator.onLine` with them) | 17,572 ms | 37,123 ms |

With one adapter, .NET and the hint agree, and the page follows about 1 s later. **The host shows the trap:** the
developer's machine has a Wi-Fi adapter (the only one with a gateway) and three more up without one (two Hyper-V
virtual adapters and a VPN's TAP adapter). `NetworkInterface.GetIsNetworkAvailable` counts any interface that is up
and not a loopback or tunnel, so it would stay true with the Wi-Fi gone; the connectivity hint reported level 3
(internet) and cost 1 (unrestricted).

### Printing

Runs 2 and 3 (`results/windows-print-run2.json`, `-run3.json`, and the `noprinter` files). **The Sandbox has no
printer:** the spooler runs, but its printer list is empty, PowerShell's `Get-Printer` never returned (runs 1 and 2),
and adding "Microsoft Print To PDF" on a file port with `printui /if` (run 3) added nothing. Printers redirected from
the host would print on the developer's own devices, so they stayed off. What could be measured:

| Measure | Result |
|---|---|
| The page's `window.print()` | the browser's print preview inside the view (no new window); the page's script **waits in `window.print()`** until Escape closes it (3.1 s); `beforeprint` at the call, `afterprint` at the close |
| `ShowPrintUI(Browser)` | returns at once (0.8 ms); the same preview; `afterprint` when it closes; **nothing reaches the host** |
| `ShowPrintUI(System)` | returns at once (0.2 ms); a window of the browser process (`msedgewebview2`, `Chrome_WidgetWin_1`) appears; `afterprint` fires 1.6 ms after `beforeprint`, long before the dialog closes; **nothing reaches the host** |
| `PrintAsync` with a printer that does not exist, and with the default (none) | `PrinterUnavailable` in 2–9 ms |
| Spar's own dialog (`PrintDlgEx` on an STA thread of its own, owned by the window) | opens (two `#32770` "Print" windows of the probe's process) while the window's thread goes on (largest gap 32 ms); with no printer, Return opened Windows' "Add a device"; Escape did not close it because a `printui` error box from the setup kept the focus. **Its answer after a real choice was not measured** |
| `window.print()` replaced by a document-creation script | the page's call reached the host as a message in 0.1 ms and returned at once: the host can take it |
| Print to PDF (`PrintToPdfAsync`), A4 portrait, Letter landscape, A4 without margins and backgrounds, 3 runs each, twice | 48.7–200.0 ms; 21 KB (fonts subset); MediaBox 594.96 × 841.92 (A4) and 792 × 612 (Letter landscape); the window's thread's largest gap 22–73 ms |
| Backgrounds (`ShouldPrintBackgrounds`) | the card and body colours in the PDF with it on, absent with it off |
| `PrintToPdfStreamAsync` | 81 ms, 21 KB |

## Linux (`Linux/`)

`bash spikes/system-services/Linux/run.sh print|network|power [wm]` builds `Linux/` (GTK 4 and WebKitGTK 6.0, CoreCLR)
from a copy in the home and runs it in Spar's Linux CI image (`spar-linux-ci:eval`: Ubuntu 24.04, GTK 4.14.5,
WebKitGTK 2.52) on a private Xvfb with a session bus of its own, a private home and the core limit at 1 byte; `wm`
starts openbox 3.6.1 first. Real input is XTEST. Results: `results/linux-*`.

### Power and session events (a fake logind)

`fake-logind.py` owns `org.freedesktop.login1` on a private bus that `DBUS_SYSTEM_BUS_ADDRESS` names (GIO's system bus
then goes there): `Inhibit` answers with the write end of a pipe and watches the read end; `GetSessionByPID` gives one
session; once the client holds a sleep inhibitor it emits `PrepareForSleep(true)`, `(false)`, and changes the session's
`LockedHint`. Both sides log on `CLOCK_MONOTONIC`.

| Measure | Result |
|---|---|
| `Inhibit("sleep", …, "delay")` and `Inhibit("idle", …, "block")` through `g_dbus_connection_call_with_unix_fd_list_sync` | 1.1 ms and 0.5 ms |
| `PrepareForSleep(true)` emitted → the client's handler | 1.5 ms |
| The client's handlers (50 ms here) done, inhibitor fd closed → the fake sees the release | 0.1 ms |
| `PrepareForSleep(false)` → the client takes a new delay inhibitor | 0.9 ms |
| `LockedHint` true / false → the client's `PropertiesChanged` | 1.2 ms / 0.5 ms |
| **The trap:** the reply's `GUnixFDList` kept alive after `g_unix_fd_list_get` | the fake never saw a release: `g_unix_fd_list_get` returns a duplicate, and the list keeps the original open until it is freed |

Real logind's limits (the delay `InhibitDelayMaxSec`, 5 s by default) and which inhibitor GNOME and KDE honour for idle
sleep were not measured: the image has no logind and no desktop session.

### The network

The probe in `eng/linux-ci/network-switch.sh`'s namespace (only `lo`, with a default route through it), the route
removed and added back:

| | Off (t = 0) | On (t = 0) |
|---|---|---|
| GIO's network monitor, `network-changed` | 1.8 ms, false (and again at 1.45 s) | 1.0 ms, true (and again at 1.45 s) |
| GIO's connectivity | 4 (full) → 1 (local) | → 4 |
| `NetworkChange.NetworkAvailabilityChanged` | 154 ms, false | 151 ms, **false** |
| `NetworkInterface.GetIsNetworkAvailable` | false **before, during and after** | false |
| The page's `offline` / `online` | 3.45 s | 3.45 s |
| GIO's metered flag | false throughout (its netlink backend has no metered data; NetworkManager's has) | |

.NET ignores the loopback, so in a namespace whose only route is through it, .NET says "no network" even while GIO and
the page say online. GIO is the monitor WebKit follows.

### Printing

| Measure | No window manager | openbox |
|---|---|---|
| `window.print()`, the view's `print` signal not taken | the signal fires at once; GTK's print dialog opens **inactive** (keys reach the main window, so it stays open) | the dialog opens active; the page's script **waits in `window.print()`** until Escape closes it (4.0 s) |
| `window.print()`, the signal taken (the handler returns TRUE) | `window.print()` returns at once (0.3 ms) and no dialog opens | the same |
| `webkit_print_operation_run_dialog` from the host | not answered (inactive) | returns only when the dialog closes (4,007 ms, Escape: cancel); a nested main loop runs meanwhile, its largest gap 50–54 ms |
| The dialog accepted by keys (Return; Down then Alt+P) | | **not done**: the dialog stayed open; why was not found (no printer selected is the likely cause, with no CUPS server in the image) |
| GTK 4.14's asynchronous `GtkPrintDialog` (`gtk_print_dialog_setup`) | | returns at once (1.7 ms), no nested loop; **it always goes through the desktop portal**: with none on the bus it finished in 2.2 ms with `org.freedesktop.DBus.Error.ServiceUnknown` for `org.freedesktop.portal.Desktop` |
| Print to PDF with no dialog ("Print to File", `output-uri`), A4 portrait, Letter landscape, A4 without margins and backgrounds | 52.9–58.7 ms each, 9 runs; MediaBox 595 × 842 (A4) and 792 × 612 (Letter landscape); loop gap 10–11 ms | |
| Backgrounds (`webkit_settings_set_print_backgrounds`) | the page's card and body colours are in the PDF with it on, absent with it off | |
| Size of a one-page PDF | 1.12 MB: three fonts embedded whole | |
| `beforeprint` / `afterprint` | fire around each print to PDF (about 55 ms apart) | |

## Crashes (`Crash/`, both OSes)

A NativeAOT console executable fails in each way below, with `AppDomain.UnhandledException`, `ProcessExit` and
`TaskScheduler.UnobservedTaskException` handlers writing files, and optionally .NET 10's
`ExceptionHandling.SetUnhandledExceptionHandler` (answering false or true). Linux in the CI image
(`results/linux-crash.txt`), Windows in the Sandbox (`results/windows-crash.txt`).

| Failure | `UnhandledException` wrote its record | Exit (Linux / Windows) |
|---|---|---|
| An exception on the main thread, a thread of its own, a pool thread | yes, `IsTerminating` true, 0–2 ms | 134 (SIGABRT) / `0xC0000409` |
| An exception thrown inside a callback native code called (`qsort`, `EnumWindows`) | **yes** | 134 / `0xC0000409` |
| A faulted task nobody awaits | no crash; `UnobservedTaskException` after a GC | 0 |
| A stack overflow | nothing written | 139 (SIGSEGV) / `0xC00000FD` |
| `Environment.FailFast` | nothing written (the message on standard error) | 134 / `0xC0000409` |
| A native access violation (`memset` to address 8) | nothing written | 139 / `0xC0000005` |
| libc `abort()` | nothing written | 134 / `0xC0000409` |
| `raise(SIGSEGV)` (Linux, a first try) | not a crash: NativeAOT's handler returned and the process went on, exit 0 | |

- **`SetUnhandledExceptionHandler`:** answering true kept the process alive for an exception on a thread of its own or a
  pool thread (exit 0, the main thread went on); it was not called at all for the main thread or a native callback,
  which still ended the process. Answering false changed nothing. It was called twice for one exception on a thread of
  its own on Linux, three times on a pool thread.
- **Windows Error Reporting** wrote an `AppCrash` report under `C:\ProgramData\Microsoft\Windows\WER\ReportArchive` for
  the failing runs (22 for 24 failing runs), and each failing run took 3.3–4.9 s to end against 0.3–0.4 s for a clean
  one; on Linux every run ended within 7 ms.

## The zip for `diagnostics.collect()`

NativeAOT `win-x64` executables that write their folder's files into one output:

| Variant | Size | Over the plain copy |
|---|---|---|
| A file written, no enumeration | 1,036,288 B | |
| The folder enumerated and copied (the I/O a collector needs) | 1,084,416 B | |
| The same through `DeflateStream` (the compressor zip uses) | 1,179,648 B | **+95,232 B** |
| `ZipArchive` with `CreateEntryFromFile`, Optimal | 2,205,696 B | **+1,121,280 B** |
| `ZipArchive`, NoCompression | 2,205,696 B | +1,121,280 B |

The cost is `ZipArchive`'s own code, not compression.

## What it means for M3f (proposed; for the user)

1. **Crash records** come from `AppDomain.UnhandledException`, which saw every managed failure that ends the process,
   native callbacks on the UI thread included, and had time to write. The record is written synchronously in the
   handler. A faulted task nobody awaits is logged, not recorded. Spar does not use
   `SetUnhandledExceptionHandler` to keep a process alive: it did not cover the main thread or a native callback, and
   a process that goes on after an unknown failure is in an unknown state.
2. **A run mark for the rest.** A stack overflow, `FailFast`, a native fault and `abort` leave nothing in process: a
   mark written at start and removed at a clean exit is how the next start knows ("ended unexpectedly", with no
   exception). On Windows the system's own error reporting keeps its report as well; Spar does not read it.
3. **Network status on each OS's own monitor,** as decided if `NetworkChange` missed a lost network, which it did on
   Linux and would on the developer's Windows machine: on Windows the connectivity hint
   (`NotifyNetworkConnectivityHintChange`, `GetNetworkConnectivityHint`), available when the level is local or internet
   access, metered when the cost is fixed or variable; on Linux GIO's network monitor, metered where NetworkManager
   reports it. The documentation says the page's events come up to a few seconds later.
4. **Power and session events on Windows** through the registrations measured here, on the app's hidden top-level
   window (a message-only one would also do, but the tray's window needs to be top-level anyway). `KeepAwake` through
   `PowerCreateRequest` with the reason, which `powercfg /requests` shows. Real sleep and wake stay a check that needs
   the user at the PC: the Sandbox has no sleep state.
5. **Power and session events on Linux** through logind on the system bus, with the inhibitor's file list freed as
   soon as the descriptor is taken (a new pitfall), the delay inhibitor released once the handlers have run and taken
   again on wake, and the lock state from the session's `LockedHint`. Window tests use a fake logind on a private bus
   named by `DBUS_SYSTEM_BUS_ADDRESS`, as here. Which idle inhibitor GNOME and KDE honour is a check that needs the
   user.
6. **The taskbar:** Spar keeps each window's progress and badge and sets them again on every `TaskbarButtonCreated`,
   since Explorer's restart loses them. The drawn badge shows 1 to 9, then "9+", at 16 px; larger sizes keep two
   digits. Test windows have no taskbar button, so tests use the fake.
7. **The zip** for `diagnostics.collect()` is written by Spar around `DeflateStream`, with its own CRC-32 (about 95 KB
   of executable), not with `ZipArchive` (about 1.1 MB).
8. **Printing on Windows:** `print.show()` cannot rest on `ShowPrintUI`, which tells the host nothing, so Spar shows
   the system's print dialog itself (`PrintDlgEx` on an STA thread of its own, owned by the window, as the spike
   opened it) and prints with WebView2's `PrintAsync` and the chosen printer, copies, pages and orientation:
   `dismissed` from the dialog, `noPrinter` when it reports none, `PrinterUnavailable` and `OtherError` mapped to
   `unavailable` and `failed`. Its answer after a real choice is a check that needs the user at the PC, with a real
   printer or "Microsoft Print to PDF", since the Sandbox has no printer.
9. **Printing on Linux:** the view's `print` signal is taken, so `window.print()` becomes `print.show()` and the page
   never waits. The dialog is GTK's asynchronous `GtkPrintDialog` where a print portal is on the bus (no nested loop),
   and `unavailable` with the reason where none is, as the file dialogs already are (M3c); WebKit's own
   `run_dialog`, which runs a nested main loop, is not used. Accepting the dialog is a check that needs the user.
10. **`window.print()` on Windows** is replaced by Spar's host-injected script, so it does what `print.show()` does on
    both hosts and the page never waits in the browser's preview.
11. **Print to PDF** as decided, on both hosts; the Linux PDF embeds whole fonts (1.1 MB for one page against 21 KB on
    Windows), documented rather than worked around.

Not measured: real sleep and wake (no sleep state in the Sandbox), Modern Standby, a display turned off, printing to a
real printer on either OS, the Linux print dialog accepted, a real logind and a desktop's idle handling, the badge on a
taskbar at other scales than 100 %, a metered connection, Windows 10.
