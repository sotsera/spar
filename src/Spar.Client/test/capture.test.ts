// Capture protection (docs/app-model.md 6.7): `capture.protect` sends the host's own `spar.setCaptureProtection` and
// resolves with whether it took effect; `isAvailable` and `isProtected()` follow the host's `capture` event, and a new
// document knows nothing until it comes. `fakeSpar()` answers false, as Linux does, until a test scripts it.
import { afterEach, describe, expect, test, vi } from "vitest";
import { capture } from "../src/capture.js";
import { connectSpar, type CallError } from "../src/sdk.js";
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

describe("capture", () => {
  test("a new document knows nothing until the host's event, which sets what is available and protected", () => {
    const host = connected();

    const before = [capture.isAvailable, capture.isProtected()];
    host.deliver({ type: "event", name: "capture", payload: '{"available":true,"protected":true}' });
    const after = [capture.isAvailable, capture.isProtected()];
    connected();

    expect(before).toEqual([false, false]);
    expect(after).toEqual([true, true]);
    expect([capture.isAvailable, capture.isProtected()]).toEqual([false, false]);
  });

  test("protect sends spar.setCaptureProtection and resolves with whether it took effect", async () => {
    const host = connected();
    vi.spyOn(console, "error").mockImplementation(() => undefined);

    const call = capture.protect(true);
    await vi.waitFor(() => expect(host.last("call")).toBeDefined());
    const sent = host.last("call")!;
    host.deliver({ type: "result", id: sent.id!, ok: true, payload: "true" });
    const took = await call.unwrap();
    const refused = await capture.protect("yes" as unknown as boolean).match({ success: () => undefined, failure: (error: CallError) => error });

    expect([sent.contract, sent.command, JSON.parse(sent.payload)]).toEqual(["spar", "setCaptureProtection", { protect: true }]);
    expect(took).toBe(true);
    expect(refused).toMatchObject({ kind: "rejected", code: "invalid-request" });
  });

  test("an event that cannot be read is ignored with a warning", () => {
    const host = connected();
    const warn = vi.spyOn(console, "warn").mockImplementation(() => undefined);

    host.deliver({ type: "event", name: "capture", payload: '{"available":"yes"}' });

    expect(warn).toHaveBeenCalledTimes(1);
    expect(capture.isAvailable).toBe(false);
  });

  test("fakeSpar answers false, as Linux does, until a test scripts true, and records what was asked", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");

    const first = await capture.protect(true).unwrap();
    spar.on(capture.protect).succeed(true);
    const second = await capture.protect(false).unwrap();

    expect([first, second]).toEqual([false, true]);
    expect(spar.calls(capture.protect)).toEqual([{ protect: true }, { protect: false }]);
  });
});
