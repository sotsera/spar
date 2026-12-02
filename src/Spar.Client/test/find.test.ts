// @vitest-environment happy-dom
// Find in page (docs/app-model.md 6.8): `find.start`, `next`, `previous` and `stop` are the host's own `spar.find`,
// `findNext`, `findPrevious` and `findStop`, answered with `{ count, index }`; an answer to a search the page has since
// replaced changes nothing. A window with `FindInPage()` sends `findBar` when its document opens, and from then on
// Ctrl+F opens the SDK's bar (or calls `find.onRequest`'s handler instead). The key listener is the module's, so the
// test without the event runs first.
import { afterEach, describe, expect, test, vi } from "vitest";
import { find, type FindMatches } from "../src/find.js";
import { connectSpar } from "../src/sdk.js";
import { createFakeSpar } from "../src/testing.js";
import { FakeHost } from "./fakeHost.js";

afterEach(() => {
  vi.restoreAllMocks();
});

function connected(): FakeHost {
  const host = new FakeHost();
  connectSpar(host, "0123456789abcdef");
  host.open();
  return host;
}

/** The calls the page sent to the host's own contract, by command. */
function hostCalls(host: FakeHost, command: string): { readonly id: number; readonly payload: unknown }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === command)
    .map(message => ({ id: message.id!, payload: JSON.parse(message.payload) as unknown }));
}

function answer(host: FakeHost, id: number, matches: FindMatches): void {
  host.deliver({ type: "result", id, ok: true, payload: JSON.stringify(matches) });
}

function ctrlF(): KeyboardEvent {
  const event = new KeyboardEvent("keydown", { key: "f", ctrlKey: true, bubbles: true, cancelable: true });
  document.body.dispatchEvent(event);
  return event;
}

function bar(): HTMLElement | null {
  return document.querySelector<HTMLElement>("[data-spar-find]");
}

function status(): string | null {
  return document.querySelector("[data-spar-find-count]")!.getAttribute("data-spar-find-status");
}

