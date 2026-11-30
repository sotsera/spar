# Spike: native menus, the browser's dialogs and the notification-area icon

Run 2026-11-29 (decision "M3e's decide-first questions", item 1). Moved here from `spikes/menus-tray/` when M3e's
choices were accepted (decision "M3e's choices accepted"); the probes' code (`Windows/`, `Linux/`, `Driver.cs`) is in
git history at commit 9d7680b under `spikes/menus-tray/`. Questions:
- Can a native popup menu open at the point of a page's right click, how fast, where exactly, and does the window keep
  serving the page while it is open? Do keys, a disabled item, Escape and a click outside behave?
- Can the browser's `alert`, `confirm` and `prompt` be answered later by the OS's own dialogs, without blocking the
  window's thread, with an input box for `prompt`?
- What does a Windows notification-area icon leave behind (a phantom icon after a kill; the entries under "Other system
  tray icons"), and which icon identity lets an app leave nothing stray? Does a click, the menu and Explorer's restart
  work, from a hidden window and from a message-only one?

## Linux (`Linux/`)

`bash Linux/run.sh <label> [wm]` runs `Menus.Linux`, a GTK 4 program with one WebKitGTK 6.0 view, in Spar's Linux CI
image (`spar-linux-ci:eval`: Ubuntu 24.04, GTK 4.14.5, WebKitGTK 2.52) on a private Xvfb with software rendering, a
session bus of its own, a private home and the core limit at 1 byte; `wm` starts openbox 3.6.1 first, and
`SPIKE_HALIGN=start` aligns the menu's start with the point. Real input is XTEST. Results: `results/linux-*.json`.

The page sends its right click's point (`clientX`, `clientY`, after `preventDefault`), as `menus.show` would; the host
shows a `GtkPopoverMenu` from a `GMenu` model (Copy row, a disabled item, Find table; a section; Refresh; a submenu)
parented to the view and pointing at that point, without an arrow, below it. Script dialogs are handled in the view's
`script-dialog` signal: `webkit_script_dialog_ref`, return TRUE, then a `GtkAlertDialog` (alert, confirm) or a small
modal GTK window with an entry (prompt), and `webkit_script_dialog_close` with the answer. A 10 ms GLib timer and the
page's 20 ms ticks show what keeps running.

| Measure | No window manager | openbox |
|---|---|---|
| Menu shown (`map`) after the page's point reached the host, median of 10 | 7.8–8.1 ms (7.4–12.0) | 8.2 ms (7.9–12.1) |
| Where the menu opens, default (GTK centres a popover on its point) | its top 66 px left of the point, 1 px above | the same |
| Where it opens with `halign` start | 3 px left of and 1 px above the point (the menu's shadow) | the same |
| Near the window's bottom-right corner | past the window's edge, not flipped: the popover is a surface of its own | the same |
| Down, Down, Return from the open menu | Refresh: the first item starts selected, the disabled item is skipped | the same |
| Return at once / Escape / a click outside | Copy row / closed, nothing chosen / closed, nothing chosen, the click not passed to the page | the same |
| The GLib loop's largest gap while a menu is open | 13–30 ms, 230–242 ms in each run's first menu | the same |
| The page's ticks while a menu is open (400 ms) | 16–17 of 20: the page runs | the same |
| `alert` answered with Return | `undefined` | the same |
| `confirm` with Return / Escape | `true` / `false` | the same |
| `prompt` typed "abc" then Return / Escape | `"abc"` (the suggested text was selected, so typing replaced it) / `null` | the same |
| `script-dialog` after the page's call | 6.9–8.5 ms | 8.4–9.9 ms |
| The GLib loop's largest gap while a dialog is open | 10–24 ms (76 ms once) | the same |
| The page's ticks while a dialog is open | 0: the page's script waits for the answer, as the browser's own dialogs make it | the same |

Keys reached the menus and the dialogs without a window manager too: GTK takes the popover's grab itself and focuses
its own dialog windows.

## Windows (`Windows/`, `Driver.cs`)

`dotnet run spikes/menus-tray/Driver.cs` publishes `Windows/` (WinForms and the WebView2 SDK's managed layer,
self-contained, CoreCLR Release) and runs it in one fresh Windows Sandbox: `wsb start` with the payload read-only at
`C:\spar\in` and the results at `C:\spar\out`, the guest's WebView2 registration pointed at its files, `wsb connect`,
then each step with `wsb exec` as the signed-in user, as Spar's runner does. `-- menus` runs only the menus and dialogs.
The guest: Windows 11 Enterprise Insider Preview build 26100, one screen at 100 % (96 DPI), WebView2 Runtime 158.
Nothing ran on the host's desktop: every icon, registry entry and Explorer restart was the guest's. Real input is
`SendInput`. Results: `results/windows-*.json`, the full run's log `results/windows-driver-full.log`.

### The notification-area icon

Each step is a process of its own, so a run ends as an app does: cleanly (`NIM_DELETE`), or killed
(`Process.Kill`, nothing deleted). "Has an icon" is `Shell_NotifyIconGetRect` from another process.

| Step | Result |
|---|---|
| A 32 × 32 PNG (281 bytes) made into an icon with `CreateIconFromResourceEx` at `SM_CXSMICON` for the DPI | 16 × 16 at 100 %; `NIM_ADD` and `NIM_SETVERSION` (version 4) succeed |
| The entry Windows adds under "Other system tray icons" (`HKCU\Control Panel\NotifyIconSettings\<n>`) | one key at the first `NIM_ADD`, with `ExecutablePath`, `UID` or `IconGuid`, and the first run's `InitialTooltip`; a later run of the same identity reuses it, keeping the first tooltip |
| A `uID` icon killed, then looked for by its dead window and id | not there (`E_FAIL`); deleting it from a new process fails the same way |
| A GUID icon killed, then looked for and deleted by its GUID from a new process | not there, and the delete fails (`E_FAIL`): **no phantom** on this build, for either identity; Explorer had already dropped it |
| The same GUID, added again from the same path / from a copy at another path | succeeds / **succeeds, and Windows rewrites the existing entry's `ExecutablePath`**: still one entry |
| A `uID` icon from the copy at another path | a **second entry**, for the new path |
| The entries deleted from the registry while Explorer runs, then Explorer ended and started again | they do not come back; showing the icon again makes a new key with the new tooltip, the user's "show on taskbar" choice lost |
| `IsPromoted = 1` set on the entry, then Explorer restarted | the icon shows on the taskbar rather than in the overflow (2,342 ms for the taskbar to come back) |
| Left click / right click on the icon (version 4) | `WM_LBUTTONDOWN`, `WM_LBUTTONUP`, then `NIN_SELECT` / `WM_RBUTTONDOWN`, `WM_RBUTTONUP`, then `WM_CONTEXTMENU` with the anchor point |
| The icon's menu: `SetForegroundWindow` on the owner, `TrackPopupMenuEx` at the anchor, Down, Down, Return | the window came to the foreground; "Pause monitoring" chosen |
| Explorer ended and started again, the icon owned by a hidden top-level window | `TaskbarCreated` 5.1 s later; re-added; `Shell_NotifyIconGetRect` finds it |
| The same, owned by a message-only window | the message-only window **gets no `TaskbarCreated`** (only the process's top-level window did); the icon is lost |

### The popup menu

The page's right click (`SendInput`) sends its point after `preventDefault`; the host opens a `TrackPopupMenuEx` menu
there (`TPM_RETURNCMD | TPM_RIGHTBUTTON`) from a posted call, not inside the WebView2 event handler. The point is the
view's client origin plus the CSS point at the window's DPI. The menu: Copy row, a grayed item, Find table, a
separator, Refresh (checked), a submenu. "Visible" is a thread polling for a visible `#32768` window every 1 ms.

| Measure | Result (runs 3 and 4) |
|---|---|
| Menu at the page point | its top-left exactly at the point (488,391 for the page's 400,300 at 96 DPI) |
| Near the screen's bottom-right | flipped above the point, kept on the screen |
| Down, Return / Down, Down, Return / Down ×3, Return | Copy row / **nothing** (the grayed item takes the highlight; Return on it closes the menu with 0) / Find table |
| Escape / a click outside | closed, 0 / closed, 0, and **the click reached the page** |
| `WM_INITMENUPOPUP` after the call | 0.3–0.5 ms, every run |
| Visible after the call, menu animation and fade off (`SPI_GETMENUANIMATION`, `SPI_GETMENUFADE` 0) | **bimodal**: 6–16 ms, or 160–481 ms; slow in 7 of 10 runs as is (median 427.4 ms) |
| The same with `SetFocus` on the host window just before the call | 8 of 10 within 6–16 ms, 2 at 404 and 464 ms (median 14.7 ms) |
| The UI thread's 10 ms timer while a menu is open | largest gaps 16–34 ms; the page's ticks go on (20–26 in 400 ms; the slow runs deliver a backlog of ticks afterwards, so the thread was held inside the call before the menu showed) |

The first full run's first menu timed out (no menu within 10 s); four later runs never did. Not explained.

### The browser's dialogs

`AreDefaultScriptDialogsEnabled = false`; `ScriptDialogOpening` takes a deferral, a thread of its own shows the
dialog with the page's window as owner (`MessageBoxW` with OK or OK and Cancel; for `prompt` a dialog from a template
built in memory: a label, an edit field, OK and Cancel), and the answer goes back on the UI thread (`Accept`,
`ResultText`, then the deferral's `Complete`).

| Measure | Result |
|---|---|
| `alert` with Return / `confirm` with Return / with Escape | `undefined` / `true` / `false`, every run |
| `prompt` typed "abc" then Return / Escape | `"abc"` (the suggestion selected, so typing replaced it) / `null` |
| `ScriptDialogOpening` after the page's call | 0.6–5.5 ms |
| The UI thread's timer while a dialog is open | largest gap 16 ms (the timer's resolution): the thread is free |
| The page's ticks while a dialog is open | 0: the page's script waits for the answer |

## What it means for M3e (proposed; for the user)

1. **The tray's identity: a GUID.** It is the one identity that keeps one entry across a moved executable (an update
   into a new folder): Windows rewrites the entry's path. Production derives it from the app's id alone; a
   Development or Test build derives it from the app's id and its executable's path, so it never rewrites the
   installed app's entry, and removes its own entry after its icon is gone (deleting the key holds). Before adding, a
   start deletes its GUID's icon, which a killed run might have left on a build that keeps phantoms (none here).
2. **The icon's owner is a hidden top-level window,** never a message-only one, which misses `TaskbarCreated`.
3. **The icon** is the app's PNG made into an icon at `SM_CXSMICON` for the DPI with `CreateIconFromResourceEx`, and
   made again when the DPI changes.
4. **The popup menu on Windows:** `TrackPopupMenuEx` from a posted call, with `SetFocus` on the host window first; the
   slow cases left (2 of 10, about 0.4 s) are chased while building, and the budget below holds them.
5. **The popup menu on Linux:** `GtkPopoverMenu` from a `GMenu`, its start at the point (`halign` start), no arrow.
6. **Each OS's own menu behaviour stays:** Windows highlights a disabled item and passes the closing click to the
   page; GTK skips the item and swallows the click.
7. **The browser's dialogs:** the deferral (WebView2) and `webkit_script_dialog_ref` with a later close (WebKitGTK)
   both work. On Windows a task dialog on a thread of its own (as Spar's prompts already are) for `alert` and
   `confirm`, the template dialog for `prompt`; on Linux `GtkAlertDialog` and a small modal window.
8. **A budget for showing a context menu:** within 50 ms of the page's request, median, on both hosts (here about
   15 ms and 8 ms), with the slow cases reported.

Not measured: Windows 10 (where phantom icons are known), Explorer ending normally rather than killed, other scales than
100 %, a real GNOME or KDE tray (M0 measured xfce4-panel), menus and dialogs on Wayland, screen readers.
