// @vitest-environment happy-dom
// Context menus (docs/app-model.md 6.4): `menus.show` sends the host's own `spar.showMenu` the point and the items,
// each command item with an id of its own, and runs the item whose id the host answers; `dismissed` runs nothing. A
// request the page cannot send never leaves. The page-test fake answers `dismissed` unless a test arms a choice.
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { actions, resetActions, setActionPlatform } from "../src/actions.js";
import { menus } from "../src/menus.js";
import { connectSpar } from "../src/sdk.js";
import { createFakeSpar } from "../src/testing.js";
import { FakeHost } from "./fakeHost.js";

beforeEach(() => {
  resetActions();
  setActionPlatform("windows");
});

afterEach(() => {
  setActionPlatform(undefined);
  vi.restoreAllMocks();
});

function connected(): FakeHost {
  const host = new FakeHost();
  connectSpar(host, "0123456789abcdef");
  host.open();
  return host;
}

function shown(host: FakeHost): { readonly id: number; readonly request: { x: number; y: number; items: unknown[] } }[] {
  return host.sent
    .filter(message => message.type === "call" && message.contract === "spar" && message.command === "showMenu")
    .map(message => ({ id: message.id!, request: JSON.parse(message.payload) as { x: number; y: number; items: unknown[] } }));
}

async function nextMenu(host: FakeHost, count = 1): Promise<{ readonly id: number; readonly request: { x: number; y: number; items: unknown[] } }> {
  await vi.waitFor(() => expect(shown(host)).toHaveLength(count));
  return shown(host)[count - 1]!;
}

describe("menus.show", () => {
  test("sends the point and the items: actions with their state, inline items, separators and a submenu", async () => {
    const host = connected();
    let editing = false;
    const own = actions.define({
      copy: { label: "Copy row", shortcut: "Ctrl+Shift+C", run: () => {} },
      wrap: { label: "Wrap lines", run: () => {}, checked: () => true },
      edit: { label: "Edit", run: () => {}, enabled: () => editing },
    });

    void menus.show({ x: 12.5, y: 40 }, [
      own.copy,
      own.wrap,
      own.edit,
      "-",
      { label: "Refresh", run: () => {} },
      { label: "More", items: [{ label: "Inside", run: () => {}, checked: true }, "-", { label: "Off", run: () => {}, enabled: false }] },
    ]);
    const { request } = await nextMenu(host);

    expect(request).toEqual({
      x: 12.5,
      y: 40,
      items: [
        { id: "0", label: "Copy row", shortcut: "Ctrl+Shift+C", enabled: true, checked: false },
        { id: "1", label: "Wrap lines", enabled: true, checked: true },
        { id: "2", label: "Edit", enabled: false, checked: false },
        { separator: true },
        { id: "3", label: "Refresh", enabled: true, checked: false },
        {
          label: "More",
          enabled: true,
          items: [{ id: "4", label: "Inside", enabled: true, checked: true }, { separator: true }, { id: "5", label: "Off", enabled: false, checked: false }],
        },
      ],
    });
    editing = true;
  });

  test("takes the pointer of a mouse event", async () => {
    const host = connected();

    void menus.show(new MouseEvent("contextmenu", { clientX: 30, clientY: 70 }), [{ label: "Refresh", run: () => {} }]);
    const { request } = await nextMenu(host);

    expect([request.x, request.y]).toEqual([30, 70]);
  });

  test("runs the chosen item, an action or an inline one, and succeeds", async () => {
    const host = connected();
    const ran: string[] = [];
    const own = actions.define({ copy: { label: "Copy row", run: () => ran.push("copy") } });
    const items = [own.copy, { label: "More", items: [{ label: "Inside", run: () => ran.push("inside") }] }] as const;

    const first = menus.show({ x: 1, y: 1 }, items);
    host.deliver({ type: "result", id: (await nextMenu(host, 1)).id, ok: true, payload: '{"id":"0"}' });
    const second = menus.show({ x: 1, y: 1 }, items);
    host.deliver({ type: "result", id: (await nextMenu(host, 2)).id, ok: true, payload: '{"id":"1"}' });

    await first.unwrap();
    await second.unwrap();
    expect(ran).toEqual(["copy", "inside"]);
  });

  test("dismissed runs nothing", async () => {
    const host = connected();
    const run = vi.fn();

    const call = menus.show({ x: 1, y: 1 }, [{ label: "Refresh", run }]);
    host.deliver({ type: "result", id: (await nextMenu(host)).id, ok: false, payload: '{"code":"dismissed"}' });
    const outcome = await call.match({ success: () => "chosen", errors: { dismissed: () => "dismissed" } });

    expect(outcome).toBe("dismissed");
    expect(run).not.toHaveBeenCalled();
  });

  test("an inline item that throws or rejects is logged with its label", async () => {
    const host = connected();
    const errors = vi.spyOn(console, "error").mockImplementation(() => {});
    const items = [
      { label: "Throws", run: () => { throw new Error("thrown"); } },
      { label: "Rejects", run: () => Promise.reject(new Error("rejected")) },
    ];

    const first = menus.show({ x: 1, y: 1 }, items);
    host.deliver({ type: "result", id: (await nextMenu(host, 1)).id, ok: true, payload: '{"id":"0"}' });
    await first;
    const second = menus.show({ x: 1, y: 1 }, items);
    host.deliver({ type: "result", id: (await nextMenu(host, 2)).id, ok: true, payload: '{"id":"1"}' });
    await second;

    await vi.waitFor(() => expect(errors).toHaveBeenCalledTimes(2));
    expect(String(errors.mock.calls[0]![0])).toContain('"Throws"');
    expect(String(errors.mock.calls[1]![0])).toContain('"Rejects"');
  });

  test.each([
    ["no items", { x: 1, y: 1 }, []],
    ["a point that is not finite", { x: Number.NaN, y: 1 }, [{ label: "A", run: () => {} }]],
    ["an empty label", { x: 1, y: 1 }, [{ label: "", run: () => {} }]],
    ["an item without run", { x: 1, y: 1 }, [{ label: "A" }]],
    ["an empty submenu", { x: 1, y: 1 }, [{ label: "A", items: [] }]],
    ["a submenu in a submenu", { x: 1, y: 1 }, [{ label: "A", items: [{ label: "B", items: [{ label: "C", run: () => {} }] }] }]],
  ])("%s is refused before anything is sent", async (_name, point, items) => {
    const host = connected();
    const errors = vi.spyOn(console, "error").mockImplementation(() => {});

    const outcome = await menus.show(point, items as never).match({
      success: () => "sent",
      errors: { dismissed: () => "dismissed" },
      failure: error => `${error.kind}/${error.code}`,
    });

    expect(outcome).toBe("rejected/invalid-request");
    expect(shown(host)).toHaveLength(0);
    expect(errors).toHaveBeenCalledOnce();
  });

  test("more than 500 items are refused", async () => {
    connected();
    vi.spyOn(console, "error").mockImplementation(() => {});
    const items = Array.from({ length: 501 }, (_, index) => ({ label: `Item ${index}`, run: () => {} }));

    const outcome = await menus.show({ x: 1, y: 1 }, items).match({ success: () => "sent", errors: { dismissed: () => "" }, failure: error => error.code });

    expect(outcome).toBe("invalid-request");
  });
});

