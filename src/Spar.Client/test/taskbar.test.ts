// The window's taskbar on the page (docs/app-model.md 3.10): `taskbar.isAvailable` is what the host's `taskbar` event
// said as the page opened, false before; the calls send the host's commands and answer nothing, whatever the outcome;
// an argument out of range never leaves the page. `fakeSpar()` takes the calls and `spar.taskbarAvailable` says.
import { afterEach, describe, expect, test, vi } from "vitest";
import { connectSpar } from "../src/sdk.js";
import { taskbar } from "../src/taskbar.js";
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

describe("taskbar", () => {
  test("it is unavailable until the host says, then as the host says", async () => {
    const host = connected();

    const before = taskbar.isAvailable;
    host.deliver({ type: "event", name: "taskbar", payload: '{"available":true}' });
    await vi.waitFor(() => expect(taskbar.isAvailable).toBe(true));

    expect(before).toBe(false);
  });

  test("the calls send the host's commands, and a refused one is dropped silently", async () => {
    const host = connected();
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);

    taskbar.setProgress(0.4);
    taskbar.setProgress("paused");
    taskbar.setBadge(3);
    taskbar.clearProgress();
    await vi.waitFor(() => expect(host.sent.filter(message => message.type === "call")).toHaveLength(4));
    const calls = host.sent.filter(message => message.type === "call").map(call => [call.command, JSON.parse(call.payload) as unknown]);
    for (const call of host.sent.filter(message => message.type === "call")) {
      host.deliver({ type: "failure", id: call.id!, kind: "rejected", code: "unknown-command", execution: "notStarted", payload: "" });
    }

    await new Promise(resolve => setTimeout(resolve, 0));
    expect(calls).toEqual([
      ["setTaskbarProgress", { value: 0.4 }],
      ["setTaskbarProgress", { state: "paused" }],
      ["setTaskbarBadge", { count: 3 }],
      ["clearTaskbarProgress", {}],
    ]);
    expect(errors).not.toHaveBeenCalled();
  });

  test("an argument out of range never leaves the page", () => {
    const host = connected();

    expect(() => taskbar.setProgress(Number.NaN)).toThrow(TypeError);
    expect(() => taskbar.setProgress("stopped" as never)).toThrow(/indeterminate, paused, error/);
    expect(() => taskbar.setBadge(-1)).toThrow(TypeError);
    expect(() => taskbar.setBadge(2.5)).toThrow(TypeError);
    expect(host.sent.filter(message => message.type === "call")).toHaveLength(0);
  });

  test("fakeSpar takes the calls and says whether the window can show them", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");

    taskbar.setProgress(0.25);
    taskbar.setBadge(null);
    spar.taskbarAvailable(true);
    await vi.waitFor(() => expect(spar.taskbarCalls().progress).toEqual([{ value: 0.25 }]));
    await vi.waitFor(() => expect(taskbar.isAvailable).toBe(true));

    expect(spar.taskbarCalls()).toEqual({ progress: [{ value: 0.25 }], badge: [{ count: null }], cleared: 0 });
  });
});
