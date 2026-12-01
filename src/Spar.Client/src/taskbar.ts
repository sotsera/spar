// The window's taskbar progress and badge (docs/app-model.md 3.10): the host's commands `setTaskbarProgress`,
// `clearTaskbarProgress` and `setTaskbarBadge` on the calling window, and the event `taskbar` with `{ available }` as
// the document opens. It is decoration, not a result: the calls answer nothing, and where the window has no taskbar
// button or launcher entry they change nothing.
import { unknownErrorCase, type Connection, type Decoder } from "./connection.js";
import { invoke } from "./sdk.js";

/** A progress state besides a share done. */
export type TaskbarProgressState = "indeterminate" | "paused" | "error";

/** The window's progress and badge on the taskbar (Windows) or the app's launcher entry (Linux). */
export interface TaskbarApi {
  /** The share done from 0 to 1 (clamped), or a state: indeterminate, or paused or failed at the last share. */
  setProgress(value: number | TaskbarProgressState): void;
  /** No progress shown. */
  clearProgress(): void;
  /** A count, drawn as a small overlay on Windows and shown by the launcher on Linux; null or 0 clears it. */
  setBadge(count: number | null): void;
  /** Whether the window can show them: false in a browser, and until the host has said so as the page opens. */
  readonly isAvailable: boolean;
}

const taskbarEvent = "taskbar";

const progressStates: readonly TaskbarProgressState[] = ["indeterminate", "paused", "error"];

let available = false;

const ignored: Decoder<void> = {
  value: () => undefined,
  error: () => unknownErrorCase,
};

/** Sends one command; its outcome is dropped, as decoration's is. */
function send(command: string, request: () => string): void {
  void invoke<void, Record<never, never>>("spar", command, request, ignored).match({
    success: () => undefined,
    failure: () => undefined,
  });
}

function progressRequest(value: number | TaskbarProgressState): string {
  if (typeof value === "number") {
    if (!Number.isFinite(value)) {
      throw new TypeError("taskbar.setProgress takes a share from 0 to 1, or \"indeterminate\", \"paused\" or \"error\".");
    }

    return JSON.stringify({ value });
  }

  if (!progressStates.includes(value)) {
    throw new TypeError(`taskbar.setProgress takes a share from 0 to 1, or one of ${progressStates.join(", ")}.`);
  }

  return JSON.stringify({ state: value });
}

function badgeRequest(count: number | null): string {
  if (count !== null && (!Number.isInteger(count) || count < 0 || count > 1_000_000)) {
    throw new TypeError("taskbar.setBadge takes a whole count from 0 to 1,000,000, or null.");
  }

  return JSON.stringify({ count });
}

/** The window's taskbar progress and badge. */
export const taskbar: TaskbarApi = {
  setProgress(value: number | TaskbarProgressState): void {
    const request = progressRequest(value);
    send("setTaskbarProgress", () => request);
  },

  clearProgress(): void {
    send("clearTaskbarProgress", () => "{}");
  },

  setBadge(count: number | null): void {
    const request = badgeRequest(count);
    send("setTaskbarBadge", () => request);
  },

  get isAvailable(): boolean {
    return available;
  },
};

/** @internal Listens on a new connection for whether its window can show the taskbar's state. */
export function listenForTaskbar(connection: Connection): void {
  available = false;
  connection.onEvent(taskbarEvent, receiveTaskbar);
}

/** @internal One `taskbar` event: `{ available }`; anything else is ignored with a warning. */
export function receiveTaskbar(payload: string): void {
  let value: unknown;
  try {
    value = (JSON.parse(payload) as { readonly available?: unknown }).available;
  } catch {
    value = undefined;
  }

  if (typeof value !== "boolean") {
    console.warn("Spar: a taskbar event that could not be read was ignored.");
    return;
  }

  available = value;
}