describe("find", () => {
  test("without the window's findBar event, Ctrl+F is the page's own", () => {
    connected();

    const event = ctrlF();

    expect(event.defaultPrevented).toBe(false);
    expect(bar()).toBeNull();
  });

  test("start sends the text and the case to spar.find and resolves with the count; the matches reach onChange", async () => {
    const host = connected();
    const seen: FindMatches[] = [];
    const stop = find.onChange(matches => seen.push(matches));

    const call = find.start("needle", { matchCase: true });
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(1));
    answer(host, hostCalls(host, "find")[0]!.id, { count: 8, index: 1 });
    const count = await call.unwrap();
    const next = find.next();
    await vi.waitFor(() => expect(hostCalls(host, "findNext")).toHaveLength(1));
    answer(host, hostCalls(host, "findNext")[0]!.id, { count: 8, index: 2 });
    const moved = await next.unwrap();
    stop();

    expect(hostCalls(host, "find")[0]!.payload).toEqual({ text: "needle", matchCase: true });
    expect(count).toBe(8);
    expect(moved).toEqual({ count: 8, index: 2 });
    expect(find.matches()).toEqual({ count: 8, index: 2 });
    expect(seen).toEqual([{ count: 8, index: 1 }, { count: 8, index: 2 }]);
  });

  test("an answer to a search the page has since replaced changes nothing, and stop clears the matches", async () => {
    const host = connected();

    const first = find.start("nee");
    const second = find.start("needle");
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(2));
    const [older, newer] = hostCalls(host, "find");
    answer(host, newer!.id, { count: 5, index: 1 });
    await second.unwrap();
    answer(host, older!.id, { count: 9, index: 1 });
    await first.unwrap();
    const afterBoth = find.matches();
    const stopped = find.stop();
    const afterStop = find.matches();
    await vi.waitFor(() => expect(hostCalls(host, "findStop")).toHaveLength(1));
    host.deliver({ type: "result", id: hostCalls(host, "findStop")[0]!.id, ok: true, payload: "" });
    await stopped.unwrap();

    expect(afterBoth).toEqual({ count: 5, index: 1 });
    expect(afterStop).toEqual({ count: 0, index: 0 });
  });

  test("a host without find in page answers unavailable with its reason", async () => {
    const host = connected();

    const call = find.start("x");
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(1));
    host.deliver({ type: "result", id: hostCalls(host, "find")[0]!.id, ok: false, payload: '{"code":"unavailable","reason":"no find here"}' });
    const reason = await call.match({ success: () => "found", errors: { unavailable: e => e.reason } });

    expect(reason).toBe("no find here");
  });

  test("after findBar, Ctrl+F opens the labelled bar; typing searches, Enter and Shift+Enter move, Escape closes", async () => {
    document.body.innerHTML = "<button id=\"before\">Before</button><p>needle needle needle</p>";
    const host = connected();
    document.getElementById("before")!.focus();
    host.deliver({ type: "event", name: "findBar", payload: "{}" });
    await vi.waitFor(() => expect(ctrlF().defaultPrevented).toBe(true));

    const field = document.querySelector<HTMLInputElement>("[data-spar-find-field]")!;
    const names = [...bar()!.querySelectorAll("input, button")].map(element => element.getAttribute("aria-label"));
    const focused = document.activeElement === field;
    const first = document.body.firstElementChild === bar();
    field.value = "needle";
    field.dispatchEvent(new Event("input"));
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(1));
    // The engine counts the bar's own field too, first in the page: 4 matches, the field's active.
    answer(host, hostCalls(host, "find")[0]!.id, { count: 4, index: 1 });
    await vi.waitFor(() => expect(hostCalls(host, "findNext")).toHaveLength(1));
    answer(host, hostCalls(host, "findNext")[0]!.id, { count: 4, index: 2 });
    await vi.waitFor(() => expect(status()).toBe("1 of 3"));
    field.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
    await vi.waitFor(() => expect(hostCalls(host, "findNext")).toHaveLength(2));
    answer(host, hostCalls(host, "findNext")[1]!.id, { count: 4, index: 3 });
    await vi.waitFor(() => expect(status()).toBe("2 of 3"));
    field.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", shiftKey: true, bubbles: true, cancelable: true }));
    await vi.waitFor(() => expect(hostCalls(host, "findPrevious")).toHaveLength(1));
    answer(host, hostCalls(host, "findPrevious")[0]!.id, { count: 4, index: 2 });
    await vi.waitFor(() => expect(status()).toBe("1 of 3"));
    field.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", shiftKey: true, bubbles: true, cancelable: true }));
    await vi.waitFor(() => expect(hostCalls(host, "findPrevious")).toHaveLength(2));
    // Back past the page's first match lands on the field's: the bar moves on, to the page's last.
    answer(host, hostCalls(host, "findPrevious")[1]!.id, { count: 4, index: 1 });
    await vi.waitFor(() => expect(hostCalls(host, "findPrevious")).toHaveLength(3));
    answer(host, hostCalls(host, "findPrevious")[2]!.id, { count: 4, index: 4 });
    await vi.waitFor(() => expect(status()).toBe("3 of 3"));
    field.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
    await vi.waitFor(() => expect(hostCalls(host, "findStop")).toHaveLength(1));

    expect(focused).toBe(true);
    expect(first).toBe(true);
    expect(names).toEqual(["Find in page", "Previous match", "Next match", "Close find bar"]);
    expect(bar()!.hidden).toBe(true);
    expect(document.activeElement?.id).toBe("before");
  });

  test("no matches reads as such, and the labels can be replaced", async () => {
    document.body.innerHTML = "";
    const host = connected();
    find.setLabels({ noMatches: "Nessun risultato", matches: (index, count) => `${index}/${count}` });
    find.openBar();
    const field = document.querySelector<HTMLInputElement>("[data-spar-find-field]")!;

    field.value = "zzz";
    field.dispatchEvent(new Event("input"));
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(1));
    answer(host, hostCalls(host, "find")[0]!.id, { count: 1, index: 1 });
    await vi.waitFor(() => expect(status()).toBe("Nessun risultato"));
    const disabled = [...document.querySelectorAll<HTMLButtonElement>("[data-spar-find-button]")].map(button => button.disabled);
    field.value = "needle";
    field.dispatchEvent(new Event("input"));
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(2));
    answer(host, hostCalls(host, "find")[1]!.id, { count: 5, index: 1 });
    await vi.waitFor(() => expect(hostCalls(host, "findNext")).toHaveLength(1));
    answer(host, hostCalls(host, "findNext")[0]!.id, { count: 5, index: 2 });

    await vi.waitFor(() => expect(status()).toBe("1/4"));
    expect(disabled).toEqual([true, true, false]);
  });

  test("a key that reaches the body while the bar is open goes back to the field, and Enter there moves", async () => {
    document.body.innerHTML = "<p>needle</p>";
    const host = connected();
    find.openBar();
    const field = document.querySelector<HTMLInputElement>("[data-spar-find-field]")!;
    field.value = "need";
    field.blur();

    const typed = new KeyboardEvent("keydown", { key: "l", bubbles: true, cancelable: true });
    document.body.dispatchEvent(typed);
    const refocused = document.activeElement === field;
    const caret = field.selectionStart;
    field.blur();
    document.body.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
    await vi.waitFor(() => expect(hostCalls(host, "findNext")).toHaveLength(1));
    const withCtrl = new KeyboardEvent("keydown", { key: "a", ctrlKey: true, bubbles: true, cancelable: true });
    field.blur();
    document.body.dispatchEvent(withCtrl);

    expect(refocused).toBe(true);
    expect(caret).toBe(4);
    expect(typed.defaultPrevented).toBe(false);
    expect(document.activeElement).not.toBe(field);
  });

  test("Enter right after typing moves once the search typed last is answered, not before", async () => {
    document.body.innerHTML = "<p>needle needle</p>";
    const host = connected();
    find.openBar();
    const field = document.querySelector<HTMLInputElement>("[data-spar-find-field]")!;

    field.value = "needle";
    field.dispatchEvent(new Event("input"));
    field.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(1));
    await new Promise(resolve => setTimeout(resolve, 50));
    const movesBeforeTheAnswer = hostCalls(host, "findNext").length;
    // The engine counts the bar's field too: its answer lands on the page's first match, then Enter moves on.
    answer(host, hostCalls(host, "find")[0]!.id, { count: 3, index: 2 });
    await vi.waitFor(() => expect(hostCalls(host, "findNext")).toHaveLength(1));
    answer(host, hostCalls(host, "findNext")[0]!.id, { count: 3, index: 3 });
    await vi.waitFor(() => expect(find.matches()).toEqual({ count: 2, index: 2 }));

    expect(movesBeforeTheAnswer).toBe(0);
  });

  test("a search the page has replaced sends no move of its own past the bar's field", async () => {
    document.body.innerHTML = "<p>needle</p>";
    const host = connected();
    find.openBar();
    const field = document.querySelector<HTMLInputElement>("[data-spar-find-field]")!;

    field.value = "need";
    field.dispatchEvent(new Event("input"));
    field.value = "needle";
    field.dispatchEvent(new Event("input"));
    await vi.waitFor(() => expect(hostCalls(host, "find")).toHaveLength(2));
    const [older, newer] = hostCalls(host, "find");
    // The older answer comes last and lands on the bar's own field: it is not the page's search any more.
    answer(host, newer!.id, { count: 2, index: 1 });
    await vi.waitFor(() => expect(hostCalls(host, "findNext")).toHaveLength(1));
    answer(host, hostCalls(host, "findNext")[0]!.id, { count: 2, index: 2 });
    answer(host, older!.id, { count: 2, index: 1 });
    await new Promise(resolve => setTimeout(resolve, 50));

    expect(hostCalls(host, "findNext")).toHaveLength(1);
    expect(find.matches()).toEqual({ count: 1, index: 1 });
  });

  test("a page's own handler takes Ctrl+F instead of the bar, until it is removed", async () => {
    const host = connected();
    host.deliver({ type: "event", name: "findBar", payload: "{}" });
    bar()?.remove();
    let requests = 0;
    const remove = find.onRequest(() => {
      requests += 1;
    });

    const handled = ctrlF();
    const barWhileHandled = bar();
    remove();

    expect(handled.defaultPrevented).toBe(true);
    expect(requests).toBe(1);
    expect(barWhileHandled).toBeNull();
  });

  test("fakeSpar finds nothing until a test scripts the count, and records the searches", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");

    const none = await find.start("a").unwrap();
    spar.on(find.start).succeed(3);
    const three = await find.start("b", { matchCase: true }).unwrap();

    expect([none, three]).toEqual([0, 3]);
    expect(find.matches()).toEqual({ count: 3, index: 1 });
    expect(spar.calls(find.start)).toEqual([{ text: "a", matchCase: false }, { text: "b", matchCase: true }]);
  });
});
