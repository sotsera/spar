// @vitest-environment happy-dom
// C# actions in the page (docs/app-model.md 6.4): the generated `@spar/app/actions` makes each one an app-wide page
// action. Its shortcut runs from the page's key listener and asks the host's `spar.runAction` to run it; a menu takes it
// like any action; a page action with the same id throws, naming both; a failure reaches `onFailure`. The page-test
// fake succeeds and keeps the ids it ran.
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { actions, resetActions, setActionPlatform } from "../src/actions.js";
import { defineBackendActions } from "../src/backendActions.js";
import { configureSpar, connectSpar } from "../src/sdk.js";
import { createFakeSpar } from "../src/testing.js";
import { FakeHost } from "./fakeHost.js";

beforeEach(() => {
  resetActions();
  setActionPlatform("windows");
});

afterEach(() => {
  setActionPlatform(undefined);
  configureSpar({});
  vi.restoreAllMocks();
});

function connected(): FakeHost {
  const host = new FakeHost();
  connectSpar(host, "0123456789abcdef");
  host.open();
  return host;
}

function ran(host: FakeHost): { readonly id: number; readonly request: Record<string, unknown> }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === "runAction")
    .map(message => ({ id: message.id!, request: JSON.parse(message.payload) as Record<string, unknown> }));
}

function press(key: string, init: KeyboardEventInit = {}): void {
  document.body.dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true, ...init }));
}

describe("defineBackendActions", () => {
  test("makes each C# action a page action with its label and this OS's shortcut", () => {
    const backend = defineBackendActions({
      pause: { label: "Pause monitoring", shortcut: "Ctrl+Shift+P" },
      redo: { label: "Redo", shortcut: { windows: "Ctrl+Y", linux: "Ctrl+Shift+Z" } },
      refresh: { label: "Refresh" },
    });

    expect([backend.pause.id, backend.pause.label, backend.pause.shortcut]).toEqual(["pause", "Pause monitoring", "Ctrl+Shift+P"]);
    expect(backend.redo.shortcut).toBe("Ctrl+Y");
    expect(backend.refresh.shortcut).toBeUndefined();
    expect([backend.pause.enabled, backend.pause.checked]).toEqual([true, false]);
  });

  test("its shortcut asks the host to run it", async () => {
    const host = connected();
    defineBackendActions({ pause: { label: "Pause monitoring", shortcut: "Ctrl+Shift+P" } });

    press("P", { ctrlKey: true, shiftKey: true });
    await vi.waitFor(() => expect(ran(host)).toHaveLength(1));
    host.deliver({ type: "result", id: ran(host)[0]!.id, ok: true, payload: "null" });

    expect(ran(host)[0]!.request).toEqual({ id: "pause" });
  });

  test("a page action with a C# action's id throws, naming both", () => {
    defineBackendActions({ pause: { label: "Pause monitoring" } });

    expect(() => actions.define({ pause: { label: "Pause the clock", run: () => {} } })).toThrow(
      'Spar: the action "pause" ("Pause the clock") is declared twice; the first is "Pause monitoring".',
    );
  });

  test("a failure goes to onFailure", async () => {
    const host = connected();
    const failures: string[] = [];
    configureSpar({ onFailure: error => failures.push(`${error.kind}/${error.code}`) });
    const backend = defineBackendActions({ pause: { label: "Pause monitoring" } });

    backend.pause.run();
    await vi.waitFor(() => expect(ran(host)).toHaveLength(1));
    host.deliver({ type: "failure", id: ran(host)[0]!.id, kind: "failed", code: "failed", execution: "unknown", payload: "" });

    await vi.waitFor(() => expect(failures).toEqual(["failed/failed"]));
  });

  test("the page-test fake runs it and keeps its id", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");
    const backend = defineBackendActions({ pause: { label: "Pause monitoring" }, resume: { label: "Resume" } });

    backend.resume.run();
    backend.pause.run();

    await vi.waitFor(() => expect(spar.ranActions()).toEqual(["resume", "pause"]));
  });
});
