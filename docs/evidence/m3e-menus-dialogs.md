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
