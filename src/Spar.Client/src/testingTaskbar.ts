// Page tests of the taskbar (`@spar/app/testing`): the host's `spar.setTaskbarProgress`, `clearTaskbarProgress` and
// `setTaskbarBadge`, each answered with no value, as the host answers them, and what the page asked of them read back
// with `spar.taskbarCalls()`. The taskbar's calls answer nothing, so `spar.calls` does not take them.
import { taskbar } from "./taskbar.js";
import type { CommandCodec } from "./testing.js";

/** What the page asked of its taskbar: each `setProgress` and `setBadge` request, and how many times it cleared. */
export interface FakeTaskbarCalls {
  /** Each request, `{ value }` or `{ state }`, in order. */
  readonly progress: readonly unknown[];
  /** Each request, `{ count }`, in order. */
  readonly badge: readonly unknown[];
  readonly cleared: number;
}

const setProgressCodec: CommandCodec = { contract: "spar", command: "setTaskbarProgress", request: json => JSON.parse(json) as unknown };

const clearProgressCodec: CommandCodec = { contract: "spar", command: "clearTaskbarProgress", request: json => JSON.parse(json) as unknown };

const setBadgeCodec: CommandCodec = { contract: "spar", command: "setTaskbarBadge", request: json => JSON.parse(json) as unknown };

/** The taskbar's commands, keyed by the SDK functions the page calls. */
export const taskbarCodecs: readonly (readonly [object, CommandCodec])[] = [
  [taskbar.setProgress, setProgressCodec],
  [taskbar.clearProgress, clearProgressCodec],
  [taskbar.setBadge, setBadgeCodec],
];

/** What the page asked, from the requests the fake kept for each codec. */
export function taskbarCallsOf(calls: (codec: CommandCodec) => readonly unknown[]): FakeTaskbarCalls {
  return { progress: calls(setProgressCodec), badge: calls(setBadgeCodec), cleared: calls(clearProgressCodec).length };
}
