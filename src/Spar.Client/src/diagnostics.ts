// Diagnostics for users (docs/app-model.md 3.13; decision "M3f's decide-first questions", item 10): the app's logs and
// crash records packed into one zip, saved where the user chooses through the save dialog, through the host's own
// `spar.collectDiagnostics`. Like a link opened outside the app, it runs only while the page has a user's action at
// hand, which the SDK reads now and sends with the call. Spar never uploads anything: the zip is for the user to send.
import { unknownErrorCase, type Decoder } from "./connection.js";
import { readFile, type PickedFile } from "./files.js";
import type { Call, CallOptions } from "./results.js";
import { invoke } from "./sdk.js";
import { hasActivation } from "./shell.js";

/** Why no zip was saved. */
export interface DiagnosticsError {
  /** The user closed the save dialog without choosing. */
  readonly dismissed: undefined;
  /** The OS refused the chosen location (`path` from the dialog) or writing there. */
  readonly accessDenied: { readonly path: string } | undefined;
  /** No save dialog can be shown, as on a Linux desktop without a file-chooser portal; `reason` says why. */
  readonly unavailable: { readonly reason: string };
  /** A dialog is already open for this window, or the window holds the most grants it may. */
  readonly busy: undefined;
  /** Another program holds the chosen file. */
  readonly inUse: undefined;
  /** The chosen folder went away while the zip was written. */
  readonly notFound: undefined;
  /** The window closed while the zip was written. */
  readonly grantExpired: undefined;
  /** Any other failure of the file system, such as a full disk. */
  readonly failed: { readonly reason: string };
  /** Not called during a user's action, such as a click: call it from the handler itself. */
  readonly notAllowed: { readonly reason: string };
}

/** Options of `diagnostics.collect`. */
export interface CollectOptions extends CallOptions {
  /** The save dialog's title. */
  readonly title?: string;
}

/** Diagnostics for users. */
export interface DiagnosticsApi {
  /**
   * Packs the app's log files, its crash records, `logging.json` and a short `about.json` (versions, the OS, the
   * engine) into one zip, saved where the user chooses; the dialog suggests `<app id>-diagnostics-<date>.zip`. Never the
   * app's settings, credentials or the browser's data. Only during a user's action (call it from the click's own
   * handler): otherwise `notAllowed`. Resolves with the saved file.
   */
  collect(options?: CollectOptions): Call<PickedFile, DiagnosticsError>;
}

const codes: readonly string[] = ["dismissed", "accessDenied", "unavailable", "busy", "inUse", "notFound", "grantExpired", "failed", "notAllowed"];

/** A declared error's fields, copied one by one by their known names (never a spread of parsed JSON). */
function errorPayload(payload: Readonly<Record<string, unknown>>): unknown {
  if (typeof payload.path === "string") {
    return { path: payload.path };
  }

  return typeof payload.reason === "string" ? { reason: payload.reason } : undefined;
}

const decoder: Decoder<PickedFile> = {
  value: json => readFile(JSON.parse(json)),
  error: (code, payload) => (codes.includes(code) ? errorPayload(payload) : unknownErrorCase),
};

export const diagnostics: DiagnosticsApi = {
  collect(options?: CollectOptions): Call<PickedFile, DiagnosticsError> {
    // Read now, while the caller's handler runs: the activation would be gone once the call is queued.
    const activation = hasActivation();
    return invoke<PickedFile, DiagnosticsError>("spar", "collectDiagnostics", () => {
      return JSON.stringify(options?.title === undefined ? { activation } : { activation, title: options.title });
    }, decoder, options);
  },
};
