// Page tests of notifications (`@spar/app/testing`): the host's `spar.showNotification` and `removeNotification`, each
// answered with no value until a test scripts them, such as
// `spar.on(notifications.show).fail("notAllowed", { reason: "…" })`; what the page showed is read back with
// `spar.calls(notifications.show)`.
import { notifications } from "./notifications.js";
import type { CommandCodec } from "./testing.js";

const showCodec: CommandCodec = {
  contract: "spar",
  command: "showNotification",
  request: json => JSON.parse(json) as unknown,
  error: (code, payload) =>
    JSON.stringify({ code, reason: (payload as { readonly reason?: string } | undefined)?.reason ?? "" }),
};

const removeCodec: CommandCodec = { contract: "spar", command: "removeNotification", request: json => JSON.parse(json) as unknown };

/** The notifications' commands, keyed by the SDK functions the page calls. */
export const notificationCodecs: readonly (readonly [object, CommandCodec])[] = [
  [notifications.show, showCodec],
  [notifications.remove, removeCodec],
];
