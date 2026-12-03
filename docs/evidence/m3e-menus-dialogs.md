# M3e: menus and dialogs

The slice's evidence, step by step (plan, M3e; decisions "M3e's decide-first questions" and "The menus and tray design,
from the menus-tray spike"). The spike's own record is `docs/evidence/menus-tray/RESULTS.md`.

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

## Opening things outside the app (step 4)

Built: `spar.Shell(s => s.AllowOpening(…).AllowDangerous(…))` and the injectable `IShell` (`src/Spar/External/`), the
page's `openExternal`, `openWithDefaultApp` and `reveal` beside the file
commands (`src/Spar/Files/FileCommands.Shell.cs`), the SDK's `shell.openExternal` and the grants' `openWithDefaultApp()`
and `reveal()` (`src/Spar.Client/src/shell.ts`, `files.ts`), Windows' shell (`src/Spar.Windows/External/WindowsShell.cs`,
`Interop/ShellExecute.cs`), Linux's (`src/Spar.Linux/External/LinuxShell.cs`, `Interop/GioShell.cs`), the test host's
`app.Shell`, and the page-test fake's `spar.opened()` (`docs/app-model.md` 6.6; `docs/design/hosts.md`, "Built in M3e
step 4"). WindowHost declares `.csv` and `.bat` and has an Outside section.

Choices made while building (for the M3e record):
- **`reveal()` on a file too:** it shows the file selected in its folder (`SHOpenFolderAndSelectItems`,
  `FileManager1.ShowItems`), which "Show in folder" for an exported page needs; on a folder it opens the folder.
  `IShell.RevealAsync` takes either grant.
- **`AllowDangerous(".reg")` declares the type too,** so one call is enough; an extension is a dot and 1 to 31 letters,
  digits, `-` or `_`, compared without case.
- **Without the OS's judgement, every file counts as dangerous:** a host that gives none refuses rather than opens.
- **Windows:** `ShellExecuteEx` with `SEE_MASK_FLAG_NO_UI`, so a type without a program answers `noHandler` instead of
  asking; declared by hand, since CsWin32 generates it for one architecture only (32-bit packs it on 1 byte), with
  Spar's 64-bit layout of 112 bytes. `AssocIsDangerous` flags `.crt`, `.cer`, `.iso` and `.vhdx` on build 26320, so Spar
  keeps no list of its own (the design's open question).
- **Linux:** a file is dangerous with an execute bit, as a `.desktop` file, or with an executable's content type (shell
  scripts included, by shared-mime-info); `g_content_type_can_be_executable` is not used, since it is true for every
  text type. Showing goes through `org.freedesktop.FileManager1`, falling back to the folder's default handler.
- **The page's user action:** the SDK sends the browser's transient activation, or a trusted click or key being handled
  right now. WebKitGTK 2.52 reports `isActive` false inside a trusted click's own handler, so the event at hand counts;
  it stays a page-level limit (plan 3c's level 3). C#'s own links need none.
- **The prompt window is a dialog to assistive technologies:** its accessible role is set to GTK's `dialog`, found by
  its nick, which also lets the Linux test find it through AT-SPI (it had been found by counting windows, flaky once).
- **Tests keep the OS's judgement real:** the desktop hosts give their shell and judgement to the test session, which
  takes the judgement and replaces the shell with `app.Shell`, so nothing opens on the machine running tests.
- **A host without a shell** (a page in a browser during development) fails with the reason.

Checked:
- **SDK tests** (`test/shell.test.ts`, 5): the link with the user action read when called, a refusal's reason, an empty
  link refused before sending, the grants' commands and `noHandler`, the page-test fake. The whole SDK: 500 tests, the
  type check with TypeScript 6 and 7.
- **Core tests** (`ShellTests`, 17): declared and undeclared types, files without an extension, the OS's judgement and
  `AllowDangerous`, no judgement counting as dangerous, six links against the navigation lock's rules, the app's own
  pages, revealing files and folders, an expired grant, a host without a shell, five extensions refused when declared.
- **Each OS's judgement** (`FileDangerTests`): Windows 13 of 13 (`.bat`, `.cmd`, `.exe`, `.reg`, `.ps1`, `.crt`, `.cer`,
  `.iso`, `.vhdx` dangerous; `.csv`, `.pdf`, `.txt` and no extension not); Linux 7 of 7 (execute bit, `.desktop`, `.sh`
  with or without it, `.so` dangerous; `.csv` and `.txt` not).
