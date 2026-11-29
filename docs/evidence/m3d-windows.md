# M3d: windows

Recorded from 2026-11-28, as M3d's steps are verified; the slice's full record (every step, the Notebook, the
opening-window budget) is completed at its end. What it shows so far: the page-drawn title bar of step 5 with real
input in Windows Sandbox, and the user-session lane run in full for the first time since M1d.

Machine: the development PC, Windows 11 Pro 10.0.26320, SDK 11.0.100, WebView2 Runtime 158 as installed; the guest
is Windows Sandbox on the same PC (Windows 11 Enterprise Insider Preview, build 26100.10022). Every window and every
input event was in the guest; the host's desktop only saw the Sandbox client window take the foreground 3 or 4 times
per run.

## Windows Sandbox, the user-session lane (step 5)

```bash
SPAR_SANDBOX_DESKTOP=allow dotnet test --project tests/Spar.SandboxTests
```

Run with the user's permission for each run. The lane had not run since M1b step 9: M1d added the `Surface` trait
check and M3c its clipboard and file dialog tests, all written without running here. Six runs, each fixing what the
one before showed; results under `artifacts/test-results/Spar.SandboxTests/<run>/`:

| Run | Result | Time | What failed, and why |
|---|---|---|---|
| 1 | 31 of 37 | 12 min 12 s | The title bar test looked for the search box as `Textbox` (UI Automation's ARIA role is `searchbox`). `OfflineTests` had no `Surface=Window` trait. The five user-session classes ran in parallel on one desktop: two foreground waits failed and a UI Automation dump read a window that had gone. The file dialog stayed open until the job's 600 s deadline. |
| 2 | 28 of 30 | 12 min 13 s | The classes now run one at a time; the file dialog ran first and held the job to its deadline, so nothing after it ran. |
| 3 | 34 of 37 | 12 min 11 s | The dialog test's own UI thread failed to register the window class (1410, the window test process already has one) and `StartShared` waited for it for good. The title bar test's click before its drag made a double click, which maximized the window. |
| 4 | 36 of 37 | 3 min 35 s | The title bar test passed in full. The dialog test, now on the process's UI thread, failed after its own 30 s limit: the dialog stayed open. |
| 5 | 36 of 37 | 3 min 14 s | The dialog closed, and its record named the cause: `IFileDialog::Close` returned S_OK (0) and left it open, no close had to wait for the window, and the `WM_CLOSE` fallback closed it after 3.1 s. The title bar test's double click right after the drag did not maximize (one batch of four events, no gaps). |
| 6 | **37 of 37** | 3 min 5 s | All passed. The dialog closed through its window 2.1 s after the call started (the 2 s cancel, no retry); the title bar test passed with the double click's events 50 ms apart. |

Fixes, all in the commit that adds this file:
- `FileDialogHost` closes the dialog by posting `WM_CLOSE` to its window (`IOleWindow::GetWindow`), retrying every
  50 ms until the window exists, and no longer calls `IFileDialog::Close`; a call cancelled before its dialog opens
  returns `dismissed` without showing it.
- `UiThread.StartShared` throws when its thread ends before it pumps.
- The user-session classes are one non-parallel collection; `OfflineTests` has its `Surface` trait; the dialog test
  uses the window test process's UI thread and has a 30 s limit; the title bar test finds the searchbox, moves the
  pointer instead of clicking before its drag, and saves the screen and the tree when a step times out;
  `RealInput.DoubleClick` spaces its events.

What run 6's title bar test showed on WindowHost's Production NativeAOT executable with `--custom-titlebar`
(`TitleBarRealInputTests`; screenshots and UI Automation dumps in the run's `j04-*/test-results/Spar.WindowTests/sandbox/`):
- UI Automation has no native title bar, and one Maximize button: the page's.
- A drag on the bar's empty part, right of the search box, moved the window by exactly +120, +60.
- A double click there maximized the window; another, on the maximized bar, restored it to the moved bounds.
- Hovering the page's Maximize button for 1.5 s opened Snap Layouts below it (screenshot, runs 4 to 6); a click
  maximized the window, and the page's Restore button restored it.
- A drag on the top edge resized the window by 40 px with its bottom edge kept.
- A right click on the bar opened the window's system menu (Restore, Move, Size, Minimize, Maximize, Close).
- The page's Close button ended the app with exit code 0.

Not covered here: other DPI scales, Narrator reading the bar, a second monitor, and the caption buttons' hover and
press look (no screenshot was taken mid-press).

## Find in page (step 6)

Built: `FindInPage()`, the host commands `spar.find`, `findNext`, `findPrevious` and `findStop`, the event `findBar`,
and the SDK's `find` with its bar (`docs/design/hosts.md`, "zoom and find in page"; `docs/app-model.md` 6.8). WindowHost's
Find section holds "quokka Quokka quokka quokkas wombat quokka", a word in no label of its page, and its kind
`searchable` sets `FindInPage()`.

What the window tests showed, on WebView2 (Runtime 158) and WebKitGTK 2.52 (Spar's Linux CI image, Xvfb):
- **From the page** (`FindTests`, first test): 5 matches without case and 1 for "Quokka" with case, next and previous
  with wrap-around both ways, none for a word not there, and stop; both hosts.
- **The bar** (second test): Ctrl+F opens it only in the `searchable` window, its field focused; typing "quokka" one
  key at a time shows "1 of 5"; Enter, Shift+Enter and the bar's buttons move and wrap ("2 of 5", "1 of 5", "5 of 5");
  Escape closes it and stops the search; both hosts.

What building it found (pitfalls, "Windows host" and "Linux host"), each from a measured run:

| Engine | Seen | Answer |
|---|---|---|
| WebView2 | The bar's own field counted: "1 of 6" for 5 in the page. `inert` on the bar during the call still counted it. | The bar is the body's first child; its own matches are left out of the count and moved past. |
| WebView2 | With the caret put back in the field after each answer, every Enter landed on the page's first match: raw index 2 after each `FindNext`. Started from the page's button with the bar open, the moves went 3, 4, 5; a field in the page holding the word, with the bar closed, went 1, 2, 3, 4. | Before a move the bar blurs its field and clears the page's selection. |
| WebView2 | After a move the focus was on the body. | The bar gives the focus back once answered. |
| WebKitGTK | "quokka" typed through XTEST reached the field as "q", then "qu", then "qokka": the search moved the page's selection to its match while the field kept the DOM's focus, and selected the match inside the field. A GTK focus grab on the view was not needed (3 of 3 without it). | The bar keeps the user's caret, puts it back after each answer, and in the keydown of a key typed while a call is out. |
| WebKitGTK | Raw counts with the bar open, filled at once: "wombat" 2 (page 1, field 1), "quokka" 6. | As WebView2: the field counts once. |

Runs after the fixes: Windows `FindTests` 3 of 3 three times over; Linux `FindTests` alone 3 of 3, 3 of 3 again
without the focus grab, and 12 of 12 in a loop.

Full suites on this tree:
- **Windows:** SDK check (TypeScript 6 and 7) and tests; `Spar.Tests` 1,009 passed (9 skipped); generator 156; client
  step 72; `WireShapes.Tests` 105; app model 11; tool 149; window tests 160 passed, 110 skipped, 0 failed;
  `WireShapes.EndToEndTests` 29; `Notebook.EndToEndTests` 33 passed, 4 skipped; the NativeAOT window lane, published with
  no warning and run as CI runs it (`-trait Surface=Window`): 128 tests, 0 failed, 5 skipped, 23 not run. The same
  executable run with no trait hit a 40-minute limit; step 5 also ran it with the trait only.
- **Linux:** the CI sequence in a fresh container of the image: the NativeAOT window lane 128 (0 failed, 4 skipped, 23
  not run), the Notebook's 15 of 15, the black box 85, 7 and 4 of 4, all passed; the window step failed once (below).
  Five more full window steps in the development container: 131 tests, 0 failed in three, 1 failed in each of two.

Not settled: two Linux failures that showed only in full parallel runs.
- `WindowControlTests`' note window did not close within 10 s of its own "Close this window" in 2 of 6 full runs with
  this tree; the last commit's tree passed the same step 3 of 3, and the class run with `FindTests` and
  `AppWindowTests` passed 8 of 8. Step 5's Linux loops had the same kind of timeout in `AppWindowTests`' close test (2
  of 3 loops), so this is taken as the close-under-load flake seen before, made likelier by two more windowed tests;
  not yet explained.
- `FindTests`' page test stayed at "5 of 5" after a forward wrap in 1 of those 6 runs, and not in 12 runs alone or the
  next 3 full runs. The host now logs a move WebKit fails to find while matches exist, as the next evidence.

Not checked: matches inside iframes or a PDF, a page that changes during a search, IME input in the bar, a screen
reader hearing the count, a real keyboard (Windows Sandbox).

## Capture protection (step 7)

Built: `ProtectFromCapture()`, `IAppWindow.SetCaptureProtectionAsync`, the host command `spar.setCaptureProtection`, the
event `capture` and the SDK's `capture` (`docs/design/hosts.md`, "screen-capture protection"; `docs/app-model.md` 6.7).
WindowHost's kind `private` sets `ProtectFromCapture()`, and `--capture-protected` sets it on the main window.

Checked:
- **Window tests** (`CaptureTests`): on Windows the `private` window starts with `WDA_EXCLUDEFROMCAPTURE`
  (`GetWindowDisplayAffinity`) and the main window without it; the page's "Allow capture" lifts it, C#'s
  `SetCaptureProtectionAsync(true)` sets it again and answers true, the page then reads `available true, protected
  true`, and the main window's page protects its own. On Linux every answer is false and the page reads `available
  false`. Windows passed alone and in the window lane; Linux 3 of 3 alone, and in the CI sequence.
- **Core and SDK:** the command's request and answers, a closed window answering false without asking, the start event;
  the SDK's state from the event, `protect`, and `fakeSpar`.
- **Windows Sandbox** (`CaptureProtectionTests`, user-session lane, WindowHost's Production NativeAOT executable with
  `--capture-protected`): a screenshot of the guest's screen shows the wallpaper where the protected window is, while the
  taskbar shows the app running: 0 % white pixels on a grid inside its frame (the test asks for under 5 %). After the
  page's "Allow capture" the same frame shows the page: 90 % white (the test asks for over 30 %). Screenshots
  `capture-protected.png` and `capture-allowed.png` in the run's `j04-*/test-results/Spar.WindowTests/sandbox/`.

The lane's runs after step 7 (the user's permission, then standing permission for later runs):

| Run | Result | What failed, and why |
|---|---|---|
| 7 | 36 of 38 | The capture test's protected half passed; after "Allow capture" it waited for the page's status line, which sits below the window's fold, where the black box reads no text. The title bar test's evidence dump threw `COMException` reading a UI Automation element that went while it was read (as in step 5's run 1). |
| 8 | 37 of 38 | Both passed: the capture test now re-reads the screenshot until the page shows (at most 5 s), and the dump writes "(gone while read: 0x…)" for an element that goes. Notebook's `ProductionInputTests` typed "Draft" into the "New page" dialog's field and read '' after 5 s: its first failure in 12 recorded runs, with the same test order passing in four of them, on a path no step 7 change touches. The test now saves the screen and the tree and says whether the window had the foreground when typed text does not arrive. |
| 9 | **38 of 38** | All passed; the capture test again read 0 % protected and 90 % allowed. |

Found while verifying (pitfalls, "Windows host"):
- **The title bar's subclass imports by name failed in test processes:** `GetWindowSubclass` threw
  `EntryPointNotFoundException` on a titled window's UI thread, which closed it, and `TitleBarTests` then waited for
  good. A process without the Common Controls 6 manifest loads comctl32 5.82, which exports the four subclass functions
  only by ordinal. They are imported by ordinal now (410 to 413); the window lane passed 2 of 2 after it. Built in step 5;
  it showed once the order of a full run put a titled window first.
- **A `find` search the page has replaced moved the newer one's active match:** a full Windows run ended at "2 of 5". A
  replaced search now sends no move of its own.

Settled after the step (the next commit): the hang and the Linux close timeouts had two causes, neither in the window's
own close, which logged every step through to `Closed` (temporary step logs, a caught run).
- **Windows: a click that closes its own window waited for good.** The click asks the page whether it landed, and a
  DevTools call still out when the controller closes never completes (WebView2 calls no handler then), so the test
  never reached its end: the stuck thread was the app's session waiting for a stop that the test's disposal never
  sent (`dotnet-stack`, in a disposable folder under `artifacts/`). Every DevTools call of a test window now also ends
  when the window is destroyed, as "window is closed", which the click already takes as having landed. Three full
  Windows runs, which had hung in 4 of 6, finished; so did the NativeAOT window lane, with no long-running test.
- **Linux: 10 s was too little for a window's teardown in a full parallel run.** `Closed` waits, by design, for the hang
  hook's stop (at most 3 s) and the web processes' exit (at most 5 s). The tests now wait `WindowSupport.WindowTeardown`,
  30 s, as `SparTestApp` allows for the same teardown. Three full Linux window runs passed with no close timeout; one
  had `HostTests`' twenty open-and-close cycles miss an Echo within 5 s, a different flake seen before.

Full suites on this tree before that was found: Windows SDK check and 448 SDK tests, `Spar.Tests` 1,016 passed (9
skipped), generator 156, client step 72, `WireShapes.Tests` 105, app model 11, tool 149, `WireShapes.EndToEndTests` 29;
the NativeAOT window lane 129 (0 failed) before the close hang showed there; the Notebook's journey test timed out at
30 s twice in the browser, as in step 5. Linux CI sequence: the NativeAOT window lane 129 (0 failed), the Notebook's 15,
the black box 85, 7 and 4; the window step failed once, `TitleBarTests`' close (above).

## The session end and the renderer rule (step 8)

Built (`docs/design/hosts.md`, "Built in M3d step 8"; decisions "M3d's decide-first questions", item 4, and "The window
design, from the windows spike", item 1):
- **The session end runs once per app.** The main window's session-end close asks every other window's guards (page,
  then backend, each with its kind) at the same time as its own, from the same start, then its teardown takes them
  first within the same 4 s. Before, the main window's teardown took the others without asking them.
- **Windows holds it once per UI thread.** `WM_ENDSESSION` to any of the app's windows starts it through the main
  window. The first message on the thread holds until every session end on it is done or 4 s have passed. A message that
  comes while one is held, or once the app's session end runs, returns at once.
- **The hung-page dialog names the windows that share the hung renderer.** "Reload page" already ended only the
  window's own renderer (step 1). Before the dialog shows, the Windows host lists the app's other windows whose main
  frame that renderer also renders (`GetProcessExtendedInfos`, at most 1 s). The Linux host lists none, since every
  WebKit view has a web process of its own.

Checked, on WebView2 (Runtime 158) and in Spar's Linux CI image (WebKitGTK 2.52, Xvfb):
- **Three windows' guards in one session end** (`SessionEndHostTests`): main and two notes, each with a page guard that
  waits 5 s. All three pages noted `sessionEnd`, all three backend requests came with their kinds, and the session end
  was held once: 2,032 ms on Windows (the message sent to a note first), 2,034–2,046 ms on Linux. Asked one after
  another, the later pages would have had none of the 2 s left.
- **A second session end on the thread joins the held one** (Windows; a test process's windows share one UI thread):
  a second app's `WM_ENDSESSION`, sent 500 ms into the first one's 2 s hold, returned after 0 ms, and the first held
  2,013 ms for both, with both apps' services disposed. Before, it would have pumped inside the first one's hold, which
  could not return before it.
- **"Reload page" on a note** (`AppWindowTests`): the main window and the note had different renderers, neither listed
  the other as sharing, the note's renderer ended, the main window's renderer kept running and its page answered, and
  the note's page loaded again with its params and answered. Both hosts.
- **The dialog's text** (`PageHeartbeatTests`): no names alone; one window named in the singular, three in a list;
  none for "Close anyway". A real shared renderer was not produced: Chromium gave every window its own renderer up to
  the spike's nine.

Found while verifying:
- **A note's page can be driven before its bridge connects** (pitfalls, "Linux host"). The several-window test failed
  in 2 of 3 Linux class runs: the second note's page guard was chosen, but its `ui-ready` came 1 ms after the session
  end asked it, so the host rightly found no guard. The test now waits for each note's params, which come through
  the bridge. Afterwards: 4 of 4 class runs, and the test alone 5 of 5.
- **Linux's black-box session-end tests read the final line with `[^;]+`,** which spans lines. The backend guard's line
  ended in "; closing", which by chance stopped an earlier match; the line no longer has that suffix, and the pattern
  now stays on one line.

Full suites on this tree:
- **Windows:** SDK check and tests; `Spar.Tests` 1,018 passed (9 skipped); generator 156; client step 72;
  `WireShapes.Tests` 105; app model 11; tool 149; window tests 164 passed, 111 skipped, 0 failed;
  `WireShapes.EndToEndTests` 29; `Notebook.EndToEndTests` 32 passed, 4 skipped, 1 failed (the journey's 30 s
  Playwright wait, as in steps 5 and 7). The NativeAOT window lane published with no warning: 132 tests, 0 failed,
  5 skipped, 23 not run. The size check: 923 files, no error.
- **Linux CI sequence in a fresh container of the image:** the window step failed once (`AppWindowTests`: the app opened no note within 30 s, the same kind of lost click or stalled start as below); the NativeAOT window lane 132, 1 failed (`FindTests`, the step 6 wrap flake); the black box failed its three `LinuxSessionEndTests` on the pattern above. After the fix, a fresh container's black-box steps passed 85, 7 and 4, none failed.
- **Linux, full window steps in the development container:** 10 runs on this tree (3 of them without the two new
  several-window tests), and 4 on the previous commit, the same way.

  | Tree | Runs | Passed | Failures |
  |---|---|---|---|
  | Previous commit | 4 | 2 | `FindTests` twice (the step 6 wrap flake); `CaptureTests` once, a page click that had no effect |
  | This tree | 10 | 4 | `PageApiTests` four times, each a page click that had no effect; `FindTests` once; once eleven tests that timed out starting their window at 30 s |

  The lost clicks happen on both trees, one of them in a run without the new tests. They are not explained;
  Linux test windows take slots on a 5 × 5 grid of the shared display, whose numbers wrap past 25, so two windows can
  share a place when many are open at once, a lead not yet checked. The run where eleven windows timed out starting
  was one of the three without the new tests. It points at a window that held the first-load turn
  (`TestWindowProcess.FirstLoads`), which no step 8 change touches. It did not come back in the 4 runs after it, and
  is not explained either.

## The Notebook's windows

Built (plan, M3d, decide-first item 9; `docs/design/hosts.md`, "Built with the Notebook's windows"):
- **The page-drawn title bar** on the main window and on a page's own window (`components/TitleBar.tsx`): the
  notebook's mark and the open page's title, a zoom button with its menu (zoom in, zoom out, actual size), find in page,
  settings (the main window only), and Spar's caption buttons in an empty `data-spar-caption`.
- **A page in its own window:** the page's menu has "Open in new window", which opens the `page` kind with the page's
  id as its params. That window runs the notebook's own state hook for that one page: the same autosave, conflicts
  and close guard, never touching the main window's last page. Both windows follow each other's saves through the
  existing live changes.
- **Settings in a modal** (`components/SettingsWindow.tsx`, the `settings` kind, single instance, allowed only the
  preferences contract): the theme (system, light, dark) and the view mode pages open in. Saving calls
  `setColorScheme` and the preferences, then `closeWith({ viewMode })`, which the opener applies. Cancel and Escape
  close it. `NotebookSettings` gains `Theme`; a file without it takes the default (Spar keeps a missing property's
  default), so no migration is needed.
- **Find in page:** `FindInPage()` on both kinds, the SDK's bar placed below the title bar (`--spar-find-top`).
- **Zoom:** Spar's own, remembered with each window's place in `windows.json`; the title bar shows and changes it.

Two Spar changes came out of it:
- **`setColorScheme` now reaches every open window of the app.** It had applied to the calling window only, while
  saving the choice for the whole app's next start. A settings modal choosing the theme left its opener and the page
  windows in the old one.
- **The SDK fills `data-spar-caption="true"`**, which React writes for `<div data-spar-caption />` (the app model's
  own 6.9 example). Before, a React app's title bar got no caption buttons (pitfalls, "npm, Vite and TypeScript").

Checked:
- **Page tests** (`windows.test.tsx`, 7 new, 31 in all): a page opened in its own window with its id and a refusal as
  the notice; the settings' result changing the view mode and a dismissed modal changing nothing; a page's own window
  opening its page without reading or writing the last page; the settings showing the current choices, saving both
  and handing the view mode back, a theme the host could not save explained with the modal kept open, Cancel and
  Escape closing without saving; the zoom the title bar shows following each change.
- **Command tests** (`PreferencesTests`): a new notebook follows the system, and the theme and view mode chosen are
  saved in `settings.json`.
- **Window journeys** (`WindowsJourneyTests`, `SettingsJourneyTests`), on both hosts and in both NativeAOT lanes:
  - the host hit-tests the page's bar: its title drags the window, the settings button is the page's, the maximize
    button is the host's;
  - a page opened in its own window shows its Markdown and title, and each window shows the other's save;
  - Ctrl+F with "quokka" in the preview counts 3 and moves to "2 of 3"; Escape closes the bar;
  - the zoom menu's "Zoom in" makes the button "110 %" and `windows.json` holds the main window's zoom 1.1;
  - the settings show the current choices, and the main window takes no input meanwhile. Saving "Dark" and "Preview"
    turns the main window and the page's own window dark (their `prefers-color-scheme`) and the main window to the
    preview, and saves `dark` for the next start. Choosing "Light" again turns both back. This journey runs alone:
    on Linux the theme is the whole test process's.
- **Screenshots** in `artifacts/test-results/Notebook.EndToEndTests/screenshots/`: `window-title-bar`, `window-find`,
  `window-page-window`, `window-settings`, `window-dark`.
- **The first run found both Spar changes' causes:** the title bar journey found no caption buttons, and the find bar
  opened over the title bar's buttons, because a `--spar-find-top` inside Tailwind's `@layer base` lost to Spar's
  unlayered default.

Full suites on this tree:
- **Windows:** SDK check and 449 SDK tests; the Notebook's 31 page tests and 13 command tests; tool 149 (the skills'
  excerpts updated); app model 11; window tests 164 passed, 111 skipped, 0 failed; `Notebook.EndToEndTests` 38 passed,
  4 skipped, 0 failed. Both NativeAOT window lanes published with no warning: Spar's 132 tests and the Notebook's 20,
  none failed.
- **Linux CI sequence in a fresh container:** the window step 135 and the Notebook's 23, none failed; the NativeAOT
  lanes 132 and 20, none failed; the black box 85, 7 and 4, none failed.

Not checked: the title bar with real input in the Notebook (WindowHost's was, in step 5), a page window's place
remembered across a restart (Spar's own window tests cover the rule), the theme on a desktop under a compositor.

## The app model's windows through real Spar (6.7–6.9)

The C# side needed nothing more. `QueryEditorWindows.cs` (6.7) and `Program.cs`'s kinds, title bar, zoom, find and
capture protection built through real Spar since the steps that added each. `Planned/PlannedWindow.cs` keeps only
`CloseToTray`, which is M3e's.

New: the page blocks through real Spar. `tsconfig.real.json` checks `tests/AppModel/frontend/src` against the real SDK
and the client that `dotnet build Real` generates, instead of the stand-ins. It runs with TypeScript 7 and 6, after the
real build in `AppModel.Tests`.
- **Left out:** the four files of APIs Spar does not have yet: actions and menus, native dialogs, opening things
  outside the app (M3e), and printing (M3f). With them in, each failed only on its missing API.
- **Every other block passes**, among them 6.7's `openWindows.ts`, 6.8's `search.ts` and 6.9's `AppTitleBar.tsx`.
- **The check rejects mistakes:** a throwaway file with `windows.open("queryEditr")` and `find.start(42)` failed it,
  each at its argument, against the generated union of kinds and the real `find`.
- `AppModel.Tests`: 11 passed.

## The opening-window budget

The budget (decision "The window design, from the windows spike", item 2): a later window's first frame within 150 ms
of `windows.open` on WebView2 and 300 ms on WebKitGTK, Release, median.

How it is measured (`BudgetTests.A_later_windows_first_frame_comes_after_windows_open`, in `BudgetCollection`, one test
at a time):
- In WindowHost's test window, with the main window open, the test clicks "Open a note" 21 times. Each note closes
  before the next one opens.
- The opener's page stamps the time just before its `windows.open`, and every page stamps its first frame two
  animation frames after its script ran, as the spike's probe did and as Spar's readiness waits. Both stamps are
  `performance.timeOrigin + performance.now()`, one clock across the windows. WebKit gives whole milliseconds.
- The span is the opener's stamp to the note's first frame. It covers the call over the bridge, the window's creation
  on the UI thread, its controller or view, the page's load from the app's origin, its script, and two frames.

Results, three runs a lane, each n = 21:

| Host | Lane | Medians | Ranges | p95 |
|---|---|---|---|---|
| WebView2 158, Windows 11 | CoreCLR Release | 115.90, 112.20, 112.70 ms | 107.50–135.80 ms | 117.00–121.70 ms |
| WebView2 158, Windows 11 | NativeAOT | 112.70, 114.70, 112.40 ms | 107.30–138.00 ms | 118.60–128.80 ms |
| WebKitGTK 2.52, CI image, Xvfb | CoreCLR Release | 99, 96, 97 ms | 92–113 ms | 103–107 ms |
| WebKitGTK 2.52, CI image, Xvfb | NativeAOT | 95, 96, 97 ms | 91–167 ms | 109–112 ms |

Both budgets are met. Two runs on Windows right after the solution's builds read 135.10 and 130.80 ms medians, on a
busier machine.

Against the spike: WebKitGTK is faster than the spike's probe (158.5 ms median). WebView2 is about twice the spike's
59.2 ms. One difference is known: a test's window has an InPrivate controller under a profile name of its own, where
the spike's windows, like an app's, shared the default profile. The share of that difference was not measured: a kind
window's host phases do not reach the test. The Production executable on the app's own profile was not measured.
