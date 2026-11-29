// Native context menus (docs/app-model.md 6.4; decisions "M3e's decide-first questions", item 5, and "The menus and
// tray design, from the menus-tray spike"): `menus.show` opens the OS's own popup menu at a point of the page, with
// actions, inline items, separators and one level of submenus, and runs the item chosen. The host only shows the menu
// and answers which item was chosen; what an item runs stays in the page, so nothing but labels leaves it.
import { isAction, type Action } from "./actions.js";
import { unknownErrorCase, type Decoder } from "./connection.js";
import { callOf, type Call, type CallOptions, type Outcome } from "./results.js";
import { invokeOutcome } from "./sdk.js";

/** An item the menu runs itself, not an action: no shortcut, since only an action's shortcut runs. */
export interface InlineMenuItem {
  readonly label: string;
  /** Runs when the item is chosen; what it returns is ignored, and a promise that rejects is logged. */
  readonly run: () => unknown;
  /** Greyed and not chosen when false. */
  readonly enabled?: boolean;
  /** Shows a check mark when true. */
  readonly checked?: boolean;
}

/** A submenu, one level deep: its items are actions, inline items and separators. */
export interface Submenu {
  readonly label: string;
  readonly items: readonly MenuEntry[];
  /** Greyed and not opened when false. */
  readonly enabled?: boolean;
}

/** An item of a submenu: an action, an inline item, or a separator (`"-"`). */
export type MenuEntry = Action | InlineMenuItem | "-";

/** An item of a menu: an action, an inline item, a separator (`"-"`), or a submenu. */
export type MenuItem = MenuEntry | Submenu;

/** Where the menu opens: the pointer of a mouse event (`contextmenu`), or a point in CSS pixels of the viewport. */
export type MenuPoint = MouseEvent | { readonly x: number; readonly y: number };

/** Why a menu ran nothing: it closed with nothing chosen (Escape, a click outside), or no native menu could show. */
export interface MenuErrors {
  readonly dismissed: undefined;
}

/** The page's native context menus. */
export interface MenusApi {
  /**
   * Shows a native context menu at the point and runs the item chosen once it closes; `dismissed` when nothing was
   * chosen. An action's label, shortcut, enabled and checked state are read as the menu opens. A host that has no
   * native menus (a browser in development) answers `dismissed` at once.
   */
  show(at: MenuPoint, items: readonly MenuItem[], options?: CallOptions): Call<void, MenuErrors>;
}

/** The host's limits: the most items in all, the longest label, as `spar.showMenu` checks them. */
const maxItems = 500;
const maxLabel = 256;

/** An item's runner, by the id the request gave it. */
type Runners = Map<string, () => void>;

const shownDecoder: Decoder<unknown> = {
  value: json => {
    const parsed: unknown = JSON.parse(json);
    const id = typeof parsed === "object" && parsed !== null ? (parsed as { readonly id?: unknown }).id : undefined;
    if (typeof id !== "string") {
      throw new TypeError("spar.showMenu answered without the chosen item's id.");
    }

    return id;
  },
  error: code => (code === "dismissed" ? undefined : unknownErrorCase),
};

export const menus: MenusApi = {
  show(at: MenuPoint, items: readonly MenuItem[], options?: CallOptions): Call<void, MenuErrors> {
    const runners: Runners = new Map();
    let request: string;
    try {
      request = menuRequest(at, items, runners);
    } catch (error) {
      const reason = error instanceof Error ? error.message : String(error);
      console.error(`Spar: spar.showMenu was not sent: ${reason}`);
      const refused: Outcome = {
        ok: false,
        error: { kind: "rejected", code: "invalid-request", execution: "notStarted", contract: "spar", command: "showMenu" },
      };
      return callOf<void, MenuErrors>(Promise.resolve(refused));
    }

    const shown = invokeOutcome("spar", "showMenu", request, shownDecoder, options);
    return callOf<void, MenuErrors>(shown.then(outcome => runChosen(outcome, runners)));
  },
};

