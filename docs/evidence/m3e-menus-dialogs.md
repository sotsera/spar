# M3e: menus and dialogs

The slice's evidence, step by step (plan, M3e; decisions "M3e's decide-first questions" and "The menus and tray design,
from the menus-tray spike"). The spike's own record is `spikes/menus-tray/RESULTS.md`.

## Page actions and shortcuts (step 1)

Built: `actions.define` and `actions.scoped` in the SDK (`src/Spar.Client/src/actions.ts`), exported from
`@spar/app/sdk`; one capture-phase `keydown` listener; the find bar's Ctrl+F yielding to an app's own action
(`docs/app-model.md` 6.4; `docs/design/hosts.md`, "Built in M3e step 1"). WindowHost's page has an Actions section:
Ctrl+K, F2 and Ctrl+A as app-wide actions, a text field, and a scope whose Ctrl+K comes first.

Choices made while building (for the M3e record):
- **The editing keys a text field keeps** are Ctrl+C, V, X, Z, Y, A and Ctrl+Shift+Z (the decision named C, V, X, Z and
  A; Y and Shift+Z are the two Redo keys), and every key without Ctrl or Alt; function keys and other Ctrl or Alt
  shortcuts still run there.
- **A held key's repeats run nothing,** nor does a key the page already handled (`defaultPrevented`).
- **Letters** match the letter typed (AZERTY's A runs Ctrl+A), or, on a layout without Latin letters, the key at the
  letter's place (Russian "л" runs Ctrl+K); digits match with or without the layout's Shift.
- **Modifiers** are Ctrl, Shift and Alt; anything else (Cmd, Meta, Win) throws at the declaration.
- **An action has `enabled` and `checked`,** functions read when a key or a menu needs them: a disabled action's
  shortcut leaves the key to the page.
- **A scoped action's id may repeat an app-wide one,** and scopes never clash with anything; the newest scope wins.
- **`run` may return anything;** a promise that rejects, like a throw, is logged with the action's id.
- **The OS** comes from the host (WebKitGTK's `spar:` scheme, WebView2's `chrome.webview`), and on loopback from the
  browser's user agent.

Checked:
- **SDK tests** (`test/actions.test.ts`, 18): declaring (ids, labels, per-OS shortcuts, how keys are shown, the
  duplicate id and the clashing shortcut naming both, a per-OS check, shortcuts Spar cannot read); running (the exact
  modifiers, a handled key, a repeat, letters by key and by place, digits and punctuation, a disabled action, a failing
  and a rejected action logged); text fields (the editing keys kept, other shortcuts and function keys run, a checkbox
  is not a field); scopes (the newest first, `using`, disposal); the find bar's Ctrl+F. The whole SDK: 467 tests, the
  type check with TypeScript 6 and 7.
- **Window tests** (`ActionTests`, 3), real keys on WebView2 158 and WebKitGTK 2.52: Ctrl+K, F2 and Ctrl+A run their
  actions from the page; in the text field Ctrl+A selects the field's text (the next key replaces it) while Ctrl+K and
  F2 still run; a scope's Ctrl+K comes first until it ends. Windows 25 of 25 with the key, page-API and find tests;
  Linux 24 of 25 (one Windows-only skip), twice.

Not checked: an IME composing text while a shortcut is pressed, a screen reader's own keys, a key layout switched
while the app runs.

## Native context menus (step 2)

Built: `menus.show(at, items, options)` in the SDK (`src/Spar.Client/src/menus.ts`), the host command `spar.showMenu`
(`src/Spar/AppWindows/ContextMenus.cs`), the Windows menu (`src/Spar.Windows/Menus/AppWindow.Menus.cs`), the Linux
popover (`src/Spar.Linux/Menus/`), the test windows' presenter (`src/Spar/Testing/TestMenus.cs`) with
`app.Window.MenuAsync` and `SparMenu` (`src/Spar.Testing/Window/SparMenu.cs`), the right button in trusted input, and
the page-test fake's `spar.chooseMenuItem` and `spar.menus()` (`docs/app-model.md` 6.4; `docs/design/hosts.md`,
"Built in M3e step 2"). WindowHost's page has a Menus section; the bridge probe has a `native-menu` step.

