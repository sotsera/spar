/// <reference lib="esnext.disposable" preserve="true" />
// Actions (docs/app-model.md 6.4; decision "M3e's decide-first questions", item 3): an action is declared once, with
// a label, an optional shortcut and what it runs, and menus reference the action object itself, never a string, so a
// duplicate id (TS1117) or a misspelled action (TS2551) fails `tsc`. The SDK runs an action's shortcut from one
// `keydown` listener in the page while the window has the focus:
// - a shortcut is "Ctrl+Shift+K" or `{ windows, linux, default }`, resolved for the OS the page runs on;
// - in a text field the plain editing keys (Ctrl+C, V, X, Z, Y, A, Ctrl+Shift+Z) and keys without Ctrl or Alt stay
//   with the field; function keys and Ctrl or Alt shortcuts still run;
// - a key the page already handled (`defaultPrevented`) and a held key's repeats run nothing;
// - scoped actions (`actions.scoped`, disposed with their view) come before app-wide ones while they live, the newest
//   first, and Development builds log which one a key ran when it shadowed another.
import { isWebKitHost } from "./webkit.js";

/** A shortcut, the same on every OS, or one per OS: `default` where the OS has none of its own. */
export type Shortcut = string | { readonly windows?: string; readonly linux?: string; readonly default?: string };

/** What an action is: its label in menus, its optional shortcut, and what it runs. */
export interface ActionSpec {
  readonly label: string;
  readonly shortcut?: Shortcut;
  /** Runs the action; what it returns is ignored, and a promise that rejects is logged. */
  readonly run: () => unknown;
  /** Whether it can run now; a disabled action's shortcut runs nothing and its menu item is greyed. */
  readonly enabled?: () => boolean;
  /** Whether its menu item shows a check mark now. */
  readonly checked?: () => boolean;
}

/** An action as `define` and `scoped` return it: what menus take. */
export interface Action {
  readonly id: string;
  readonly label: string;
  /** The shortcut on this OS, as menus and tooltips show it ("Ctrl+Shift+Z"), or undefined. */
  readonly shortcut: string | undefined;
  /** Whether it can run now. */
  readonly enabled: boolean;
  /** Whether its menu item shows a check mark now. */
  readonly checked: boolean;
  /** Runs it, as its shortcut or a menu does; nothing when it is disabled. */
  run(): void;
}

/** The actions of one `define` or `scoped` call, by id. */
export type Actions<T> = { readonly [K in keyof T]: Action };

/** Scoped actions: their shortcuts come first while they live; `dispose` ends them, as `using` does. */
export type ScopedActions<T> = Actions<T> & Disposable & { dispose(): void };

/** The OS the page runs on, as shortcuts resolve: the host's, or the browser's in development and tests. */
export type ActionPlatform = "windows" | "linux";

/** The page's actions. */
export interface ActionsApi {
  /**
   * Declares app-wide actions. An id already declared, or a shortcut another app-wide action has on this OS, throws
   * at once, naming both; a shortcut that cannot be parsed throws, naming the action.
   */
  define<const T extends Record<string, ActionSpec>>(specs: T): Actions<T>;
  /** Declares actions for one view: their shortcuts come first until `dispose`. */
  scoped<const T extends Record<string, ActionSpec>>(specs: T): ScopedActions<T>;
  /** The OS shortcuts resolve for. */
  readonly platform: ActionPlatform;
}

/** A parsed shortcut: its modifiers and its key, as the event gives them. */
interface Combination {
  readonly ctrl: boolean;
  readonly shift: boolean;
  readonly alt: boolean;
  /** The key: a lower-case letter, a digit, a punctuation character, or a `KeyboardEvent.key` name ("F2", "Enter"). */
  readonly key: string;
  /** How menus show it. */
  readonly text: string;
}

const brand = Symbol("spar.action");

