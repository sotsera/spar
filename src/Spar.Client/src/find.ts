// Find in page (docs/app-model.md 6.8): the engine's own search, WebView2's find API or WebKitFindController, through
// the host commands `spar.find`, `findNext`, `findPrevious` and `findStop`. Every page can search with `find`; a window
// whose `Program.cs` sets `FindInPage()` also hears the host event `findBar` when its document opens, and from then on
// Ctrl+F opens the SDK's find bar, or calls the page's own handler (`find.onRequest`) instead.
// The bar is built with DOM calls and styled by `/spar.css` (vite/sdkStyle.ts, `--spar-find-*` variables): a field,
// the active match and the count, previous, next and close. Enter and Shift+Enter move through the matches, Escape
// closes it and gives the focus back. The count is drawn by CSS generated content, which the engine's search does not
// match, so searching for "of" does not find the bar.
import { hasActionFor } from "./actions.js";
import { unknownErrorCase, type Connection, type Decoder } from "./connection.js";
import { callOf, type Call, type CallOptions, type Outcome } from "./results.js";
import { invoke, invokeOutcome } from "./sdk.js";

/** The matches of a search: how many, and the active one's 1-based index (0 when there is none). */
export interface FindMatches {
  readonly count: number;
  readonly index: number;
}

/** The declared errors of `find`: a page whose host has no find in page (a browser, in tests). */
export interface FindErrors {
  readonly unavailable: { readonly reason: string };
}

/** A search's options: case-insensitive unless `matchCase`. */
export interface FindOptions extends CallOptions {
  readonly matchCase?: boolean;
}

/** The find bar's texts, for screen readers and its count; English by default. */
export interface FindLabels {
  readonly field: string;
  readonly previous: string;
  readonly next: string;
  readonly close: string;
  readonly noMatches: string;
  readonly matches: (index: number, count: number) => string;
}

/** Find in page: the engine highlights the matches and scrolls to the active one. */
export interface FindApi {
  /** Highlights every match of `text` and makes the first active; resolves with their count. An empty text clears them. */
  start(text: string, options?: FindOptions): Call<number, FindErrors>;
  /** Makes the next match active, from the last to the first. */
  next(options?: CallOptions): Call<FindMatches, FindErrors>;
  /** Makes the previous match active, from the first to the last. */
  previous(options?: CallOptions): Call<FindMatches, FindErrors>;
  /** Clears the highlights. */
  stop(options?: CallOptions): Call<void, FindErrors>;
  /** The matches as the last answer had them. */
  matches(): FindMatches;
  /** Calls `handler` with the matches after each answer; returns a function that removes it. */
  onChange(handler: (matches: FindMatches) => void): () => void;
  /**
   * Handles Ctrl+F in a window with `FindInPage()` instead of the SDK's bar, for an app that draws its own; returns a
   * function that removes it, after which the SDK's bar opens again.
   */
  onRequest(handler: () => void): () => void;
  /** Opens the SDK's find bar, as Ctrl+F does, or focuses its field when it is open. */
  openBar(): void;
  /** Replaces some of the bar's texts. */
  setLabels(labels: Partial<FindLabels>): void;
}

const barEvent = "findBar";

const noMatches: FindMatches = { count: 0, index: 0 };

let current: FindMatches = noMatches;

/** Each start or stop begins a new search; an answer to an older one changes nothing. */
let search = 0;

let labels: FindLabels = {
  field: "Find in page",
  previous: "Previous match",
  next: "Next match",
  close: "Close find bar",
  noMatches: "No matches",
  matches: (index, count) => `${index} of ${count}`,
};

const changeHandlers = new Set<(matches: FindMatches) => void>();

const requestHandlers = new Set<() => void>();

let bar: FindBar | undefined;

/** The matches from the host's `{ count, index }`; anything else is a protocol error. */
function readMatches(json: string): FindMatches {
  const value = JSON.parse(json) as { readonly count?: unknown; readonly index?: unknown };
  const count = value.count;
  const index = value.index;
  if (typeof count !== "number" || typeof index !== "number" || !Number.isInteger(count) || !Number.isInteger(index)) {
    throw new TypeError("The host's find answer is not { count, index }.");
  }

  return { count, index };
}

