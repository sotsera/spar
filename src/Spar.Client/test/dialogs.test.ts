// @vitest-environment happy-dom
// Native message dialogs (docs/app-model.md 6.5): `dialogs.message` sends the host's own `spar.showMessage` the title,
// the text, the kind and the buttons, and answers the label chosen, typed as the union of the labels; `dismissed` when
// the dialog was closed without one. A request the page cannot send never leaves. The page-test fake dismisses every
// message until a test scripts it.
import { afterEach, describe, expect, expectTypeOf, test, vi } from "vitest";
import { dialogs } from "../src/dialogs.js";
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

function sent(host: FakeHost): { readonly id: number; readonly request: Record<string, unknown> }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === "showMessage")
    .map(message => ({ id: message.id!, request: JSON.parse(message.payload) as Record<string, unknown> }));
}

describe("dialogs.message", () => {
  test("sends the message and answers the label chosen, typed as the buttons' union", async () => {
    const host = connected();

    const call = dialogs.message({ title: "Delete recipe?", text: "It cannot be restored.", buttons: ["Delete", "Cancel"], kind: "warning", default: "Cancel", cancel: "Cancel" });
    await vi.waitFor(() => expect(sent(host)).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host)[0]!.id, ok: true, payload: '{"button":"Delete"}' });
    const button = await call.unwrap();

    expectTypeOf(button).toEqualTypeOf<"Delete" | "Cancel">();
    expect(button).toBe("Delete");
    expect(sent(host)[0]!.request).toEqual({
      title: "Delete recipe?",
      text: "It cannot be restored.",
      buttons: ["Delete", "Cancel"],
      kind: "warning",
      default: "Cancel",
      cancel: "Cancel",
    });
  });

  test("leaves out what was not given, and the kind is info", async () => {
    const host = connected();

    void dialogs.message({ title: "Saved", text: "", buttons: ["OK"] });
    await vi.waitFor(() => expect(sent(host)).toHaveLength(1));

    expect(sent(host)[0]!.request).toEqual({ title: "Saved", text: "", buttons: ["OK"], kind: "info" });
  });

  test("a dialog closed without a button is dismissed", async () => {
    const host = connected();

    const call = dialogs.message({ title: "Leave?", text: "", buttons: ["Leave", "Stay"] });
    await vi.waitFor(() => expect(sent(host)).toHaveLength(1));
    host.deliver({ type: "result", id: sent(host)[0]!.id, ok: false, payload: '{"code":"dismissed"}' });
    const outcome = await call.match({ success: button => button, errors: { dismissed: () => "dismissed" } });

    expect(outcome).toBe("dismissed");
  });

  test.each([
    ["no buttons", { title: "A", text: "", buttons: [] }],
    ["seven buttons", { title: "A", text: "", buttons: ["1", "2", "3", "4", "5", "6", "7"] }],
    ["an empty label", { title: "A", text: "", buttons: [""] }],
    ["a repeated label", { title: "A", text: "", buttons: ["OK", "OK"] }],
    ["a label over 64 characters", { title: "A", text: "", buttons: ["x".repeat(65)] }],
    ["a title over 256 characters", { title: "x".repeat(257), text: "", buttons: ["OK"] }],
    ["a default that is not a button", { title: "A", text: "", buttons: ["OK"], default: "No" }],
    ["a cancel that is not a button", { title: "A", text: "", buttons: ["OK"], cancel: "No" }],
    ["an unknown kind", { title: "A", text: "", buttons: ["OK"], kind: "question" }],
  ])("%s is refused before anything is sent", async (_name, options) => {
    const host = connected();
    const errors = vi.spyOn(console, "error").mockImplementation(() => {});

    const outcome = await dialogs.message(options as never).match({
      success: () => "sent",
      errors: { dismissed: () => "dismissed" },
      failure: error => `${error.kind}/${error.code}`,
    });

    expect(outcome).toBe("rejected/invalid-request");
    expect(sent(host)).toHaveLength(0);
    expect(errors).toHaveBeenCalledOnce();
  });

  test("a default or cancel that is not a button does not compile", () => {
    // Compiled, never run: the type check is the test.
    const wrong = (): void => {
      // @ts-expect-error "No" is not one of the buttons.
      void dialogs.message({ title: "A", text: "", buttons: ["Yes", "Maybe"], default: "No" });
      // @ts-expect-error "No" is not one of the buttons.
      void dialogs.message({ title: "A", text: "", buttons: ["Yes", "Maybe"], cancel: "No" });
    };

    expect(typeof wrong).toBe("function");
  });
});

describe("the page-test fake", () => {
  test("dismisses a message until the test scripts an answer, and reads the messages back", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");
    const ask = () => dialogs.message({ title: "Delete?", text: "", buttons: ["Delete", "Cancel"] }).match({
      success: button => button,
      errors: { dismissed: () => "dismissed" },
    });

    const first = await ask();
    spar.on(dialogs.message).succeed("Delete");
    const second = await ask();

    expect([first, second]).toEqual(["dismissed", "Delete"]);
    expect(spar.calls(dialogs.message).map(message => message.title)).toEqual(["Delete?", "Delete?"]);
  });
});