- **Window tests** (`OutsideTests`, 3), both hosts: a link from a real click, and on Windows not from script without a
  user action; a declared `.csv` opens, an undeclared `.txt` and a declared but dangerous `.bat` (executable on Linux) do
  not; a file and a folder shown; `noHandler` answered. Windows 3 of 3; Linux with the dialog, menu and services tests
  11 passed, 5 Windows-only skips, twice.
- **The real Linux shell** (`LinuxNativeServicesTests`, the test session with no programs and no file manager): a
  `.csv` has no handler; showing a folder fails with the desktop's reason.
- **The real Windows shell** (`ShellRealTests`, Sandbox user session): an `.html` file opens in Edge and a link as its
  tab; a made-up type and `.txt` answer `noHandler` with no chooser (the guest's `.txt` association names a Notepad it
  does not have); a file is shown in an Explorer window of its folder and the folder opens; the test closes what it
  opened. The first runs found that `ShellExecuteEx` with `SEE_MASK_FLAG_NO_UI` still succeeded for `.txt` and started
  `OpenWith.exe`, the "How do you want to open this?" chooser: Windows now asks `AssocQueryString` for the type's own
  program first (the "Unknown" fallback ignored), and a missing program, or only the chooser, is `noHandler`
  (`ProgramLookupTests`). A chooser left open by that run also broke the Notebook's context-menu test after it, in the
  same guest; the Sandbox suite then ran 41 of 41.
- **Whole suites:** `Spar.Tests` 1,103 passed (16 skipped), the Windows window suite 177 passed (117 skipped), the app
  model 11 of 11 with `outside.ts` now through real Spar (the shell's planned stand-ins removed), the Notebook 13 of 13,
  the harness and Notebook build tests 7 of 7, and the Sandbox suite 41 of 41 after `SHParseDisplayName` and
  `SHOpenFolderAndSelectItems` were declared by hand (CsWin32's declaration of the first brought a dozen COM interfaces
  for a bind context Spar does not pass).

Not checked: a portal-only Linux desktop (Flatpak's OpenURI and file manager), Wayland, a link in a browser that is not
the default, opening on a second monitor, Windows 10, a file on a network share or with the mark of the web (Windows asks
before running such a file only for types it reports as dangerous, which Spar refuses unless declared).

## C# actions, the tray and close to tray (step 5)

Built: C# actions, `spar.Action<TService>(id, label, run, shortcut)` with `Shortcut` (`src/Spar/Actions/`), read by the
build (`ActionsAnalysis`, SPAR108) into the generated `@spar/app/actions`, whose `backendActions` the SDK makes page
actions (`src/Spar.Client/src/backendActions.ts`) that run through the host command `spar.runAction`; the tray,
`spar.Tray(…)`, `ITray` and `CloseToTray()` (`src/Spar/Tray/`), its icon's path read by the build (`TrayIconAnalysis`,
SPAR109) and the PNG embedded (`SparEmbedTrayIcon`); Windows' tray (`src/Spar.Windows/Menus/WindowsTray.cs`,
`Interop/NotifyIcon.cs`) and Linux's (`src/Spar.Linux/Menus/LinuxTray.cs`, `LinuxTray.Menu.cs`, `Interop/GDBus.cs`);
close to tray in both hosts' close paths (`Menus/AppWindow.Tray.cs`); the test host's `app.Tray` and
`SparTestOptions.Arguments`; the page-test fake's `spar.ranActions()` (`docs/app-model.md` 2, 3.5 and 6.4;
`docs/design/hosts.md`, "Built in M3e step 5"). WindowHost declares a C# action, `hostPing` (Ctrl+Shift+H), with a
"Show the C# menu" button, and with `--tray` a tray (Open, the C# action, a tray item, Quit) and `CloseToTray()`.

Choices made while building (for the M3e record):
- **C# actions in the page are always enabled and unchecked:** their state lives in C#, and the page reads an action's
  state synchronously as a menu opens. The tray shows the state `ITray` gives its items.
- **The generated module registers the shortcuts when imported,** so the package's `sideEffects` names `actions.js`,
  and only it; `actions` is a reserved contract name.
- **A window with an allow-list runs no C# action unless its list names it** (`AllowActions("pause")`), checked at
  start against `Program.cs`'s actions, so the allow-list's default stays "nothing beyond what is named".
- **Three kinds of tray item:** built-in (`Item("Open", TrayAction.ShowWindow)`), a C# action by id (`Item("pause")`,
  the action's label), and a tray-only item with a handler (`Item<TService>(id, label, handler)`); ids are shared with
  the C# actions, so a clash fails at start. At most 64 items; a tooltip of at most 127 characters (Windows' limit).
- **The icon's path is read wherever `Icon(…)` is called,** not only directly in `Create`: an app may declare its tray
  only on request (WindowHost's `--tray`, since its Production executable runs on developers' desktops), and the build
  still embeds the one file every call names. A second, different path is SPAR109.
- **The tray starts once the services exist** and stops first on every way out the host has; on Windows also from
  `ProcessExit` and `UnhandledException`.
- **Windows' GUID** is a name-based GUID (RFC 9562 version 5, SHA-1) of the app's id in Production, of the id and the
  executable's full path in upper case otherwise. The owner is a hidden top-level tool window of the UI thread.
- **Linux builds the D-Bus values from GVariant's text format** (`g_variant_parse`), the pixmap from constructors; a
  checked item is a `checkmark` toggle only while checked, so an unchecked item shows no empty box. `Activate` runs the
  click; `SecondaryActivate`, `ContextMenu` and `Scroll` do nothing (the panel draws the menu).
- **Close to tray skips the guards:** hiding loses nothing, so the page's and the backend's guards are asked only when
  the window really closes. Windows' Ctrl+C in a terminal (a Development build's) closes as the app's own close.