/** The declared error `unavailable`, with its reason. */
function findError(code: string, payload: Readonly<Record<string, unknown>>): unknown {
  return code === "unavailable" && typeof payload["reason"] === "string" ? { reason: payload["reason"] } : unknownErrorCase;
}

/** Takes an answer of search `of` as the current matches, and tells the handlers. */
function update(of: number, matches: FindMatches): void {
  if (of !== search) {
    return;
  }

  current = matches;
  for (const handler of [...changeHandlers]) {
    try {
      handler(matches);
    } catch (error) {
      console.error("Spar: a find.onChange handler threw", error);
    }
  }
}

const matchesDecoder: Decoder<FindMatches> = { value: readMatches, error: findError };

/**
 * The engine searches the text inside form fields too (WebView2), so while the SDK's bar is open its own field holds
 * matches. The bar is the body's first child, so those are the first matches in the page's order: they are left out
 * of the count and the index, and a move that lands on one moves on.
 */
interface Search {
  readonly of: number;
  /** The matches inside the bar's own field when the search started. */
  readonly own: number;
}

let started: Search = { of: 0, own: 0 };

/** The search the page made last: answers to an older one change nothing and move nothing. */
function searchNow(): number {
  return search;
}

/** The engine's matches without the bar's own. */
function withoutOwn(raw: FindMatches, own: number): FindMatches {
  if (own === 0) {
    return raw;
  }

  const count = Math.max(0, raw.count - own);
  return { count, index: count === 0 || raw.index <= own ? 0 : raw.index - own };
}

/** Whether the engine's active match is one of the bar's own while the page has others. */
function onOwn(raw: FindMatches, own: number): boolean {
  return own > 0 && raw.count > own && raw.index <= own;
}

/** Whether a move of the search the page made last landed on one of the bar's own matches, which it moves past. */
function landsOnOwn(outcome: Outcome, search: Search): boolean {
  return outcome.ok && "value" in outcome && search.of === searchNow() && onOwn(outcome.value as FindMatches, search.own);
}

/** A move, repeated while it lands on the bar's own matches (at most once per own match). */
async function move(
  command: "findNext" | "findPrevious",
  search: Search,
  options: CallOptions | undefined,
  first: Promise<Outcome> = invokeOutcome("spar", command, "{}", matchesDecoder as Decoder<unknown>, options),
): Promise<Outcome> {
  let outcome = await first;
  for (let step = 0; step < search.own && landsOnOwn(outcome, search); step++) {
    outcome = await invokeOutcome("spar", command, "{}", matchesDecoder as Decoder<unknown>, options);
  }

  if (!outcome.ok || !("value" in outcome)) {
    return outcome;
  }

  const matches = withoutOwn(outcome.value as FindMatches, search.own);
  update(search.of, matches);
  return { ok: true, value: matches };
}

async function startSearch(first: Promise<Outcome>, search: Search): Promise<Outcome> {
  const outcome = await first;
  if (!outcome.ok || !("value" in outcome)) {
    return outcome;
  }

  const raw = outcome.value as FindMatches;
  // A search the page has replaced since moves nothing: its move would move the newer search's active match.
  if (search.of === searchNow() && onOwn(raw, search.own)) {
    const moved = await move("findNext", search, undefined);
    return moved.ok && "value" in moved ? { ok: true, value: (moved.value as FindMatches).count } : moved;
  }

  const matches = withoutOwn(raw, search.own);
  update(search.of, matches);
  return { ok: true, value: matches.count };
}

