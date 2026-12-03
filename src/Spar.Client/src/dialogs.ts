// Native message dialogs (docs/app-model.md 6.5; decision "M3e's decide-first questions", item 6): `dialogs.message`
// shows the OS's own message box over the window (a task dialog on Windows, GtkAlertDialog on Linux) and answers the
// label of the button chosen, typed as the union of the labels given; a dialog closed without a button is `dismissed`.
// The browser's own alert, confirm and prompt become the same native dialogs in the host, with no SDK code.
import { unknownErrorCase, type Decoder } from "./connection.js";
import type { Call, CallOptions } from "./results.js";
import { invoke } from "./sdk.js";

/** The icon a message shows, where the OS shows one (Windows). */
export type MessageKind = "info" | "warning" | "error";

/** A message: its title, its text and its buttons, by label. */
export interface MessageOptions<B extends string> extends CallOptions {
  readonly title: string;
  readonly text: string;
  /** One to six labels, each different; the answer is one of them. */
  readonly buttons: readonly B[];
  /** The icon; `info` when absent. */
  readonly kind?: MessageKind;
  /** The button Enter chooses; the first when absent. */
  readonly default?: NoInfer<B>;
  /** The button Escape and the close button choose; without one they dismiss the dialog. */
  readonly cancel?: NoInfer<B>;
}

/** Why a message gave no button: it was closed without one, or no native dialog could show (a browser in development). */
export interface MessageErrors {
  readonly dismissed: undefined;
}

/** The page's native message dialogs. */
export interface DialogsApi {
  /**
   * Shows a native message over this window and answers the label of the button chosen. Options that are not valid
   * (no buttons or more than six, an empty or repeated label, a default or cancel that is not a button) fail with
   * `rejected` / `invalid-request` before anything is shown.
   */
  message<const B extends string>(options: MessageOptions<B>): Call<B, MessageErrors>;
}

/** The host's limits, as `spar.showMessage` checks them. */
const maxButtons = 6;
const maxButtonLength = 64;
const maxTitleLength = 256;
const maxTextLength = 4_096;

const buttonDecoder: Decoder<unknown> = {
  value: json => {
    const parsed: unknown = JSON.parse(json);
    const button = typeof parsed === "object" && parsed !== null ? (parsed as { readonly button?: unknown }).button : undefined;
    if (typeof button !== "string") {
      throw new TypeError("spar.showMessage answered without the button's label.");
    }

    return button;
  },
  error: code => (code === "dismissed" ? undefined : unknownErrorCase),
};

export const dialogs: DialogsApi = {
  message<const B extends string>(options: MessageOptions<B>): Call<B, MessageErrors> {
    return invoke<unknown, MessageErrors>("spar", "showMessage", () => messageRequest(options), buttonDecoder, options) as Call<B, MessageErrors>;
  },
};

/** The request, checked as the host checks it, so a mistake fails here with its reason. */
function messageRequest(options: MessageOptions<string>): string {
  if (typeof options !== "object" || options === null) {
    throw new TypeError("dialogs.message takes { title, text, buttons }.");
  }

  const { title, text, buttons, kind } = options;
  if (typeof title !== "string" || title.length > maxTitleLength) {
    throw new TypeError(`A message's title is a string of at most ${maxTitleLength} characters.`);
  }

  if (typeof text !== "string" || text.length > maxTextLength) {
    throw new TypeError(`A message's text is a string of at most ${maxTextLength} characters.`);
  }

  if (!Array.isArray(buttons) || buttons.length === 0 || buttons.length > maxButtons) {
    throw new TypeError(`A message has 1 to ${maxButtons} buttons.`);
  }

  const labels = new Set<string>();
  for (const button of buttons) {
    if (typeof button !== "string" || button.length === 0 || button.length > maxButtonLength || labels.has(button)) {
      throw new TypeError(`A message's buttons are labels of 1 to ${maxButtonLength} characters, each different; "${String(button)}" is not.`);
    }

    labels.add(button);
  }

  for (const [name, label] of [["default", options.default], ["cancel", options.cancel]] as const) {
    if (label !== undefined && !labels.has(label)) {
      throw new TypeError(`A message's ${name} button "${label}" is not one of its buttons.`);
    }
  }

  if (kind !== undefined && kind !== "info" && kind !== "warning" && kind !== "error") {
    throw new TypeError(`A message's kind is "info", "warning" or "error", not "${String(kind)}".`);
  }

  const request: Record<string, unknown> = { title, text, buttons: [...buttons], kind: kind ?? "info" };
  if (options.default !== undefined) {
    request["default"] = options.default;
  }

  if (options.cancel !== undefined) {
    request["cancel"] = options.cancel;
  }

  return JSON.stringify(request);
}
