// @vitest-environment happy-dom
// Diagnostics for users (docs/app-model.md 3.13): `diagnostics.collect` sends the host's own `spar.collectDiagnostics`
// whether the page had a user's action at hand when it was called, and the dialog's title when one is given; it
// resolves with the saved zip's file grant. The errors are the save dialog's, the write's and `notAllowed`. The
// page-test fake answers as a test scripts it, like the save dialog.
import { afterEach, describe, expect, test, vi } from "vitest";
import { diagnostics } from "../src/diagnostics.js";
import { connectSpar } from "../src/sdk.js";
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

function sent(host: FakeHost): { readonly id: number; readonly request: Record<string, unknown> }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === "collectDiagnostics")
    .map(message => ({ id: message.id!, request: JSON.parse(message.payload) as Record<string, unknown> }));
}

function activated(isActive: boolean): void {
  Object.defineProperty(navigator, "userActivation", { value: { isActive }, configurable: true });
}

describe("diagnostics.collect", () => {
  test("sends the user's action read when it was called and the title, and resolves with the saved file", async () => {
    const host = connected();

    activated(true);
    const call = diagnostics.collect({ title: "Save diagnostics" });
    activated(false);
    await vi.waitFor(() => expect(sent(host)).toHaveLength(1));
    const grant = '{"id":"fg_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","name":"app-diagnostics-2026-11-30.zip","size":0,"access":"readWrite"}';
    host.deliver({ type: "result", id: sent(host)[0]!.id, ok: true, payload: grant });
    const file = await call.unwrap();

    expect(sent(host)[0]!.request).toEqual({ activation: true, title: "Save diagnostics" });
    expect(file.name).toBe("app-diagnostics-2026-11-30.zip");
  });

  test("without a user's action it says so, and the refusal comes back with its reason", async () => {
    const host = connected();

    const call = diagnostics.collect();
    await vi.waitFor(() => expect(sent(host)).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host)[0]!.id, ok: false, payload: '{"code":"notAllowed","reason":"no user action"}' });
    const reason = await call.match({
      success: () => "saved",
      errors: {
        dismissed: () => "dismissed",
        accessDenied: () => "denied",
        unavailable: e => e.reason,
        busy: () => "busy",
        inUse: () => "in use",
        notFound: () => "not found",
        grantExpired: () => "expired",
        failed: e => e.reason,
        notAllowed: e => e.reason,
      },
    });

    expect(sent(host)[0]!.request).toEqual({ activation: false });
    expect(reason).toBe("no user action");
  });

  test("a dialog's accessDenied keeps its path, a write's has none", async () => {
    const host = connected();

    const fromDialog = diagnostics.collect();
    const fromWrite = diagnostics.collect();
    await vi.waitFor(() => expect(sent(host)).toHaveLength(2));
    host.deliver({ type: "result", id: sent(host)[0]!.id, ok: false, payload: '{"code":"accessDenied","path":"C:\\\\Windows"}' });
    host.deliver({ type: "result", id: sent(host)[1]!.id, ok: false, payload: '{"code":"accessDenied"}' });
    const handlers = (value: string) => ({
      success: () => value,
      errors: {
        dismissed: () => "", accessDenied: (e: { readonly path: string } | undefined) => e?.path ?? "none", unavailable: () => "",
        busy: () => "", inUse: () => "", notFound: () => "", grantExpired: () => "", failed: () => "", notAllowed: () => "",
      },
    });

    expect(await fromDialog.match(handlers("saved"))).toBe("C:\\Windows");
    expect(await fromWrite.match(handlers("saved"))).toBe("none");
  });

  test("the page-test fake answers as a test scripts it, and keeps the calls", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");

    spar.on(diagnostics.collect).fail("dismissed");
    const first = await diagnostics.collect().match({ success: () => "saved", errors: { dismissed: () => "dismissed" } as never });
    spar.on(diagnostics.collect).succeed(spar.file("app-diagnostics.zip", "", "readWrite"));
    const second = await diagnostics.collect().unwrap();

    expect(first).toBe("dismissed");
    expect(second.name).toBe("app-diagnostics.zip");
    expect(spar.calls(diagnostics.collect)).toHaveLength(2);
  });
});