/** Find in page. */
export const find: FindApi = {
  start(text: string, options?: FindOptions): Call<number, FindErrors> {
    if (typeof text !== "string") {
      throw new TypeError("find.start takes the text to find.");
    }

    search += 1;
    started = { of: search, own: bar?.ownMatches(text, options?.matchCase === true) ?? 0 };
    const request = JSON.stringify({ text, matchCase: options?.matchCase === true });
    const first = invokeOutcome("spar", "find", request, matchesDecoder as Decoder<unknown>, options);
    return callOf<number, FindErrors>(startSearch(first, started));
  },

  next(options?: CallOptions): Call<FindMatches, FindErrors> {
    const first = invokeOutcome("spar", "findNext", "{}", matchesDecoder as Decoder<unknown>, options);
    return callOf<FindMatches, FindErrors>(move("findNext", started, options, first));
  },

  previous(options?: CallOptions): Call<FindMatches, FindErrors> {
    const first = invokeOutcome("spar", "findPrevious", "{}", matchesDecoder as Decoder<unknown>, options);
    return callOf<FindMatches, FindErrors>(move("findPrevious", started, options, first));
  },

  stop(options?: CallOptions): Call<void, FindErrors> {
    search += 1;
    started = { of: search, own: 0 };
    update(search, noMatches);
    const decoder: Decoder<void> = { value: () => undefined, error: findError };
    return invoke<void, FindErrors>("spar", "findStop", () => "{}", decoder, options);
  },

  matches: () => current,

  onChange(handler: (matches: FindMatches) => void): () => void {
    if (typeof handler !== "function") {
      throw new TypeError("find.onChange takes a function, called with the matches after each answer.");
    }

    const registered = (matches: FindMatches): void => handler(matches);
    changeHandlers.add(registered);
    return () => {
      changeHandlers.delete(registered);
    };
  },

  onRequest(handler: () => void): () => void {
    if (typeof handler !== "function") {
      throw new TypeError("find.onRequest takes a function, called on Ctrl+F instead of opening the SDK's find bar.");
    }

    const registered = (): void => handler();
    requestHandlers.add(registered);
    return () => {
      requestHandlers.delete(registered);
    };
  },

  openBar(): void {
    // A page that replaced its body took the bar with it: a new one is made.
    if (bar === undefined || !bar.isConnected) {
      bar?.dispose();
      bar = new FindBar();
    }

    bar.open();
  },

  setLabels(next: Partial<FindLabels>): void {
    labels = { ...labels, ...next };
    bar?.label();
  },
};

/** @internal Listens on a new connection for the host's `findBar`; a new document starts with no search. */
export function listenForFind(connection: Connection): void {
  current = noMatches;
  search += 1;
  connection.onEvent(barEvent, () => enableFindKey());
}

let keyEnabled = false;

/** @internal From the window's `findBar` event on: Ctrl+F opens the bar, or the page's own handler. */
export function enableFindKey(): void {
  if (keyEnabled) {
    return;
  }

  keyEnabled = true;
  globalThis.addEventListener("keydown", onFindKey, true);
}

function onFindKey(event: KeyboardEvent): void {
  const isFind = event.ctrlKey && !event.altKey && !event.metaKey && event.key.toLowerCase() === "f";
  // An app's own action on Ctrl+F comes first: the actions' listener runs it.
  if (!isFind || event.defaultPrevented || hasActionFor(event)) {
    return;
  }

  event.preventDefault();
  if (requestHandlers.size > 0) {
    for (const handler of [...requestHandlers]) {
      try {
        handler();
      } catch (error) {
        console.error("Spar: a find.onRequest handler threw", error);
      }
    }

    return;
  }

  find.openBar();
}

const iconPaths = {
  previous: "M1 7l4-4 4 4",
  next: "M1 3l4 4 4-4",
  close: "M1 1l8 8 M9 1l-8 8",
} as const;

type BarButton = keyof typeof iconPaths;

const svgNamespace = "http://www.w3.org/2000/svg";

/** The keys that move the field's caret without typing. */
const navigationKeys = new Set(["ArrowLeft", "ArrowRight", "Home", "End"]);

/** The SDK's find bar: made on first use, appended to the body, hidden while closed. */
class FindBar {
  readonly #root: HTMLElement;
  readonly #field: HTMLInputElement;
  readonly #count: HTMLElement;
  readonly #buttons: Record<BarButton, HTMLButtonElement>;
  #returnFocus: Element | null = null;
  readonly #stopShowing: () => void;
  /** The caret as the user left it in the field; the engine moves the field's own selection to a match there (WebKit). */
  #caret: [number, number] = [0, 0];
  /** The find calls of the bar not answered yet. */
  #inFlight = 0;
  /** The bar's latest search, answered once its own move past the field's matches is done too. */
  #searching: PromiseLike<unknown> = Promise.resolve();

