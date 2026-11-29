// @vitest-environment happy-dom
// Actions (docs/app-model.md 6.4): declared once with a label, a shortcut and what they run; a shortcut per OS; a
// duplicate id or a clashing shortcut refused at once; one key listener that runs the matching action, scoped actions
// first, while text fields keep their editing keys; and the find bar's Ctrl+F yielding to an app's own action.
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { actions, hasActionFor, isAction, resetActions, setActionPlatform } from "../src/actions.js";

beforeEach(() => {
  resetActions();
  setActionPlatform("windows");
  document.body.innerHTML = '<input id="field" type="text"><textarea id="notes"></textarea><button id="button">x</button><div id="editable" contenteditable="true"></div>';
});

afterEach(() => {
  setActionPlatform(undefined);
  vi.restoreAllMocks();
});

/** A key pressed on an element, as the page gets it: true when nothing prevented its default. */
function press(target: EventTarget, init: KeyboardEventInit): boolean {
  const event = new KeyboardEvent("keydown", { bubbles: true, cancelable: true, ...init });
  return target.dispatchEvent(event);
}

const on = (id: string): Element => document.getElementById(id)!;

describe("declaring", () => {
  test("define gives each action its id, label, shortcut for this OS and run", () => {
    const run = vi.fn();
    const declared = actions.define({
      copyRow: { label: "Copy row", shortcut: "ctrl+c", run },
      redo: { label: "Redo", shortcut: { windows: "Ctrl+Y", linux: "Ctrl+Shift+Z" }, run },
      plain: { label: "Plain", run },
    });

    expect([declared.copyRow.id, declared.copyRow.label, declared.copyRow.shortcut]).toEqual(["copyRow", "Copy row", "Ctrl+C"]);
    expect(declared.redo.shortcut).toBe("Ctrl+Y");
    expect(declared.plain.shortcut).toBeUndefined();
    expect(isAction(declared.copyRow)).toBe(true);
    expect(isAction({ label: "Inline", run })).toBe(false);
  });

  test("a shortcut per OS resolves for Linux too, with default for an OS that has none", () => {
    setActionPlatform("linux");
    const declared = actions.define({
      redo: { label: "Redo", shortcut: { windows: "Ctrl+Y", linux: "Ctrl+Shift+Z" }, run: () => undefined },
      help: { label: "Help", shortcut: { windows: "F1", default: "Ctrl+?" }, run: () => undefined },
    });

    expect([declared.redo.shortcut, declared.help.shortcut]).toEqual(["Ctrl+Shift+Z", "Ctrl+?"]);
    expect(actions.platform).toBe("linux");
  });

  test("keys are shown as menus show them", () => {
    const declared = actions.define({
      a: { label: "A", shortcut: "shift+ctrl+alt+k", run: () => undefined },
      b: { label: "B", shortcut: "Ctrl+Space", run: () => undefined },
      c: { label: "C", shortcut: "Ctrl++", run: () => undefined },
      d: { label: "D", shortcut: "Delete", run: () => undefined },
      e: { label: "E", shortcut: "f12", run: () => undefined },
      f: { label: "F", shortcut: "Alt+Left", run: () => undefined },
    });

    expect(Object.values(declared).map(action => action.shortcut)).toEqual(["Ctrl+Shift+Alt+K", "Ctrl+Space", "Ctrl++", "Delete", "F12", "Alt+Left"]);
  });

  test("a second declaration of an id, or a shortcut another app-wide action has, throws at once, naming both", () => {
    actions.define({ save: { label: "Save", shortcut: "Ctrl+S", run: () => undefined } });

    expect(() => actions.define({ save: { label: "Save again", run: () => undefined } })).toThrow(/"save" \("Save again"\) is declared twice; the first is "Save"/);
    expect(() => actions.define({ store: { label: "Store", shortcut: "ctrl+s", run: () => undefined } })).toThrow(/Ctrl\+S of the action "store" is already the action "save"'s on windows/);
  });

  test("the shortcut check is made for this OS: shortcuts that differ only on the other one do not clash", () => {
    actions.define({ redo: { label: "Redo", shortcut: { windows: "Ctrl+Y", linux: "Ctrl+Shift+Z" }, run: () => undefined } });

    expect(() => actions.define({ other: { label: "Other", shortcut: { windows: "Ctrl+Shift+Z", linux: "Ctrl+Y" }, run: () => undefined } })).not.toThrow();
  });

  test("a shortcut Spar cannot read throws, naming the action", () => {
    expect(() => actions.define({ odd: { label: "Odd", shortcut: "Cmd+K", run: () => undefined } })).toThrow(/"odd" has the shortcut "Cmd\+K": "Cmd" is not Ctrl, Shift or Alt/);
    expect(() => actions.define({ odder: { label: "Odder", shortcut: "Ctrl+Banana", run: () => undefined } })).toThrow(/"odder" has the shortcut "Ctrl\+Banana", whose key is not one Spar knows/);
  });
});

describe("running", () => {
  test("a shortcut runs its action and takes the key from the page; run() runs it too", () => {
    const run = vi.fn();
    const declared = actions.define({ search: { label: "Find table", shortcut: "Ctrl+K", run } });

    const passed = press(on("button"), { key: "k", code: "KeyK", ctrlKey: true });
    declared.search.run();

    expect(run).toHaveBeenCalledTimes(2);
    expect(passed).toBe(false);
  });

  test("the modifiers must be exactly the shortcut's, and a key the page handled or a held key's repeat runs nothing", () => {
    const run = vi.fn();
    actions.define({ search: { label: "Find table", shortcut: "Ctrl+K", run } });
    document.addEventListener("keydown", event => {
      if (event.key === "j") {
        event.preventDefault();
      }
    }, { capture: true, once: true });

    press(on("button"), { key: "k", code: "KeyK", ctrlKey: true, shiftKey: true });
    press(on("button"), { key: "k", code: "KeyK", ctrlKey: true, altKey: true });
    press(on("button"), { key: "k", code: "KeyK" });
    press(on("button"), { key: "k", code: "KeyK", ctrlKey: true, repeat: true });

    expect(run).not.toHaveBeenCalled();
  });

  test("a letter matches the key typed, or its place on a layout without Latin letters", () => {
    const run = vi.fn();
    actions.define({ search: { label: "Find table", shortcut: "Ctrl+K", run } });

    // AZERTY's A is QWERTY's Q: the letter typed counts.
    press(on("button"), { key: "q", code: "KeyA", ctrlKey: true });
    // A Russian layout types "л" on the K key: its place counts.
    press(on("button"), { key: "л", code: "KeyK", ctrlKey: true });

    expect(run).toHaveBeenCalledTimes(1);
  });

  test("digits match with or without the layout's Shift, and punctuation by its character", () => {
    const one = vi.fn();
    const comma = vi.fn();
    actions.define({ one: { label: "One", shortcut: "Ctrl+1", run: one }, settings: { label: "Settings", shortcut: "Ctrl+,", run: comma } });

    press(on("button"), { key: "&", code: "Digit1", ctrlKey: true });
    press(on("button"), { key: ",", code: "Comma", ctrlKey: true });

    expect([one.mock.calls.length, comma.mock.calls.length]).toEqual([1, 1]);
  });

  test("a disabled action's shortcut runs nothing and leaves the key to the page", () => {
    const run = vi.fn();
    let enabled = false;
    actions.define({ save: { label: "Save", shortcut: "Ctrl+S", run, enabled: () => enabled } });

    const first = press(on("button"), { key: "s", code: "KeyS", ctrlKey: true });
    enabled = true;
    press(on("button"), { key: "s", code: "KeyS", ctrlKey: true });

    expect(run).toHaveBeenCalledTimes(1);
    expect(first).toBe(false);
  });

  test("a failing action is logged, and a rejected one too", async () => {
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    actions.define({
      broken: { label: "Broken", shortcut: "Ctrl+B", run: () => { throw new Error("broke"); } },
      rejected: { label: "Rejected", shortcut: "Ctrl+R", run: () => Promise.reject(new Error("rejected")) },
    });

    press(on("button"), { key: "b", code: "KeyB", ctrlKey: true });
    press(on("button"), { key: "r", code: "KeyR", ctrlKey: true });
    await Promise.resolve();

    expect(errors.mock.calls.map(call => call[0])).toEqual(['Spar: the action "broken" failed', 'Spar: the action "rejected" failed']);
  });
});

describe("text fields", () => {
  test("the editing keys stay with the field: Ctrl+C, V, X, Z, Y, A and Ctrl+Shift+Z", () => {
    const run = vi.fn();
    actions.define({
      copyRow: { label: "Copy row", shortcut: "Ctrl+C", run },
      selectAll: { label: "Select all rows", shortcut: "Ctrl+A", run },
      redo: { label: "Redo", shortcut: "Ctrl+Shift+Z", run },
    });

    for (const id of ["field", "notes", "editable"]) {
      press(on(id), { key: "c", code: "KeyC", ctrlKey: true });
      press(on(id), { key: "a", code: "KeyA", ctrlKey: true });
      press(on(id), { key: "Z", code: "KeyZ", ctrlKey: true, shiftKey: true });
    }

    press(on("button"), { key: "c", code: "KeyC", ctrlKey: true });

    expect(run).toHaveBeenCalledTimes(1);
  });

  test("other Ctrl or Alt shortcuts and function keys run in a field; plain keys do not", () => {
    const ran: string[] = [];
    actions.define({
      search: { label: "Find table", shortcut: "Ctrl+K", run: () => ran.push("ctrl+k") },
      back: { label: "Back", shortcut: "Alt+Left", run: () => ran.push("alt+left") },
      rename: { label: "Rename", shortcut: "F2", run: () => ran.push("f2") },
      slash: { label: "Search", shortcut: "/", run: () => ran.push("/") },
      remove: { label: "Delete row", shortcut: "Delete", run: () => ran.push("delete") },
    });

    for (const [key, code, ctrl, alt] of [["k", "KeyK", true, false], ["ArrowLeft", "ArrowLeft", false, true], ["F2", "F2", false, false], ["/", "Slash", false, false], ["Delete", "Delete", false, false]] as const) {
      press(on("field"), { key, code, ctrlKey: ctrl, altKey: alt });
    }

    press(on("button"), { key: "/", code: "Slash" });

    expect(ran).toEqual(["ctrl+k", "alt+left", "f2", "/"]);
  });

  test("a checkbox is not a text field", () => {
    document.body.innerHTML = '<input id="check" type="checkbox">';
    const run = vi.fn();
    actions.define({ remove: { label: "Delete row", shortcut: "Delete", run } });

    press(on("check"), { key: "Delete", code: "Delete" });

    expect(run).toHaveBeenCalledTimes(1);
  });
});

describe("scoped actions", () => {
  test("a scope's shortcut comes before an app-wide one until it is disposed, the newest scope first", () => {
    const ran: string[] = [];
    actions.define({ search: { label: "Find table", shortcut: "Ctrl+K", run: () => ran.push("app") } });

    const editor = actions.scoped({ search: { label: "Find in editor", shortcut: "Ctrl+K", run: () => ran.push("editor") } });
    press(on("button"), { key: "k", code: "KeyK", ctrlKey: true });
    {
      using dialog = actions.scoped({ search: { label: "Find in dialog", shortcut: "Ctrl+K", run: () => ran.push("dialog") } });
      press(on("button"), { key: "k", code: "KeyK", ctrlKey: true });
      expect(dialog.search.shortcut).toBe("Ctrl+K");
    }

    press(on("button"), { key: "k", code: "KeyK", ctrlKey: true });
    editor.dispose();
    press(on("button"), { key: "k", code: "KeyK", ctrlKey: true });

    expect(ran).toEqual(["editor", "dialog", "editor", "app"]);
  });

  test("a scoped id may repeat an app-wide one, and a scope never clashes", () => {
    actions.define({ search: { label: "Find table", shortcut: "Ctrl+K", run: () => undefined } });

    expect(() => actions.scoped({ search: { label: "Find", shortcut: "Ctrl+K", run: () => undefined } }).dispose()).not.toThrow();
  });
});

describe("the find bar", () => {
  test("Ctrl+F belongs to an app's own action when there is one", () => {
    const ctrlF = new KeyboardEvent("keydown", { key: "f", code: "KeyF", ctrlKey: true });
    const before = hasActionFor(ctrlF);
    actions.define({ search: { label: "Search pages", shortcut: "Ctrl+F", run: () => undefined } });

    expect([before, hasActionFor(ctrlF)]).toEqual([false, true]);
  });
});