/** An action the SDK made: its spec, its id and its parsed shortcut. */
class ActionEntry implements Action {
  readonly [brand] = true;
  readonly id: string;
  readonly label: string;
  readonly combination: Combination | undefined;
  readonly #spec: ActionSpec;

  constructor(id: string, spec: ActionSpec) {
    this.id = id;
    this.label = spec.label;
    this.#spec = spec;
    this.combination = spec.shortcut === undefined ? undefined : parseShortcut(resolve(spec.shortcut), id);
  }

  get shortcut(): string | undefined {
    return this.combination?.text;
  }

  get enabled(): boolean {
    return this.#spec.enabled?.() ?? true;
  }

  get checked(): boolean {
    return this.#spec.checked?.() ?? false;
  }

  run(): void {
    if (!this.enabled) {
      return;
    }

    try {
      const running = this.#spec.run();
      if (running instanceof Promise) {
        running.catch((error: unknown) => console.error(`Spar: the action "${this.id}" failed`, error));
      }
    } catch (error) {
      console.error(`Spar: the action "${this.id}" failed`, error);
    }
  }
}

/** @internal Whether a value is an action the SDK made, rather than a menu's inline item. */
export function isAction(value: unknown): value is Action {
  return typeof value === "object" && value !== null && brand in value;
}

const appWide = new Map<string, ActionEntry>();
const scopes: ActionEntry[][] = [];
let platformOverride: ActionPlatform | undefined;
let listening = false;

export const actions: ActionsApi = {
  define<const T extends Record<string, ActionSpec>>(specs: T): Actions<T> {
    const made = make(specs);
    for (const entry of made) {
      const existing = appWide.get(entry.id);
      if (existing !== undefined) {
        throw new Error(`Spar: the action "${entry.id}" ("${entry.label}") is declared twice; the first is "${existing.label}".`);
      }

      const clash = entry.combination === undefined ? undefined : [...appWide.values()].find(other => same(other.combination, entry.combination));
      if (clash !== undefined) {
        throw new Error(`Spar: the shortcut ${entry.shortcut} of the action "${entry.id}" is already the action "${clash.id}"'s on ${platform()}.`);
      }

      appWide.set(entry.id, entry);
    }

    listen();
    return byId(made) as Actions<T>;
  },

  scoped<const T extends Record<string, ActionSpec>>(specs: T): ScopedActions<T> {
    const made = make(specs);
    scopes.push(made);
    listen();
    const dispose = (): void => {
      const index = scopes.indexOf(made);
      if (index >= 0) {
        scopes.splice(index, 1);
      }
    };

    // `using` needs Symbol.dispose, which an older engine may lack: there the scope ends by dispose() alone.
    const scoped = Object.assign(byId(made), { dispose });
    if (typeof Symbol.dispose === "symbol") {
      Object.assign(scoped, { [Symbol.dispose]: dispose });
    }

    return scoped as ScopedActions<T>;
  },

  get platform(): ActionPlatform {
    return platform();
  },
};

/** @internal Whether an action, scoped or app-wide, takes this key now: the find bar's Ctrl+F yields to it. */
export function hasActionFor(event: KeyboardEvent): boolean {
  return matching(event) !== undefined;
}

/** @internal For tests: the OS shortcuts resolve for, or undefined to detect it again. */
export function setActionPlatform(value: ActionPlatform | undefined): void {
  platformOverride = value;
}

/** @internal For tests: forgets every action. */
export function resetActions(): void {
  appWide.clear();
  scopes.length = 0;
}

function make(specs: Record<string, ActionSpec>): ActionEntry[] {
  return Object.entries(specs).map(([id, spec]) => new ActionEntry(id, spec));
}

function byId(made: readonly ActionEntry[]): Record<string, Action> {
  const result: Record<string, Action> = {};
  for (const entry of made) {
    result[entry.id] = entry;
  }

  return result;
}

