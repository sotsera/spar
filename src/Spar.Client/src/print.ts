// Printing the page (docs/app-model.md 3.8; decision "M3f's decide-first questions", item 4): the system's print dialog
// over the window, and the page as a PDF saved where the user chooses, through the host's own `spar.printPage` and
// `spar.printToPdf`. The page's `@media print` styles apply to both. `window.print()` does what `print.show()` does,
// without waiting: the host takes it, so the page never stops in the browser's own preview.
import { unknownErrorCase, type Decoder } from "./connection.js";
import { readFile, type PickedFile } from "./files.js";
import type { Call, CallOptions } from "./results.js";
import { invoke } from "./sdk.js";

/** Why `print.show()` printed nothing. */
export interface PrintError {
  /** The user closed the print dialog without printing. */
  readonly dismissed: undefined;
  /** The system has no printer. */
  readonly noPrinter: undefined;
  /** Printing cannot start, as on a Linux desktop without a print portal; `reason` says why. */
  readonly unavailable: { readonly reason: string };
  /** The engine or the printer failed; `reason` is theirs. */
  readonly failed: { readonly reason: string };
}

/** Why `print.toPdf()` saved no PDF. */
export interface PrintToPdfError extends PrintError {
  /** The OS refused the chosen location (`path` from the dialog) or writing there. */
  readonly accessDenied: { readonly path: string };
  /** A dialog is already open for this window, or the window holds the most grants it may. */
  readonly busy: undefined;
}

/** How the page is laid out as a PDF. */
export interface PdfOptions extends CallOptions {
  /** `"A4"` (the default) or `"letter"`. */
  readonly paper?: "A4" | "letter";
  readonly landscape?: boolean;
  /** `"default"`, the engine's usual margins, or `"none"`, so the page's CSS sets the space. */
  readonly margins?: "default" | "none";
  /** Whether background colours and images are printed (the default). */
  readonly background?: boolean;
  /** The save dialog's title. */
  readonly title?: string;
  /** The name the save dialog suggests; `document.pdf` otherwise. */
  readonly suggestedName?: string;
}

/** Printing the page of this window. */
export interface PrintApi {
  /**
   * Opens the system's print dialog over the window and prints the page as the user chose. Resolves once the job is
   * handed to the printer, or with `dismissed` when the dialog was closed.
   */
  show(options?: CallOptions): Call<void, PrintError>;

  /** Saves the page as a PDF where the user chooses, through the save dialog; resolves with the saved file. */
  toPdf(options?: PdfOptions): Call<PickedFile, PrintToPdfError>;
}

const showCodes: readonly string[] = ["dismissed", "noPrinter", "unavailable", "failed"];
const pdfCodes: readonly string[] = [...showCodes, "accessDenied", "busy"];

/** A declared error's fields, copied one by one by their known names (never a spread of parsed JSON). */
function errorPayload(payload: Readonly<Record<string, unknown>>): unknown {
  if (typeof payload.path === "string") {
    return { path: payload.path };
  }

  return typeof payload.reason === "string" ? { reason: payload.reason } : undefined;
}

const showDecoder: Decoder<void> = {
  value: () => undefined,
  error: (code, payload) => (showCodes.includes(code) ? errorPayload(payload) : unknownErrorCase),
};

const pdfDecoder: Decoder<PickedFile> = {
  value: json => readFile(JSON.parse(json)),
  error: (code, payload) => (pdfCodes.includes(code) ? errorPayload(payload) : unknownErrorCase),
};

/** The options the host reads, field by field; the call's own options (its signal) stay on the page. */
function pdfRequest(options: PdfOptions | undefined): string {
  const request: Record<string, string | boolean> = {};
  if (options?.paper !== undefined) {
    request.paper = options.paper;
  }

  if (options?.landscape !== undefined) {
    request.landscape = options.landscape;
  }

  if (options?.margins !== undefined) {
    request.margins = options.margins;
  }

  if (options?.background !== undefined) {
    request.background = options.background;
  }

  if (options?.title !== undefined) {
    request.title = options.title;
  }

  if (options?.suggestedName !== undefined) {
    request.suggestedName = options.suggestedName;
  }

  return JSON.stringify(request);
}

export const print: PrintApi = {
  show(options?: CallOptions): Call<void, PrintError> {
    return invoke<void, PrintError>("spar", "printPage", () => "{}", showDecoder, options);
  },

  toPdf(options?: PdfOptions): Call<PickedFile, PrintToPdfError> {
    return invoke<PickedFile, PrintToPdfError>("spar", "printToPdf", () => pdfRequest(options), pdfDecoder, options);
  },
};