/** Runs the item the host answered, and makes the call's value void. */
function runChosen(outcome: Outcome, runners: Runners): Outcome {
  if (!outcome.ok || !("value" in outcome)) {
    return outcome;
  }

  runners.get(outcome.value as string)?.();
  return { ok: true, value: undefined };
}

/** The request: the point and the items, each command item with an id of its own, its runner kept in `runners`. */
function menuRequest(at: MenuPoint, items: readonly MenuItem[], runners: Runners): string {
  const { x, y } = pointOf(at);
  if (!Array.isArray(items) || items.length === 0) {
    throw new TypeError("menus.show takes at least one item.");
  }

  const count = { items: 0 };
  const wire = items.map(item => wireItem(item, runners, count, false));
  return JSON.stringify({ x, y, items: wire });
}

function pointOf(at: MenuPoint): { readonly x: number; readonly y: number } {
  const point = typeof MouseEvent !== "undefined" && at instanceof MouseEvent ? { x: at.clientX, y: at.clientY } : at;
  if (typeof point !== "object" || point === null || !Number.isFinite(point.x) || !Number.isFinite(point.y)) {
    throw new TypeError("menus.show takes a mouse event or a point { x, y } of finite CSS pixels.");
  }

  return { x: point.x, y: point.y };
}

function wireItem(item: MenuItem, runners: Runners, count: { items: number }, inSubmenu: boolean): unknown {
  count.items += 1;
  if (count.items > maxItems) {
    throw new TypeError(`menus.show takes at most ${maxItems} items, a submenu's included.`);
  }

  if (item === "-") {
    return { separator: true };
  }

  if (isAction(item)) {
    const id = String(runners.size);
    runners.set(id, () => item.run());
    return command(id, item.label, item.shortcut, item.enabled, item.checked);
  }

  if (typeof item !== "object" || item === null || typeof item.label !== "string") {
    throw new TypeError("menus.show takes actions, items { label, run }, submenus { label, items } and \"-\".");
  }

  if ("items" in item) {
    return submenu(item, runners, count, inSubmenu);
  }

  if (typeof item.run !== "function") {
    throw new TypeError(`The menu item "${item.label}" has no run function.`);
  }

  const id = String(runners.size);
  const run = item.run;
  runners.set(id, () => runInline(item.label, run));
  return command(id, item.label, undefined, item.enabled !== false, item.checked === true);
}

function submenu(item: Submenu, runners: Runners, count: { items: number }, inSubmenu: boolean): unknown {
  if (inSubmenu) {
    throw new TypeError(`The submenu "${item.label}" is inside another submenu: menus go one level deep.`);
  }

  if (!Array.isArray(item.items) || item.items.length === 0) {
    throw new TypeError(`The submenu "${item.label}" has no items.`);
  }

  const items = item.items.map(entry => wireItem(entry, runners, count, true));
  return { label: checkedLabel(item.label), enabled: item.enabled !== false, items };
}

function command(id: string, label: string, shortcut: string | undefined, enabled: boolean, checked: boolean): unknown {
  const shown = { id, label: checkedLabel(label), enabled, checked };
  return shortcut === undefined ? shown : { ...shown, shortcut };
}

function checkedLabel(label: string): string {
  if (label.length === 0 || label.length > maxLabel) {
    throw new TypeError(`A menu item's label has 1 to ${maxLabel} characters: "${label.slice(0, 40)}".`);
  }

  return label;
}

/** Runs an inline item, logging a throw or a rejected promise with its label, as actions do with their ids. */
function runInline(label: string, run: () => unknown): void {
  try {
    const result = run();
    if (result instanceof Promise) {
      result.catch((error: unknown) => console.error(`Spar: the menu item "${label}" failed:`, error));
    }
  } catch (error) {
    console.error(`Spar: the menu item "${label}" failed:`, error);
  }
}
