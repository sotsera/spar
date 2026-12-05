// The app's notifications (docs/app-model.md 6.18; decision "M4b's decide-first questions", item 5): the host's
// `spar.showNotification` and `spar.removeNotification`, through the app's C# `INotifications`. Only an app whose
// Program.cs declares `spar.Notifications()` shows any: the page's calls are refused with `notAllowed` otherwise. A
// click on a notification reaches the app's C# `spar.OnNotification`, never the page directly, also when the click
// starts the app.
import { unknownErrorCase, type Decoder } from "./connection.js";
import type { Call, CallOptions } from "./results.js";
import { invoke } from "./sdk.js";

/** Why a notification was not shown. */
export interface NotificationError {
  /** The app does not declare `spar.Notifications()`, or this run may show none; the reason says which. */
  readonly notAllowed: { readonly reason: string };
  /** The system refused it, or this host shows none (a page in a browser during development). */
  readonly failed: { readonly reason: string };
}

/** A button on a notification. */
export interface NotificationButton {
  /** What a click on it reports to `spar.OnNotification`: letters, digits, `.`, `_` and `-`, at most 64 characters. */
  readonly id: string;
  /** Its text, one line of at most 64 characters. */
  readonly label: string;
}

/** A notification, with the app's name and icon, which the system adds. */
export interface NotificationOptions {
  /** The first line, at most 256 characters. */
  readonly title: string;
  /** The text under it, at most 1,024 characters; line breaks are kept. */
  readonly body?: string;
  /**
   * The app's own name for it: a later one with the same id replaces it, `remove` takes it away, and a click reports
   * it. Letters, digits, `.`, `_` and `-`, at most 64 characters.
   */
  readonly id?: string;
  /** Up to three buttons, in the order shown. */
  readonly buttons?: readonly NotificationButton[];
}

/** The app's notifications. */
export interface NotificationsApi {
  /**
   * Shows a notification, replacing the shown one with the same id. Whether the user turned the app's notifications
   * off, or a focus mode holds them back, is the system's to decide and is not reported. Fields that break the rules
   * above fail the call as `rejected` / `invalid-request`.
   */
  show(notification: NotificationOptions, options?: CallOptions): Call<void, NotificationError>;
  /** Takes the notification with this id away; an unknown id changes nothing. */
  remove(id: string, options?: CallOptions): Call<void>;
}

const codes: readonly string[] = ["notAllowed", "failed"];

const showDecoder: Decoder<void> = {
  value: () => undefined,
  error: (code, payload) =>
    codes.includes(code) && typeof payload.reason === "string" ? { reason: payload.reason } : unknownErrorCase,
};

const removeDecoder: Decoder<void> = {
  value: () => undefined,
  error: () => unknownErrorCase,
};

/** The request, field by field, so nothing but the documented fields reaches the host. */
function showRequest(notification: NotificationOptions): string {
  if (typeof notification !== "object" || notification === null || typeof notification.title !== "string") {
    throw new TypeError("notifications.show takes { title, body?, id?, buttons? }, such as { title: \"Export finished\" }.");
  }

  const buttons = (notification.buttons ?? []).map(button => ({ id: button.id, label: button.label }));
  return JSON.stringify({
    title: notification.title,
    body: notification.body ?? null,
    id: notification.id ?? null,
    buttons,
  });
}

/** The app's notifications. */
export const notifications: NotificationsApi = {
  show(notification: NotificationOptions, options?: CallOptions): Call<void, NotificationError> {
    return invoke<void, NotificationError>("spar", "showNotification", () => showRequest(notification), showDecoder, options);
  },

  remove(id: string, options?: CallOptions): Call<void> {
    return invoke<void, Record<never, never>>("spar", "removeNotification", () => {
      if (typeof id !== "string" || id.length === 0) {
        throw new TypeError("notifications.remove takes a notification's id, such as \"export-done\".");
      }

      return JSON.stringify({ id });
    }, removeDecoder, options);
  },
};