Choices made while building (for the M3e record):
- **The page runs the chosen item;** the host sees labels, shortcut text and states, and answers an id the SDK gave the
  item for this menu alone (its place), so nothing the page runs crosses the bridge.
- **Inline items take no shortcut:** only an action's shortcut runs, so a shortcut shown beside an inline item would
  promise a key that does nothing.
- **A disabled submenu is a disabled item on Linux:** GTK greys a submenu only through an action of its own; the item
  shows the same label, greyed, and opens nothing. Windows greys the submenu itself.
- **Limits:** at most 500 items, labels and shortcut text of 1 to 256 characters, ids of at most 64; the SDK checks them
  first and refuses with `rejected` / `invalid-request`, and the host checks them again.
- **One menu at a time per window:** a second request while one is open answers `dismissed` at once.
- **Cancellation ends the menu:** a call cancelled (the page went away, the window closes) ends the open menu
  (`EndMenu`, `gtk_popover_popdown`) and answers `dismissed`.
- **Windows gives the focus back to the page** after the menu closes; while the menu takes it, the window's own
  `WM_SETFOCUS` leaves the page alone.
- **Linux answers after `closed` in a posted call,** and holds a reference to the popover until then, since the view may
  go with its window while the menu is open.
- **Shortcut text on Linux** becomes GTK's accelerator (`<Control><Shift>k`), which GTK draws in the desktop's own way;
  a shortcut GTK would not read is left out rather than shown wrongly.
- **Window tests take menus through the test:** a test window never shows a native menu, which would take the screen;
  `app.Window.MenuAsync()` waits for the next one (5 s by default) and `Choose` refuses a missing, disabled or submenu
  item, naming the menu's items. Real menus are checked with real input in Windows Sandbox and on Linux's private Xvfb.
- **Found on the way:** `JsonElement.TryGetDouble` throws on a string, which the request reader now checks first; the
  SDK's `actions.d.ts` needed `lib.esnext.disposable`, which it now references itself, and `using` on a scope is
  offered only where the engine has `Symbol.dispose` (pitfalls).

Measured (the context-menu budget, 50 ms median; plan, "Provisional budgets"):

