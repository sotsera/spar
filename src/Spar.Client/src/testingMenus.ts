// Page tests of context menus (`@spar/app/testing`): the host's `spar.showMenu` as the fake answers it. A menu closes
// with nothing chosen (`dismissed`) unless the test armed a choice with `spar.chooseMenuItem(label)`; the menus the page
// showed read back with `spar.menus()`, their items as the user would see them.
import type { CommandCodec } from "./testing.js";

/** A menu the page showed: its point in CSS pixels and its items. */
export interface FakeMenu {
  readonly x: number;
  readonly y: number;
  readonly items: readonly FakeMenuItem[];
}

/** An item as shown: a separator, or a label with its state; a submenu has items. */
export type FakeMenuItem =
  | "-"
  | {
      readonly label: string;
      readonly shortcut?: string;
      readonly enabled: boolean;
      readonly checked: boolean;
      readonly items?: readonly FakeMenuItem[];
    };

/** An item as the request carries it. */
interface WireItem {
  readonly id?: string;
  readonly label?: string;
  readonly shortcut?: string;
  readonly enabled?: boolean;
  readonly checked?: boolean;
  readonly separator?: boolean;
  readonly items?: readonly WireItem[];
}

interface WireMenu {
  readonly x: number;
  readonly y: number;
  readonly items: readonly WireItem[];
}

/** The host's `spar.showMenu`: the request read back as a `FakeMenu`, a value as the chosen id, `dismissed` as a host sends it. */
export const showMenuCodec: CommandCodec = {
  contract: "spar",
  command: "showMenu",
  request: json => JSON.parse(json) as unknown,
  value: value => JSON.stringify({ id: typeof value === "string" ? value : "" }),
  error: code => JSON.stringify({ code }),
};

/** The choices a test armed, oldest first, and how the fake answers each menu with them. */
export function fakeMenus(): {
  readonly choose: (label: string) => void;
  readonly answer: (request: unknown) => { readonly kind: "value"; readonly value: string } | { readonly kind: "error"; readonly code: "dismissed"; readonly payload: undefined };
} {
  const armed: string[] = [];
  return {
    choose: label => {
      if (typeof label !== "string" || label.length === 0) {
        throw new TypeError("spar.chooseMenuItem takes the label of the item to choose.");
      }

      armed.push(label);
    },
    answer: request => {
      const label = armed.shift();
      if (label === undefined) {
        return { kind: "error", code: "dismissed", payload: undefined };
      }

      const id = idOf((request as WireMenu).items, label);
      if (id === undefined) {
        console.error(`Spar: the page's menu has no enabled item "${label}" to choose; it was dismissed.`);
        return { kind: "error", code: "dismissed", payload: undefined };
      }

      return { kind: "value", value: id };
    },
  };
}

/** The menus the page showed, from the requests the fake read. */
export function shownMenus(requests: readonly unknown[]): readonly FakeMenu[] {
  return requests.map(request => {
    const menu = request as WireMenu;
    return { x: menu.x, y: menu.y, items: menu.items.map(shownItem) };
  });
}

function shownItem(item: WireItem): FakeMenuItem {
  if (item.separator === true) {
    return "-";
  }

  const label = item.label ?? "";
  const enabled = item.enabled !== false;
  const checked = item.checked === true;
  if (item.items !== undefined) {
    return { label, enabled, checked, items: item.items.map(shownItem) };
  }

  return item.shortcut === undefined ? { label, enabled, checked } : { label, shortcut: item.shortcut, enabled, checked };
}

/** The id of the first enabled item with the label, in an enabled submenu too. */
function idOf(items: readonly WireItem[], label: string): string | undefined {
  for (const item of items) {
    if (item.separator === true || item.enabled === false) {
      continue;
    }

    if (item.items !== undefined) {
      const inside = idOf(item.items, label);
      if (inside !== undefined) {
        return inside;
      }

      continue;
    }

    if (item.label === label && item.id !== undefined) {
      return item.id;
    }
  }

  return undefined;
}