- **Linux safety's diagnostic is a warning in the log at start,** not an analyzer: whether the click's action is in
  the menu is known only at run time.

Checked:
- **SDK tests** (`test/backendActions.test.ts`, 5): each C# action a page action with its label and this OS's shortcut;
  its shortcut sends `spar.runAction`; a page action with its id throws, naming both; a failure reaches `onFailure`;
  the page-test fake records the ids. The whole SDK: 505 tests, the type check with TypeScript 6 and 7.
- **Build tests:** the generator (`BackendActionsTests`, `TrayIconTests`): constants in every readable shape, named
  arguments and both shortcut forms, SPAR108 for a label, an id, a shortcut or a call the build cannot read, SPAR109 for
  an icon path that is not a constant, a conditional tray accepted; 161 of 161. The client step (`BackendActionsFileTests`,
  `TrayIconFileTests`): `actions.js` and `actions.d.ts` with labels, quoting and per-OS shortcuts, an empty module, the
  package's `sideEffects` and export, the icon's path and two paths refused; 77 of 77.
- **Core tests** (`BackendActionTests`, `TrayCoreTests`): an action runs with its service from a scope of its own; an
  unknown id or a malformed request refused; the exception `failed`, its own cancellation `cancelled`; allow-lists; a
  duplicate id with an action or a tray item; the tray's menu as declared, a choice running its item, a disabled or
  unknown one nothing, `ITray`'s changes reaching the icon only while shown, the start's checks (no icon, an icon not
  embedded, an undeclared action, close to tray without a tray or on a kind, a second tray); Windows' identities and the
  976-byte structure; Linux's pixels and GVariant text. `Spar.Tests` 1,122 passed (17 skipped), the static state
  reviewed.
