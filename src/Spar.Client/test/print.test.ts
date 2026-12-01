// @vitest-environment happy-dom
// Printing (docs/app-model.md 3.8): `print.show` sends the host's own `spar.printPage` and resolves with no value or its
// declared errors; `print.toPdf` sends `spar.printToPdf` with only the options given, and resolves with the saved file's
// grant. The page-test fake answers both as a test scripts it, like the save dialog.
import { afterEach, describe, expect, test, vi } from "vitest";
import { print } from "../src/print.js";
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

function sent(host: FakeHost, command: string): { readonly id: number; readonly request: Record<string, unknown> }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === command)
    .map(message => ({ id: message.id!, request: JSON.parse(message.payload) as Record<string, unknown> }));
}

const showErrors = {
  dismissed: () => "dismissed",
  noPrinter: () => "no printer",
  unavailable: (e: { readonly reason: string }) => e.reason,
  failed: (e: { readonly reason: string }) => e.reason,
};

describe("print.show", () => {
  test("resolves with no value once the job is handed over", async () => {
    const host = connected();

    const call = print.show();
    await vi.waitFor(() => expect(sent(host, "printPage")).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host, "printPage")[0]!.id, ok: true, payload: "" });

    expect(await call.match({ success: () => "printed", errors: showErrors })).toBe("printed");
    expect(sent(host, "printPage")[0]!.request).toEqual({});
  });

  test("each declared error arrives with its reason", async () => {
    const host = connected();

    const dismissed = print.show();
    const unavailable = print.show();
    await vi.waitFor(() => expect(sent(host, "printPage")).toHaveLength(2));
    host.deliver({ type: "result", id: sent(host, "printPage")[0]!.id, ok: false, payload: '{"code":"dismissed"}' });
    host.deliver({ type: "result", id: sent(host, "printPage")[1]!.id, ok: false, payload: '{"code":"unavailable","reason":"no print portal"}' });

    expect(await dismissed.match({ success: () => "printed", errors: showErrors })).toBe("dismissed");
    expect(await unavailable.match({ success: () => "printed", errors: showErrors })).toBe("no print portal");
  });
});

describe("print.toPdf", () => {
  test("sends only the options given, and resolves with the saved file", async () => {
    const host = connected();

    const call = print.toPdf({ paper: "letter", landscape: true, margins: "none", background: false, suggestedName: "report.pdf" });
    const plain = print.toPdf();
    await vi.waitFor(() => expect(sent(host, "printToPdf")).toHaveLength(2));
    const grant = '{"id":"fg_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","name":"report.pdf","size":0,"access":"readWrite"}';
    host.deliver({ type: "result", id: sent(host, "printToPdf")[0]!.id, ok: true, payload: grant });
    host.deliver({ type: "result", id: sent(host, "printToPdf")[1]!.id, ok: false, payload: '{"code":"accessDenied","path":"report.pdf"}' });
    const file = await call.unwrap();
    const refused = await plain.match({
      success: () => "saved",
      errors: { ...showErrors, accessDenied: e => e.path, busy: () => "busy" },
    });

    expect(sent(host, "printToPdf")[0]!.request).toEqual({
      paper: "letter", landscape: true, margins: "none", background: false, suggestedName: "report.pdf",
    });
    expect(sent(host, "printToPdf")[1]!.request).toEqual({});
    expect(file.name).toBe("report.pdf");
    expect(refused).toBe("report.pdf");
  });

  test("the page-test fake answers both as a test scripts them, and keeps the calls", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");

    spar.on(print.show).fail("dismissed");
    const shown = await print.show().match({ success: () => "printed", errors: showErrors });
    spar.on(print.toPdf).succeed(spar.file("report.pdf", "", "readWrite"));
    const saved = await print.toPdf({ paper: "A4" }).unwrap();

    expect(shown).toBe("dismissed");
    expect(saved.name).toBe("report.pdf");
    expect(spar.calls(print.toPdf)).toEqual([{ paper: "A4" }]);
  });
});
