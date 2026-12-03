// Opening things outside the app (docs/app-model.md 6.6; decision "M3e's decide-first questions", item 7): a link with
// the system browser or mail program, through the host's own `spar.openExternal`. A link the user clicks opens by
// itself (the navigation lock); this is for links built in code. The host takes only http, https, mailto and tel,
// without credentials, and only while the page has a user's action at hand, which the SDK reads (the browser's
// transient activation, or the trusted click or key being handled) and sends with the call. Files and folders open through their grants
// (`file.openWithDefaultApp()`, `file.reveal()`, `folder.reveal()` in files.ts).
import { unknownErrorCase, type Decoder } from "./connection.js";
import type { Call, CallOptions } from "./results.js";
import { invoke } from "./sdk.js";

/** Why something could not be opened outside the app. */
export interface ShellError {
  /**
   * Refused by the app's rules: a link that is not http, https, mailto or tel, or has credentials; no user action at
   * hand; a file type the app did not declare, or one the system reports as able to run code; a grant that expired.
   */
  readonly notAllowed: { readonly reason: string };
  /** No program is registered for this file type. */
  readonly noHandler: undefined;
  /** The system could not open it, or this host opens nothing outside the app (a browser during development). */
  readonly failed: { readonly reason: string };
}

/** The errors of a link and of showing a file or a folder, which have no program to miss. */
export type OpenLinkError = Pick<ShellError, "notAllowed" | "failed">;

/** Opening links outside the app. */
export interface ShellApi {
  /**
   * Opens a link with the system's browser or mail program: http, https, mailto and tel, never with credentials, at
   * most 2,048 characters. Only while the page has a user's action at hand (call it from the click's own handler):
   * otherwise `notAllowed`.
   */
  openExternal(url: string, options?: CallOptions): Call<void, OpenLinkError>;
}

/** The codes a shell call declares, for files.ts too. */
export const shellCodes: readonly string[] = ["notAllowed", "noHandler", "failed"];

/** A shell error's payload, read field by field. */
export function shellErrorPayload(payload: Readonly<Record<string, unknown>>): unknown {
  return typeof payload.reason === "string" ? { reason: payload.reason } : undefined;
}

const linkDecoder: Decoder<unknown> = {
  value: () => undefined,
  error: (code, payload) => (shellCodes.includes(code) ? shellErrorPayload(payload) : unknownErrorCase),
};

/** The input events a user's action starts with, as the HTML standard lists them for activation. */
const activationEvents = new Set(["click", "dblclick", "contextmenu", "keydown", "keyup", "mousedown", "mouseup", "pointerdown", "pointerup", "touchend"]);

/**
 * Whether the page has a user's action at hand now: the browser's transient activation, or a trusted input event being
 * handled right now. WebKitGTK reports `isActive` false inside a trusted click's own handler (2.52), so the event at
 * hand counts too; an engine with neither counts as none.
 *
 * @internal Read by diagnostics.ts too.
 */
export function hasActivation(): boolean {
  const activation = (globalThis.navigator as { readonly userActivation?: { readonly isActive?: boolean } } | undefined)?.userActivation;
  if (activation?.isActive === true) {
    return true;
  }

  const current = (globalThis as { readonly event?: Event }).event;
  return current?.isTrusted === true && activationEvents.has(current.type);
}

export const shell: ShellApi = {
  openExternal(url: string, options?: CallOptions): Call<void, OpenLinkError> {
    // Read now, while the caller's handler runs: the activation would be gone once the call is queued.
    const activation = hasActivation();
    return invoke<void, OpenLinkError>("spar", "openExternal", () => {
      if (typeof url !== "string" || url.length === 0) {
        throw new TypeError("shell.openExternal takes a link, such as \"https://learn.microsoft.com\".");
      }

      return JSON.stringify({ url, activation });
    }, linkDecoder as Decoder<void>, options);
  },
};