describe("the page-test fake", () => {
  test("dismisses a menu unless a test chose an item, and reads the menus back", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");
    const ran: string[] = [];
    const own = actions.define({ copy: { label: "Copy row", shortcut: "Ctrl+Shift+C", run: () => ran.push("copy") } });
    const items = [own.copy, "-", { label: "More", items: [{ label: "Inside", run: () => ran.push("inside") }] }] as const;

    const first = await menus.show({ x: 5, y: 6 }, items).match({ success: () => "chosen", errors: { dismissed: () => "dismissed" } });
    spar.chooseMenuItem("Inside");
    const second = await menus.show({ x: 5, y: 6 }, items).match({ success: () => "chosen", errors: { dismissed: () => "dismissed" } });

    expect([first, second]).toEqual(["dismissed", "chosen"]);
    expect(ran).toEqual(["inside"]);
    expect(spar.menus()[0]).toEqual({
      x: 5,
      y: 6,
      items: [
        { label: "Copy row", shortcut: "Ctrl+Shift+C", enabled: true, checked: false },
        "-",
        { label: "More", enabled: true, checked: false, items: [{ label: "Inside", enabled: true, checked: false }] },
      ],
    });
  });

  test("a chosen label the menu has no enabled item for dismisses it, with a console error", async () => {
    const spar = createFakeSpar(new Map(), "0123456789abcdef");
    const errors = vi.spyOn(console, "error").mockImplementation(() => {});
    const run = vi.fn();

    spar.chooseMenuItem("Off");
    const outcome = await menus.show({ x: 1, y: 1 }, [{ label: "Off", run, enabled: false }]).match({
      success: () => "chosen",
      errors: { dismissed: () => "dismissed" },
    });

    expect(outcome).toBe("dismissed");
    expect(run).not.toHaveBeenCalled();
    expect(String(errors.mock.calls[0]![0])).toContain('"Off"');
  });
});
