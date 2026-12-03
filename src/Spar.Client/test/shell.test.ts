// @vitest-environment happy-dom
// Opening things outside the app (docs/app-model.md 6.6): `shell.openExternal` sends the host's own
// `spar.openExternal` the link and whether the page had a user's action at hand when it was called; a file's
// `openWithDefaultApp()` and a file's or folder's `reveal()` send `openWithDefaultApp` and `reveal` with the grant.
// The errors are `notAllowed` and `failed` with their reason, and `noHandler`. The page-test fake succeeds and keeps
// what was opened.
import { afterEach, describe, expect, test, vi } from "vitest";
import { readFile, readFolder } from "../src/files.js";
import { connectSpar } from "../src/sdk.js";
import { shell } from "../src/shell.js";
import { createFakeSpar } from "../src/testing.js";
import { FakeHost } from "./fakeHost.js";

afterEach(() => {
  vi.restoreAllMocks();
  Reflect.deleteProperty(navigator, "userActivation");
});

function connected(): FakeHost {
  const host = new FakeHost();
  connectSpar(host, "0123456789abcdef");
  host.open();
  return host;
}

function sent(host: FakeHost, command: string): { readonly id: number; readonly request: Record<string, unknown> }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === command)
    .map(message => ({ id: message.id!, request: JSON.parse(message.payload) as Record<string, unknown> }));
}

function activated(isActive: boolean): void {
  Object.defineProperty(navigator, "userActivation", { value: { isActive }, configurable: true });
}

describe("shell.openExternal", () => {
  test("sends the link and the user's action read when it was called", async () => {
    const host = connected();

    activated(true);
    const call = shell.openExternal("https://learn.microsoft.com/sql/");
    activated(false);
    await vi.waitFor(() => expect(sent(host, "openExternal")).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host, "openExternal")[0]!.id, ok: true, payload: "null" });
    await call.unwrap();

    expect(sent(host, "openExternal")[0]!.request).toEqual({ url: "https://learn.microsoft.com/sql/", activation: true });
  });

  test("without a user's action it says so, and a refusal comes back with its reason", async () => {
    const host = connected();

    const call = shell.openExternal("https://example.com/");
    await vi.waitFor(() => expect(sent(host, "openExternal")).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host, "openExternal")[0]!.id, ok: false, payload: '{"code":"notAllowed","reason":"no user action"}' });
    const reason = await call.match({ success: () => "opened", errors: { notAllowed: e => e.reason, failed: e => e.reason } });

    expect(sent(host, "openExternal")[0]!.request["activation"]).toBe(false);
    expect(reason).toBe("no user action");
  });

  test("an empty link is refused before anything is sent", async () => {
    const host = connected();
    vi.spyOn(console, "error").mockImplementation(() => {});

    const outcome = await shell.openExternal("").match({ success: () => "sent", errors: { notAllowed: () => "", failed: () => "" }, failure: e => e.code });

    expect(outcome).toBe("invalid-request");
    expect(sent(host, "openExternal")).toHaveLength(0);
  });
});

describe("a grant's openWithDefaultApp and reveal", () => {
  test("send the grant, and noHandler comes back without a payload", async () => {
    const host = connected();
    const file = readFile({ id: "fg_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", name: "report.csv", size: 3, access: "read" });
    const folder = readFolder({ id: "fd_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", name: "Exports", access: "read" });

    const open = file.openWithDefaultApp();
    void file.reveal();
    void folder.reveal();
    await vi.waitFor(() => expect(sent(host, "reveal")).toHaveLength(2));
    host.deliver({ type: "result", id: sent(host, "openWithDefaultApp")[0]!.id, ok: false, payload: '{"code":"noHandler"}' });
    const outcome = await open.match({
      success: () => "opened",
      errors: { notAllowed: e => e.reason, noHandler: () => "no program", failed: e => e.reason },
    });

    expect(outcome).toBe("no program");
    expect(sent(host, "openWithDefaultApp")[0]!.request).toEqual({ grant: "fg_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" });
    expect(sent(host, "reveal").map(call => call.request)).toEqual([{ grant: "fg_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" }, { grant: "fd_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" }]);
  });
});

describe("the page-test fake", () => {
  test("succeeds, keeps the grants opened, and reads links back", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");
    const file = spar.file("report.csv", "a,b");

    await file.openWithDefaultApp().unwrap();
    await file.reveal().unwrap();
    activated(true);
    await shell.openExternal("mailto:team@example.com").unwrap();

    expect(spar.opened()).toEqual([{ kind: "file", name: "report.csv" }, { kind: "reveal", name: "report.csv" }]);
    expect(spar.calls(shell.openExternal)).toEqual([{ url: "mailto:team@example.com", activation: true }]);
  });
});