| Host | From | Median | Range (10 runs) |
|---|---|---|---|
| Windows Sandbox, WindowHost Production NativeAOT, WebView2 158 | a real right click (`SendInput`) to the `#32768` menu window visible, polled every 1 ms from another process | 36.0 ms; 35.1 ms | 22.0–47.5; 28.6–47.5 |
| Linux, the CI image's Xvfb, the bridge probe's Production build, WebKitGTK 2.52 | an XTEST right press (the page's `contextmenu` comes with the press) to the popover's X window viewable | 9.6 ms; 6.7 ms | 7.2–22.4; 5.7–27.8 |

Every run within the budget on both hosts; none of the spike's 0.4 s Windows outliers in 20 runs with the focus moved
first. These times include the input, the page's event, the bridge and the host, so they are longer than the spike's,
which started at the host.

Checked:
- **SDK tests** (`test/menus.test.ts`, 14): the request (actions with their state, inline items, separators, a
  submenu, a mouse event's pointer); the chosen action or inline item runs; `dismissed` runs nothing; a throwing or
  rejecting inline item is logged; malformed requests and more than 500 items are refused before sending; the page-test
  fake dismisses by default, chooses an armed label (in a submenu too), refuses a disabled one with a console error, and
  reads the menus back. The whole SDK: 481 tests, the type check with TypeScript 6 and 7.
- **Core tests** (`MenuCommandsTests`, 16; `GtkAcceleratorTests`, 18): the request reaches the menus and the chosen id is
  the answer; nothing chosen and a host without menus answer `dismissed`; twelve malformed requests and the two limits
  are refused before the menus; the test presenter queues menus and a cancelled call dismisses its menu; GTK
  accelerators for letters, digits, punctuation, named and function keys, and none for what GTK would not read.
  `Spar.Tests`: 1,052 passed, 9 skipped.
- **Window tests** (`MenuTests`, 3), both hosts: a trusted right click shows the items at the pointer and the chosen
  action runs; a submenu's item runs and a dismissed menu runs nothing; a disabled or missing item cannot be chosen and
  a checked item's toggle is read again by the next menu. Windows 28 of 28 with the action, key, page-API and find
  tests; Linux 27 of 28 (one Windows-only skip), twice.
- **Real menus, Windows** (`MenuRealInputTests`, Sandbox user session): the items as UI Automation reads them; Down and
  Enter run the action; Up, Right and Enter run the submenu's item; Escape dismisses; a click outside closes the menu
  and reaches the page. Passed in the third run, after the first two found the menu area below the fold and a wrong key
  name; the rest of the Sandbox suite 38 of 39 (below).
- **Real menus, Linux** (`LinuxMenuTests`, the bridge probe on the private Xvfb, XTEST): the first item starts
  selected and Return runs the action; Down, Down (past the disabled item), Return, Down, Return run the submenu's item;
  Escape dismisses; a click outside closes the menu without reaching the page. 4 of 4 with `MenuTests`, twice.

Open: `ProductionInputTests.Devtools_and_browser_keys_and_the_mouse_history_buttons_do_nothing` (Notebook, Sandbox
user session) lost a typed "x" in 2 of the 3 Sandbox runs of this step; it lost typed text once before M3e (run
20261129-140608, "the field reads ''"). No menu code runs in that test.

Not checked: a menu on a second monitor or at a monitor's edge, a right-to-left layout, a screen reader reading the
menu, Wayland (GTK's popover on X11 only), touch and pen.

## Native dialogs (step 3)

Built: `dialogs.message` in the SDK (`src/Spar.Client/src/dialogs.ts`) and C#'s `IDialogs` (`src/Spar/Dialogs/`), both
through the host command `spar.showMessage` or the scoped service to the window's `INativeMessages`; on Windows a task
dialog on a thread of its own (`src/Spar.Windows/Dialogs/MessageDialog.cs`), the browser's dialogs through
`ScriptDialogOpening` and a deferral (`ScriptDialogs.cs`) and `prompt` as an input box from an in-memory template
(`InputBox.cs`); on Linux `GtkAlertDialog` with any default and cancel button, the browser's dialogs through
`script-dialog` kept and closed later (`src/Spar.Linux/Dialogs/ScriptDialogs.cs`) and `prompt` as a small modal window
(`PromptWindow.cs`); the test host's `app.Dialogs`, and the page-test fake's `spar.on(dialogs.message)`
(`docs/app-model.md` 6.5; `docs/design/hosts.md`, "Built in M3e step 3"). WindowHost's page has a Dialogs section and
a C# command that asks; the bridge probe has a `native-dialogs` step.

Choices made while building (for the M3e record):
- **`kind` and `cancel`** joined the stand-in's options, as the decision said: `kind` is the icon Windows shows (GTK's
  alert has none); `cancel` is the button Escape and the close button choose, and without one they dismiss the dialog.
- **Limits:** 1 to 6 buttons of 1 to 64 characters, each different; a title of at most 256 characters and a text of at
  most 4,096. The SDK checks them before sending and the host again; a `default` or `cancel` that is not a button fails
  `tsc` (`NoInfer`). C# options that are not valid throw `ArgumentException`.
- **`DialogError.Unavailable(Reason)`** joined `Dismissed` in C#: a service's own work, with no call window, shows over
  the main window, and before any window exists there is nothing to show over. The page sees only `dismissed` (a page in
  a browser during development, which has no native dialogs, gets it at once).
- **No one-at-a-time rule** for messages: unlike file dialogs, which share the window's one dialog, a second message
  stacks over the first.
- **The app's name is the dialog's window title** on Windows, the message's title its main instruction; on Linux the
  title is the alert's message and the text its detail.
- **The browser's dialogs use the OS's own words:** Windows' common OK and Cancel buttons in the task dialog, GTK's
  translations of "_OK" and "_Cancel" on Linux. The Windows input box's OK and Cancel are English (an in-memory
  template has no common buttons); localising it is left for later.
- **`beforeunload` is accepted at once** on both hosts, since closing goes through the two-stage close.
- **Test windows keep answering the browser's dialogs in their page** (`app.Page.AcceptDialogs`); the host's native
  routing is only in an app's own windows, checked with real input. The Windows test page now answers an accepted
  `prompt` with its default text, as the Linux one did (found by the new window test).
- **Teardown:** the window's open messages, script dialogs and prompt windows are taken down before the window goes,
  and their calls answer `dismissed`.

Checked:
- **SDK tests** (`test/dialogs.test.ts`, 14): the request and the typed answer, what is left out, `dismissed`, nine
  requests refused before sending, `default` and `cancel` outside the buttons failing `tsc`, the page-test fake. The whole
  SDK: 495 tests, the type check with TypeScript 6 and 7.
- **Core tests** (`MessageCommandsTests`, 17): the request reaches the dialogs with its kind, default and cancel; the
  label is the answer; dismissed and a host without dialogs; the default first button and no cancel; twelve malformed
  requests refused; C# over the call's window, dismissed and unavailable; C# options that throw. The slot test checks
  `AddScriptDialogOpening`, `PutAreDefaultScriptDialogsEnabled` and the script dialog's args against `WebView2.h`.
  `Spar.Tests`: 1,069 passed, 9 skipped.
- **Window tests** (`DialogTests`, 3), both hosts: the page's message answered with a button and a dismissal, read back
  with its title, kind, buttons, default and cancel; C#'s message over the calling window; the browser's dialogs still
  the page's to answer in a test window, `prompt` with its default text.
- **Real dialogs, Windows** (`DialogRealInputTests`, Sandbox user session): the page's message read by UI Automation and
  answered with a real click; C#'s answered by Escape (its cancel button); `alert` by Enter; `confirm` by Escape and by
  Enter; `prompt`'s input box with "Order 7" selected, replaced by typing, and cancelled by Escape. The whole Sandbox
  suite: 40 of 40.
- **Real dialogs, Linux** (`LinuxMenuTests`, the bridge probe on the private Xvfb): the page's message read and
  pressed through AT-SPI, `alert`, `confirm` (Cancel and OK), and `prompt` (Return keeps "Order 7", Escape cancels),
  with the page's script waiting for each. With the menu and window tests: 18 passed, 6 Windows-only skips, twice.
- **The console harness** grew to 3,510,784 bytes (step 2: 3,495,936), over its 3.5 MB budget; the budget is now
  4 MB (decision "The console harness's budget raised to 4 MB"). Harness and Notebook build tests, the production
  boundary included: 7 of 7. The whole Windows window suite: 173 passed and one failure from a button name WindowHost
  already used ("Confirm"); the page's script-dialog buttons were renamed ("Script confirm" and the others) and the
  affected tests pass. The Sandbox suite run again with the new names: the dialog, menu and Notebook input tests
  passed, 39 of 40; `FocusAndDialogTests.Tab_moves_into_the_page_after_the_window_is_activated` failed for the first
  time in 11 runs, before the app did anything: the test's own plain window did not take the foreground when clicked
  (run 20261129-235906, `other-window-not-foreground.png`). Not rerun yet.

Not checked: a screen reader reading the dialogs, a message longer than the input box shows (its text area holds about
four lines), right-to-left layouts, a second monitor, Wayland, the Windows input box at DPIs other than the guest's.