  constructor() {
    const root = document.createElement("div");
    root.setAttribute("data-spar-find", "");
    root.setAttribute("role", "search");
    root.hidden = true;

    const field = document.createElement("input");
    field.type = "text";
    field.setAttribute("data-spar-find-field", "");
    field.setAttribute("spellcheck", "false");
    field.setAttribute("autocomplete", "off");

    const count = document.createElement("span");
    count.setAttribute("data-spar-find-count", "");
    count.setAttribute("role", "status");

    this.#buttons = {
      previous: this.#button("previous"),
      next: this.#button("next"),
      close: this.#button("close"),
    };
    root.append(field, count, this.#buttons.previous, this.#buttons.next, this.#buttons.close);

    field.addEventListener("input", () => {
      this.#noteCaret();
      this.#search();
    });
    field.addEventListener("pointerup", () => this.#noteCaret());
    field.addEventListener("keyup", event => {
      if (navigationKeys.has(event.key)) {
        this.#noteCaret();
      }
    });
    root.addEventListener("keydown", event => this.#onKey(event));
    this.#buttons.previous.addEventListener("click", () => this.#move("previous"));
    this.#buttons.next.addEventListener("click", () => this.#move("next"));
    this.#buttons.close.addEventListener("click", () => this.close());
    this.#stopShowing = find.onChange(matches => this.#show(matches));
    globalThis.addEventListener("keydown", this.#reclaim, true);

    this.#root = root;
    this.#field = field;
    this.#count = count;
    this.label();
    // First in the body, so the field's own matches are the first in the page's order (see `withoutOwn`).
    document.body.prepend(root);
  }

  /** The bar left the document with the body that held it: it stops following the matches. */
  dispose(): void {
    this.#stopShowing();
    globalThis.removeEventListener("keydown", this.#reclaim, true);
  }

  /**
   * The matches of `text` the engine finds in the bar's own field while it is open: the times it occurs in the field's
   * value, side by side, as the engine counts them.
   */
  ownMatches(text: string, matchCase: boolean): number {
    const value = this.#field.value;
    if (this.#root.hidden || text === "" || value === "") {
      return 0;
    }

    const haystack = matchCase ? value : value.toLowerCase();
    const needle = matchCase ? text : text.toLowerCase();
    let count = 0;
    for (let at = haystack.indexOf(needle); at >= 0; at = haystack.indexOf(needle, at + needle.length)) {
      count += 1;
    }

    return count;
  }

  get isConnected(): boolean {
    return this.#root.isConnected;
  }

  open(): void {
    if (this.#root.hidden) {
      this.#returnFocus = document.activeElement;
      this.#root.hidden = false;
    }

    this.#field.focus();
    this.#field.select();
    this.#noteCaret();
    if (this.#field.value !== "") {
      this.#search();
    }
  }

  close(): void {
    if (this.#root.hidden) {
      return;
    }

    this.#root.hidden = true;
    void find.stop();
    if (this.#returnFocus instanceof HTMLElement && this.#returnFocus.isConnected) {
      this.#returnFocus.focus();
    }

    this.#returnFocus = null;
  }

  /** Puts the current labels on the field, the buttons and the count. */
  label(): void {
    this.#root.setAttribute("aria-label", labels.field);
    this.#field.setAttribute("aria-label", labels.field);
    this.#buttons.previous.setAttribute("aria-label", labels.previous);
    this.#buttons.next.setAttribute("aria-label", labels.next);
    this.#buttons.close.setAttribute("aria-label", labels.close);
    this.#show(current);
  }

  #search(): void {
    const call = find.start(this.#field.value);
    this.#searching = call;
    this.#keepFocus(call);
  }

  /**
   * A move from the bar. A selection the engine did not make, the caret the bar gives back to its field included, is
   * where WebView2 starts its next move: every Enter landed on the page's first match again. The field gives up its
   * focus and the selection is cleared, so the move goes on from the active match, and the focus comes back once
   * answered.
   */
  #move(direction: "next" | "previous"): void {
    const had = document.activeElement;

    // A move waits for the search typed last: sent before it was answered, the move went to the older search and the
    // newer answer then put the active match back on the first (Enter right after typing; M3's second CI run). The
    // field gives up its focus and selection only then: the search's own answer gives them back to the field first.
    const go = (): PromiseLike<unknown> => {
      if (document.activeElement === this.#field) {
        this.#field.blur();
      }

      document.getSelection()?.removeAllRanges();
      return direction === "next" ? find.next() : find.previous();
    };
    this.#keepFocus(Promise.resolve(this.#searching).then(go, go), had);
  }

  /**
   * The engine takes the focus when its active match moves (WebView2 put it on the body), so once the call is answered
   * the bar gives it back to the control of its own that `had` it, with the caret where the user left it.
   */
  #keepFocus(
    call: PromiseLike<unknown>,
    had: Element | null = document.activeElement,
  ): void {
    this.#inFlight += 1;
    void call.then(() => {
      this.#inFlight -= 1;
      if (this.#root.hidden || !(had instanceof HTMLElement) || !this.#root.contains(had)) {
        return;
      }

      // Still focused, the field may have lost the page's selection to the match (WebKit): typing went nowhere until
      // the selection was its own again.
      if (document.activeElement === had) {
        if (had === this.#field) {
          this.#field.setSelectionRange(...this.#caret);
        }

        return;
      }

      had.focus({ preventScroll: true });
      if (had === this.#field) {
        this.#field.setSelectionRange(...this.#caret);
      }
    });
  }

  /**
   * The engine takes the focus from the field to its active match (WebKit at each search, WebView2 at each move), so a
   * key typed before the bar gives it back would be lost. While the bar is open and the focus is on the page's body, a
   * key without Ctrl, Alt or Meta brings the focus back to the field first: a character then goes into it, and Enter
   * and Escape do what they do there.
   */
  readonly #reclaim = (event: KeyboardEvent): void => {
    const active = document.activeElement;
    if (!this.#root.hidden && active === this.#field && this.#inFlight > 0 && event.key.length === 1) {
      // The engine may have the page's selection on a match while its answer is out (WebKit): the key would go
      // nowhere, so the field takes its selection back first, at the user's caret.
      this.#field.setSelectionRange(...this.#caret);
      return;
    }

    const onBody = active === null || active === document.body || active === document.documentElement;
    if (this.#root.hidden || !onBody || event.ctrlKey || event.altKey || event.metaKey) {
      return;
    }

    const end = this.#field.value.length;
    this.#field.focus({ preventScroll: true });
    this.#field.setSelectionRange(end, end);
    this.#noteCaret();
    if (event.key === "Enter" || event.key === "Escape") {
      event.preventDefault();
      this.#onKey(new KeyboardEvent("keydown", { key: event.key, shiftKey: event.shiftKey }), true);
    }
  };

  #noteCaret(): void {
    this.#caret = [this.#field.selectionStart ?? 0, this.#field.selectionEnd ?? 0];
  }

