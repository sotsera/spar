// The app's notifications on the page (docs/app-model.md 6.18): `notifications.show` sends only the documented fields
// and answers the host's `notAllowed` and `failed` as declared errors; `remove` sends the id; a request of the wrong
// shape never leaves the page. `fakeSpar()` answers both with no value until a test scripts them.
import { afterEach, describe, expect, test, vi } from "vitest";
import { notifications } from "../src/notifications.js";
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

function sent(host: FakeHost, command: string): { readonly id: number; readonly request: unknown }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === command)
    .map(message => ({ id: message.id!, request: JSON.parse(message.payload) as unknown }));
}

describe("notifications", () => {
  test("show sends the documented fields only, with null for those left out", async () => {
    const host = connected();

    const call = notifications.show({
      title: "Export finished",
      body: "12 tables\n3 views",
      id: "export",
      buttons: [{ id: "open", label: "Open", extra: true } as never],
      extra: "dropped",
    } as never);
    const plain = notifications.show({ title: "Done" });
    await vi.waitFor(() => expect(sent(host, "showNotification")).toHaveLength(2));
    const [first, second] = sent(host, "showNotification");
    host.deliver({ type: "result", id: first!.id, ok: true, payload: "" });
    host.deliver({ type: "result", id: second!.id, ok: true, payload: "" });

    expect(first!.request).toEqual({ title: "Export finished", body: "12 tables\n3 views", id: "export", buttons: [{ id: "open", label: "Open" }] });
    expect(second!.request).toEqual({ title: "Done", body: null, id: null, buttons: [] });
    expect(await call.match({ success: () => "shown", errors: { notAllowed: () => "refused", failed: () => "failed" } })).toBe("shown");
    expect(await plain.match({ success: () => "shown", errors: { notAllowed: () => "refused", failed: () => "failed" } })).toBe("shown");
  });

  test.each([
    ["notAllowed", "refused: the app does not declare spar.Notifications() in Program.cs"],
    ["failed", "failed: Windows refused the toast (0x80070490)."],
  ])("the host's %s is a declared error with its reason", async (code, expected) => {
    const host = connected();
    const reason = expected.slice(expected.indexOf(": ") + 2);

    const call = notifications.show({ title: "Done" });
    await vi.waitFor(() => expect(sent(host, "showNotification")).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host, "showNotification")[0]!.id, ok: false, payload: JSON.stringify({ code, reason }) });
    const outcome = await call.match({
      success: () => "shown",
      errors: { notAllowed: error => `refused: ${error.reason}`, failed: error => `failed: ${error.reason}` },
    });

    expect(outcome).toBe(expected);
  });

  test("remove sends the id", async () => {
    const host = connected();

    const call = notifications.remove("export");
    await vi.waitFor(() => expect(sent(host, "removeNotification")).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host, "removeNotification")[0]!.id, ok: true, payload: "" });

    expect(sent(host, "removeNotification")[0]!.request).toEqual({ id: "export" });
    expect(await call.match({ success: () => "removed" })).toBe("removed");
  });

  test("a request of the wrong shape never leaves the page", async () => {
    const host = connected();
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);

    const noTitle = await notifications.show({ body: "x" } as never).match({
      success: () => "sent",
      errors: { notAllowed: () => "refused", failed: () => "failed" },
      failure: error => `${error.kind}/${error.code}`,
    });
    const noId = await notifications.remove("").match({ success: () => "sent", failure: error => `${error.kind}/${error.code}` });

    expect([noTitle, noId]).toEqual(["rejected/invalid-request", "rejected/invalid-request"]);
    expect(host.sent.filter(message => message.type === "call")).toHaveLength(0);
    expect(errors).toHaveBeenCalledTimes(2);
  });

  test("fakeSpar shows nothing, records what the page showed and answers as scripted", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");

    const shown = await notifications.show({ title: "Done", id: "export" }).match({ success: () => "shown", errors: { notAllowed: () => "refused", failed: () => "failed" } });
    spar.on(notifications.show).fail("notAllowed", { reason: "not declared" });
    const refused = await notifications.show({ title: "Again" }).match({
      success: () => "shown",
      errors: { notAllowed: error => `refused: ${error.reason}`, failed: () => "failed" },
    });
    await notifications.remove("export");

    expect([shown, refused]).toEqual(["shown", "refused: not declared"]);
    expect(spar.calls(notifications.show)).toEqual([
      { title: "Done", body: null, id: "export", buttons: [] },
      { title: "Again", body: null, id: null, buttons: [] },
    ]);
    expect(spar.calls(notifications.remove)).toEqual([{ id: "export" }]);
  });
});