function platform(): ActionPlatform {
  if (platformOverride !== undefined) {
    return platformOverride;
  }

  if (isWebKitHost()) {
    return "linux";
  }

  const webview = (globalThis as { readonly chrome?: { readonly webview?: unknown } }).chrome?.webview;
  if (webview !== undefined) {
    return "windows";
  }

  const agent = (globalThis as { readonly navigator?: { readonly userAgent?: string } }).navigator?.userAgent ?? "";
  return agent.includes("Windows") ? "windows" : "linux";
}

function resolve(shortcut: Shortcut): string | undefined {
  if (typeof shortcut === "string") {
    return shortcut;
  }

  return shortcut[platform()] ?? shortcut.default;
}

// ---- Shortcuts -----------------------------------------------------------------------------------------------

/** Key names a shortcut may use beyond single characters, as `KeyboardEvent.key` gives them. */
const namedKeys = new Map<string, string>([
  ["enter", "Enter"],
  ["escape", "Escape"],
  ["esc", "Escape"],
  ["tab", "Tab"],
  ["space", " "],
  ["backspace", "Backspace"],
  ["delete", "Delete"],
  ["del", "Delete"],
  ["insert", "Insert"],
  ["home", "Home"],
  ["end", "End"],
  ["pageup", "PageUp"],
  ["pagedown", "PageDown"],
  ["arrowup", "ArrowUp"],
  ["arrowdown", "ArrowDown"],
  ["arrowleft", "ArrowLeft"],
  ["arrowright", "ArrowRight"],
  ["up", "ArrowUp"],
  ["down", "ArrowDown"],
  ["left", "ArrowLeft"],
  ["right", "ArrowRight"],
  ["plus", "+"],
]);

/** How menus show a named key: "Space", not " ". */
const keyText = new Map<string, string>([[" ", "Space"], ["ArrowUp", "Up"], ["ArrowDown", "Down"], ["ArrowLeft", "Left"], ["ArrowRight", "Right"]]);

function parseShortcut(text: string | undefined, id: string): Combination | undefined {
  if (text === undefined) {
    return undefined;
  }

  const parts = text.split("+").map(part => part.trim());
  // "Ctrl++" names the plus key: the last part is empty after the split.
  if (parts.length > 1 && parts[parts.length - 1] === "" && parts[parts.length - 2] === "") {
    parts.splice(parts.length - 2, 2, "+");
  }

  let ctrl = false;
  let shift = false;
  let alt = false;
  for (const modifier of parts.slice(0, -1)) {
    switch (modifier.toLowerCase()) {
      case "ctrl":
      case "control":
        ctrl = true;
        break;
      case "shift":
        shift = true;
        break;
      case "alt":
        alt = true;
        break;
      default:
        throw new Error(`Spar: the action "${id}" has the shortcut "${text}": "${modifier}" is not Ctrl, Shift or Alt.`);
    }
  }

  const key = parseKey(parts[parts.length - 1] ?? "");
  if (key === undefined) {
    throw new Error(`Spar: the action "${id}" has the shortcut "${text}", whose key is not one Spar knows.`);
  }

  const shown = keyText.get(key) ?? (key.length === 1 ? key.toUpperCase() : key);
  const modifiers = [ctrl ? "Ctrl" : "", shift ? "Shift" : "", alt ? "Alt" : ""].filter(part => part !== "");
  return { ctrl, shift, alt, key, text: [...modifiers, shown].join("+") };
}

function parseKey(text: string): string | undefined {
  if (text.length === 1) {
    return text.toLowerCase();
  }

  const lower = text.toLowerCase();
  const named = namedKeys.get(lower);
  if (named !== undefined) {
    return named;
  }

  return /^f([1-9]|1[0-9]|2[0-4])$/.test(lower) ? lower.toUpperCase() : undefined;
}

function same(a: Combination | undefined, b: Combination | undefined): boolean {
  return a !== undefined && b !== undefined && a.ctrl === b.ctrl && a.shift === b.shift && a.alt === b.alt && a.key === b.key;
}

