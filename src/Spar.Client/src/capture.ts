// Capture protection of the page's own window (docs/app-model.md 6.7): `capture.protect(true)` asks the host to leave
// the window out of screenshots, recordings and screen sharing, and resolves with whether it took effect. Windows 10
// 2004 and later can; Linux cannot, so there it is never available. The host sends the event `capture`,
// `{ available, protected }`, when the document opens and at each change, whoever made it (the page, C#, or the
// kind's `ProtectFromCapture()`). It reduces casual leaks; it is not a security boundary.
import { unknownErrorCase, type Connection, type Decoder } from "./connection.js";
import type { Call, CallOptions } from "./results.js";
import { invoke } from "./sdk.js";

/** The page's window and screen capture. */
export interface CaptureApi {
  /** Whether the OS can keep this window out of capture: false until the host has said so, and always on Linux. */
  readonly isAvailable: boolean;
  /** Whether the window is kept out of capture now, as the host last said. */
  isProtected(): boolean;
  /** Keeps the window out of capture, or lets it be captured again; resolves with whether it took effect. */
  protect(enabled: boolean, options?: CallOptions): Call<boolean>;
}

const captureEvent = "capture";

let available = false;

let protectedNow = false;

const protectDecoder: Decoder<boolean> = {
  value: json => JSON.parse(json) === true,
  error: () => unknownErrorCase,
};

function protectRequest(enabled: boolean): string {
  if (typeof enabled !== "boolean") {
    throw new TypeError("capture.protect takes true or false.");
  }

  return JSON.stringify({ protect: enabled });
}

/** The page's window and screen capture. */
export const capture: CaptureApi = {
  get isAvailable() {
    return available;
  },

  isProtected: () => protectedNow,

  protect(enabled: boolean, options?: CallOptions): Call<boolean> {
    return invoke<boolean, Record<never, never>>("spar", "setCaptureProtection", () => protectRequest(enabled), protectDecoder, options);
  },
};

/** @internal Listens on a new connection for the host's `capture`; a new document knows nothing until it comes. */
export function listenForCapture(connection: Connection): void {
  available = false;
  protectedNow = false;
  connection.onEvent(captureEvent, receiveCapture);
}

/** @internal One `capture` event: `{ available, protected }`; anything else is ignored with a warning. */
export function receiveCapture(payload: string): void {
  let value: { readonly available?: unknown; readonly protected?: unknown } | undefined;
  try {
    value = JSON.parse(payload) as typeof value;
  } catch {
    value = undefined;
  }

  if (typeof value?.available !== "boolean" || typeof value.protected !== "boolean") {
    console.warn("Spar: a capture event that could not be read was ignored.");
    return;
  }

  available = value.available;
  protectedNow = value.protected;
}
