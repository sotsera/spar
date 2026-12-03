// The machine's power and session events on the page (docs/app-model.md 3.11): the host's `system` event with
// `{ event }` reaches the `system.on` handlers of that event only, a removed handler no more, and a handler that throws
// none of the others. `fakeSpar()` sends them with `spar.systemEvent(name)`.
import { afterEach, describe, expect, test, vi } from "vitest";
import { connectSpar } from "../src/sdk.js";
import { system } from "../src/system.js";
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

describe("system", () => {
  test("each event reaches its own handlers, and a removed one no more", async () => {
    const host = connected();
    const seen: string[] = [];
    const stopSuspending = system.on("suspending", () => seen.push("suspending"));
    const stopLocked = system.on("locked", () => seen.push("locked"));

    host.deliver({ type: "event", name: "system", payload: '{"event":"suspending"}' });
    host.deliver({ type: "event", name: "system", payload: '{"event":"resumed"}' });
    host.deliver({ type: "event", name: "system", payload: '{"event":"locked"}' });
    await vi.waitFor(() => expect(seen).toEqual(["suspending", "locked"]));
    stopLocked();
    host.deliver({ type: "event", name: "system", payload: '{"event":"locked"}' });
    host.deliver({ type: "event", name: "system", payload: '{"event":"suspending"}' });
    await vi.waitFor(() => expect(seen).toEqual(["suspending", "locked", "suspending"]));
    stopSuspending();
  });

  test("a handler that throws leaves the others, and an event that cannot be read is ignored with a warning", async () => {
    const host = connected();
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    const warnings = vi.spyOn(console, "warn").mockImplementation(() => undefined);
    const seen: string[] = [];
    const stopThrowing = system.on("sessionEnding", () => {
      throw new Error("not saved");
    });
    const stopSeen = system.on("sessionEnding", () => seen.push("sessionEnding"));

    host.deliver({ type: "event", name: "system", payload: '{"event":"sleeping"}' });
    host.deliver({ type: "event", name: "system", payload: "not json" });
    host.deliver({ type: "event", name: "system", payload: '{"event":"sessionEnding"}' });
    await vi.waitFor(() => expect(seen).toEqual(["sessionEnding"]));
    stopThrowing();
    stopSeen();

    expect(errors).toHaveBeenCalledTimes(1);
    expect(warnings).toHaveBeenCalledTimes(2);
  });

  test("on refuses an unknown event and a handler that is not a function", () => {
    expect(() => system.on("sleeping" as never, () => undefined)).toThrow(/suspending, resumed, locked, unlocked, sessionEnding/);
    expect(() => system.on("locked", "save" as never)).toThrow(TypeError);
  });

  test("fakeSpar sends an event with spar.systemEvent", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");
    const seen: string[] = [];
    const stop = system.on("unlocked", () => seen.push("unlocked"));

    spar.systemEvent("unlocked");
    await vi.waitFor(() => expect(seen).toEqual(["unlocked"]));
    stop();
  });
});