- **Window tests**, both hosts: `ActionTests` (a C# action's shortcut and the C# menu, 4 of 4 with the page actions) and
  `TrayTests` (the fake tray's menu, its items run and `ITray`'s changes; the close button hiding the window and a click
  showing it with the typed text kept; without a tray a minimize, and Quit closing through the guards with
  `CloseReason.App`). Windows: the whole window suite, 181 passed (120 skipped). Linux, with `MenuTests`, `OutsideTests`
  and the real tray: 16 of 16, twice. On Linux the test display has no window manager, so the minimize is checked on
  Windows only.
- **The real Linux tray** (`LinuxTrayTests`, the test session's private bus): a fake `StatusNotifierWatcher` takes the
  item's registration; `GetAll` gives the id, the tooltip, a 32 × 32 `IconPixmap` and the menu's path; `GetLayout` the
  labels and the separator; `Event` and `EventGroup` with `clicked` run the item, `Activate` the click; a changed
  tooltip and check mark show at once, the layout's revision moved to 3; the watcher gone, the tray is unavailable, and
  it registers again with the next one; stopped, its bus name is gone.
- **The real Windows tray** (`TrayRealTests`, Sandbox user session, build 26100): WindowHost's Production executable with
  `--tray` has its icon under its Production GUID and an entry under "Other system tray icons"; promoted (`IsPromoted`)
  and Explorer restarted (taskbar back in 209–320 ms), the icon is added again at (1338,775)–(1370,823); the close
  button hides the window, a real click on the icon shows it; a real right click opens the menu, ArrowUp and Enter choose
  Quit, the app exits with 0, the icon is gone and the Production entry stays. A Development identity's icon removed its
  own entry when it went. The first runs found that the icon's rectangle is empty for a moment after Explorer restarts
  (a click then misses it; now a pitfall), and that a window test without the `Surface` trait fails the process's
  one-time window check for the tests after it. The suite: 43 of 43; the context menu's median 35.6 ms in that run.
- **NativeAOT:** the Linux window tests published with NativeAOT, 151 of 152 with 5 skips: the one failure was the
  Secret Service test ("collection/login does not exist"), which passed alone in the same executable 3 times of 3 and on
  CoreCLR twice; a first run during the Sandbox run had found a test host bug (stopping the tray of an app that had
  ended itself disposed its services first), fixed. The Sandbox suite runs the Windows window tests with NativeAOT. The
  console harness: 3,550,720 bytes (3,510,784 at step 3), within its 4 MB budget; the build tests 8 of 8.
- **The app model:** 11 of 11, with section 2's tray and C# action, 3.5 and 6.4's `backendActions` through real Spar
  (`PlannedBuilder` and `PlannedWindow` removed; the real build embeds the document's icon). The Notebook 13 of 13.

Not checked: a real GNOME (with its AppIndicator extension) or KDE panel, Wayland, Windows 10's phantom icons after a
kill, a scale other than 100 % (the icon at 125–200 % is in the plan's table of checks that need the user), the icon's
`WM_DPICHANGED` path, keyboard access to the icon (Win+B), a screen reader on the icon's menu, `SecondaryActivate` and
`Scroll` from a real panel, and the Development build's entry removal from a real `spar dev` run on the user's desktop.

## Sandbox tests for app authors (step 6)

Built: the public `SparSandbox` (`src/Spar.Testing/Sandbox/SparSandbox.cs`: the trait's name and lanes, whether the
process runs in a guest, `SaveEvidenceAsync` and `Note`) and the host's run, `SparSandboxRun` (`SparSandboxRun.cs`);
in Spar.Sdk, the teardown hook's skip of a `Sandbox`-tagged test outside its guest (both xUnit flavours), and, with
`SPAR_SANDBOX=run`, an end-to-end test project's own NativeAOT publication after its build and the test class
`WindowsSandbox` that reports the guest's tests (`Sdk/Testing/SparSandboxTests.Xunit.cs`); the guide
`docs/guide/sandbox-tests.md`, linked from Getting started; a section of the app-author skill `spar-testing`. The
Notebook's Sandbox tests use the public names, and its `SandboxLane` helper is gone.

Choices made while building (for the M3e record):
- **The trait is xUnit's own,** with Spar's constants (decision "Sandbox tests for app authors take xUnit's own Trait"):
  xunit.v3.aot, which the guest runs, accepts no other trait attribute.
- **The skip comes from the per-test hook** Spar.Sdk already compiles into test projects: a `Sandbox`-tagged test runs
  only in a runner's guest, a `UserSession` one only in its user session; the reason names the command. A project that
  turns the hook off (`SparTeardownHook=false`) loses the skip.
- **Only end-to-end projects** (`SparBlackBoxTests`) get the run, and only with `SPAR_SANDBOX=run`, so an ordinary build
  neither publishes nor adds a test. The payload is the project itself in its NativeAOT lane, published in-process
  after its build into `obj/sandbox-payload/`; that lane's own build leaves the run out, so it never publishes itself
  again.
- **Two lanes for apps,** `System` then `UserSession`, in one sandbox; a lane without tagged tests (listed on the host by
  the payload itself) does not run. Spar's own suite keeps its extra lanes (`Deadline`, `CleanMachine`, `SignOut`), which
  the hook treats as guest lanes.
- **Each row reports a guest test,** as Spar's own suite does, and each lane has a row that fails when the lane did not
  come back; without Windows Sandbox one skipped row says why.
- **Results** go under `<results>/<project>/sandbox-runs/<time>/`, the same results folder as every Spar test.
- **The Notebook keeps Spar.Testing's internals** for `TestArtifacts` (its screenshots); its Sandbox tests use only the
  public API.

Checked:
- **The probe** (a throwaway project, xunit.v3 and xunit.v3.aot 4.0.3): a custom `ITraitAttribute` worked on the reflection
  runner and was refused by xunit.v3.aot at compile time; `TraitAttribute` is sealed; a skip from the per-test hook
  was reported as a skip on the reflection runner, the source-generated runner, and its published NativeAOT executable.
- **The app-author path on the Notebook** (`SPAR_SANDBOX=run SPAR_SANDBOX_DESKTOP=allow dotnet test --project
  samples/Notebook.EndToEndTests`): the build published the project with NativeAOT, one sandbox ran the `System` lane and
  then the `UserSession` lane, and the run reported `[System] the lane ran and came back`, the system test, the
  user-session lane's row and both input tests as passed (47 tests, 4 skipped: the tagged tests on the host, which ran
  in the guest).
- **Spar's own Sandbox suite** with the hook's new skip: 43 of 43 (a first run during other builds failed the capture
  protection's screenshot check once, 74 % of the window visible; alone it passed, as in the three runs before).
- **Whole suites:** `Spar.Tests` 1,122 passed (17 skipped) with the static state reviewed; the Notebook 13 of 13; the tool
  and skill tests 149 of 149 (the skill's Sandbox section an excerpt of the Notebook); the Windows window suite 181
  passed (120 skipped); the size check.
- **Linux window tests,** the full parallel run three times: 124, 125 and 125 passed with 2, 1 and 1 failures, each a
  different test (a text field's Ctrl+A not yet applied when the next key came; a click on "Open the chosen file" whose
  answer did not show within 5 s; the find bar's count; twenty windows opened and closed in a row), each passing alone
  (the first two 3 times of 3). None touches step 6; they are the load the full parallel run puts on one X display.

Not checked: an app made from the template and its packages (`Spar.PackageTests` does not run the Sandbox), a machine
without Windows Sandbox (the skip row's message was read in code only), and a lane deadline reached by an app's test.

## The Notebook's exit features

Built (plan, M3e, "Decide first" item 10): the Notebook's shortcuts as actions (`frontend/src/actions.ts`: New page
Ctrl+N, Save Ctrl+S, Search pages "/", Settings Ctrl+, and a new Export… Ctrl+E, the page's own ones enabled only with a
page open), replacing its own key listener; a native context menu on each page of the list (Open, Open in new window,
Export…, Delete…, and the New page action); deleting through `dialogs.message` (warning, Delete or Cancel, Cancel the
default and the cancel button), from the page's menu and the list's, replacing the page's own confirmation dialog; and
"Show in folder" on an export's notice, through a new command, `transfer.revealExport`, which shows the file the page
was last exported to with `IShell.RevealAsync` (`ExportedFiles` keeps the grant the save dialog gave).

Found on the way:
- **The browser surface answered `dialogs.message` with `dismissed`:** the loopback host's window took the test host's
  file dialogs from the services but not its messages. It now takes both, so `app.Dialogs` answers a browser test's
  messages as it answers a window test's.
- **The user-session lane ran two of the Notebook's classes at once** (pitfall extended): the runner passes
  `-parallel none` to every user-session lane.
- **A real Ctrl+N that misses the app's window reaches the desktop,** where it opens an Explorer window over the app.

Checked:
- **Page tests** 34 of 34 (new: Cancel keeps a page and Delete removes it, with the message's title, kind, default and
  cancel; another page deleted by its id; the export notice's "Show in folder" and a file not shown); command tests 14 of
  14 (new: an exported page shown in its folder through `app.Shell`, one never exported refused).
- **Browser journeys** 8 of 8 (the delete journey answers Cancel, then Delete, through `app.Dialogs`); **window
  journeys** 23 of 23 (delete from the list's native menu, read through `app.Window.MenuAsync` with its items and the
  New page action's Ctrl+N, then the native message; "Show in folder" after an export, recorded by `app.Shell`).
- **Real input in Windows Sandbox** (`SPAR_SANDBOX=run`, `PageMenuTests`): a real right click on a page in the list
  opened the native menu, read by UI Automation as "Open | Open in new window | Export… | Delete… | New page"; real keys
  chose Delete…; the native message read `Delete "Old notes"?` with Delete and Cancel; Delete removed the page. With the
  input tests: 6 of 6.
- **Linux** (the CI image, the Notebook's window journeys): 23 of 23 in four of five runs. The first had found a race in
  the new delete journey (it measured the page's button before the list showed it; it now waits for it). One run lost a
  different journey under the full run's load (the page menu's "Open in new window" not shown within 10 s); that class
  alone passed 5 of 5.
- **Spar's own Sandbox suite** with the one-at-a-time lanes: 44 of 44, twice, the Notebook's three user-session tests
  included. The runs before had found that the capture check failed whenever it came after the tray test
  (`TrayRealTests` started `explorer.exe` while Windows was already starting its shell again, and the File Explorer
  window that opened stayed over the desktop; pitfall). The test now waits for the shell, which came back by itself in
  3.3 s; in both runs since, the capture check happened to come first, so the order that failed has not run again.