  #onKey(event: KeyboardEvent, fromPage = false): void {
    if (event.key === "Escape") {
      event.preventDefault();
      this.close();
      return;
    }

    if (event.key === "Enter" && (fromPage || event.target === this.#field)) {
      event.preventDefault();
      this.#move(event.shiftKey ? "previous" : "next");
    }
  }

  /** The count, drawn by CSS from `data-spar-find-status`, and the same text for screen readers. */
  #show(matches: FindMatches): void {
    const text = this.#field.value === ""
      ? ""
      : matches.count === 0
        ? labels.noMatches
        : labels.matches(matches.index, matches.count);
    this.#count.setAttribute("data-spar-find-status", text);
    if (text === "") {
      this.#count.removeAttribute("aria-label");
    } else {
      this.#count.setAttribute("aria-label", text);
    }
    this.#buttons.previous.disabled = matches.count === 0;
    this.#buttons.next.disabled = matches.count === 0;
  }

  #button(name: BarButton): HTMLButtonElement {
    const button = document.createElement("button");
    button.type = "button";
    button.setAttribute("data-spar-find-button", name);

    const svg = document.createElementNS(svgNamespace, "svg");
    svg.setAttribute("viewBox", "0 0 10 10");
    svg.setAttribute("width", "10");
    svg.setAttribute("height", "10");
    svg.setAttribute("aria-hidden", "true");
    const path = document.createElementNS(svgNamespace, "path");
    path.setAttribute("d", iconPaths[name]);
    path.setAttribute("fill", "none");
    path.setAttribute("stroke", "currentColor");
    path.setAttribute("stroke-width", "1.2");
    svg.append(path);
    button.append(svg);
    return button;
  }
}
