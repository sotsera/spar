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
