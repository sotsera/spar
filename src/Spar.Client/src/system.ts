// The machine's power and session events on the page (docs/app-model.md 3.11): the host sends the event `system` with
// `{ event }` as the machine starts to sleep, wakes, locks, unlocks, or ends the session, and `system.on` calls the
// page's handlers. Nothing waits for them: saving work before a sleep or a session end is the backend's job, which
// gets the same events through `ISystemEvents`.
import type { Connection } from "./connection.js";

/** A power or session event of the machine. */
export type SystemEventName = "suspending" | "resumed" | "locked" | "unlocked" | "sessionEnding";

/** The machine's power and session events. */
export interface SystemApi {
  /**
   * Calls `handler` at each `event`: `suspending` as the machine starts to sleep, `resumed` after it wakes, `locked`
   * and `unlocked` with the user's session, `sessionEnding` as the user signs out or the machine shuts down (the
   * window closes within seconds). Returns a function that removes it.
   */
  on(event: SystemEventName, handler: () => void): () => void;
}

const systemEvent = "system";

const eventNames: readonly SystemEventName[] = ["suspending", "resumed", "locked", "unlocked", "sessionEnding"];

const handlers = new Map<SystemEventName, Set<() => void>>();

function isEventName(value: unknown): value is SystemEventName {
  return typeof value === "string" && (eventNames as readonly string[]).includes(value);
}

/** The machine's power and session events. */
export const system: SystemApi = {
  on(event: SystemEventName, handler: () => void): () => void {
    if (!isEventName(event)) {
      throw new TypeError(`system.on takes one of ${eventNames.join(", ")}; "${String(event)}" is not one.`);
    }

    if (typeof handler !== "function") {
      throw new TypeError("system.on takes a function, called with no arguments at each event.");
    }

    // A wrapper of its own, so the same function added twice runs twice and each unsubscribe removes one.
    const registered = (): void => handler();
    let forEvent = handlers.get(event);
    if (forEvent === undefined) {
      forEvent = new Set();
      handlers.set(event, forEvent);
    }

    forEvent.add(registered);
    const added = forEvent;
    return () => {
      added.delete(registered);
    };
  },
};

/** @internal Listens on a new connection for the host's system events. */
export function listenForSystemEvents(connection: Connection): void {
  connection.onEvent(systemEvent, receiveSystemEvent);
}

/** @internal One `system` event: `{ event }`; anything else is ignored with a warning. */
export function receiveSystemEvent(payload: string): void {
  let name: unknown;
  try {
    name = (JSON.parse(payload) as { readonly event?: unknown }).event;
  } catch {
    name = undefined;
  }

  if (!isEventName(name)) {
    console.warn("Spar: a system event that could not be read was ignored.");
    return;
  }

  for (const handler of [...(handlers.get(name) ?? [])]) {
    try {
      handler();
    } catch (error) {
      console.error(`Spar: a system.on("${name}") handler threw`, error);
    }
  }
}
