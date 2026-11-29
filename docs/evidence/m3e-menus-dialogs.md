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