/** Whether the event is this combination: the modifiers exactly, and the key typed or, for a letter or digit, its place. */
function matches(event: KeyboardEvent, combination: Combination): boolean {
  if (event.ctrlKey !== combination.ctrl || event.altKey !== combination.alt || event.metaKey) {
    return false;
  }

  const key = combination.key;
  if (/^[a-z]$/.test(key)) {
    if (event.shiftKey !== combination.shift) {
      return false;
    }

    // The letter typed, or on a layout without Latin letters (Russian, Greek) the key at its place.
    const typed = event.key.toLowerCase();
    return typed === key || (!/^[a-z]$/.test(typed) && event.code === `Key${key.toUpperCase()}`);
  }

  if (/^[0-9]$/.test(key)) {
    return event.shiftKey === combination.shift && (event.key === key || event.code === `Digit${key}`);
  }

  if (key.length === 1) {
    // Punctuation: the character itself, whichever Shift it took to type it (Ctrl+Plus is Ctrl+Shift+= on many layouts).
    return event.key === key && (combination.shift ? event.shiftKey : true);
  }

  return event.shiftKey === combination.shift && event.key === key;
}

// ---- The listener --------------------------------------------------------------------------------------------

function listen(): void {
  if (listening || typeof globalThis.addEventListener !== "function") {
    return;
  }

  listening = true;
  globalThis.addEventListener("keydown", onKey, true);
}

/** The action a key runs now: the newest scope's first, then the app-wide ones; with the ones it shadowed. */
function matching(event: KeyboardEvent): { readonly entry: ActionEntry; readonly shadowed: readonly ActionEntry[] } | undefined {
  if (event.defaultPrevented || event.repeat || staysWithField(event)) {
    return undefined;
  }

  const candidates: ActionEntry[] = [];
  for (let index = scopes.length - 1; index >= 0; index--) {
    candidates.push(...scopes[index]!.filter(entry => entry.combination !== undefined && matches(event, entry.combination)));
  }

  candidates.push(...[...appWide.values()].filter(entry => entry.combination !== undefined && matches(event, entry.combination)));
  const [entry, ...shadowed] = candidates;
  return entry === undefined ? undefined : { entry, shadowed };
}

function onKey(event: KeyboardEvent): void {
  const found = matching(event);
  if (found === undefined) {
    return;
  }

  event.preventDefault();
  if (found.shadowed.length > 0 && import.meta.env?.DEV === true) {
    console.info(`Spar: ${found.entry.shortcut} ran "${found.entry.id}", which shadows ${found.shadowed.map(other => `"${other.id}"`).join(", ")}.`);
  }

  found.entry.run();
}

/** The editing keys a text field keeps: Ctrl+C, V, X, Z, Y, A and Ctrl+Shift+Z. */
const editingLetters = new Set(["c", "v", "x", "z", "y", "a"]);

/** Whether the key stays with the text field the user types in. */
function staysWithField(event: KeyboardEvent): boolean {
  if (!isTextField(event.target)) {
    return false;
  }

  if (/^F([1-9]|1[0-9]|2[0-4])$/.test(event.key)) {
    return false;
  }

  if (!event.ctrlKey && !event.altKey) {
    return true;
  }

  const letter = event.key.toLowerCase();
  return event.ctrlKey && !event.altKey && editingLetters.has(letter) && (!event.shiftKey || letter === "z");
}

function isTextField(target: EventTarget | null): boolean {
  const element = target as { readonly tagName?: string; readonly type?: string; readonly isContentEditable?: boolean } | null;
  if (element === null || typeof element !== "object") {
    return false;
  }

  if (element.isContentEditable === true || element.tagName === "TEXTAREA") {
    return true;
  }

  if (element.tagName !== "INPUT") {
    return false;
  }

  return !["button", "checkbox", "radio", "submit", "reset", "file", "image", "range", "color"].includes(element.type ?? "text");
}
