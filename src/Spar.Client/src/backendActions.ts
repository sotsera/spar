// The C# actions (docs/app-model.md 6.4; decision "M3e's decide-first questions", item 4): `Program.cs` declares them
// with `spar.Action<TService>(id, label, run, shortcut)`, the build reads their ids, labels and shortcuts, and the
// generated `@spar/app/actions` calls `defineBackendActions` with them. Each becomes an app-wide page action, so its
// shortcut runs from the page's one key listener and a page action with the same id throws, naming both; its `run`
// asks the host to run it (`spar.runAction`), and a failure goes to the failure hooks like any call's.
import { actions, type Actions, type ActionSpec, type Shortcut } from "./actions.js";
import { unknownErrorCase, type Decoder } from "./connection.js";
import { invoke } from "./sdk.js";

/** A C# action as the build read it. */
export interface BackendActionSpec {
  readonly label: string;
  readonly shortcut?: Shortcut;
}

const ranDecoder: Decoder<void> = {
  value: () => undefined,
  error: () => unknownErrorCase,
};

/** @internal The C# actions, made page actions; the generated `@spar/app/actions` calls it once. */
export function defineBackendActions<const T extends Record<string, BackendActionSpec>>(specs: T): Actions<T> {
  const made: Record<string, ActionSpec> = {};
  for (const id of Object.keys(specs)) {
    const spec = specs[id]!;
    const run = (): unknown => runBackendAction(id);
    made[id] = spec.shortcut === undefined ? { label: spec.label, run } : { label: spec.label, shortcut: spec.shortcut, run };
  }

  return actions.define(made) as Actions<T>;
}

/** Asks the host to run the C# action; its failure, unhandled here, reaches `configureSpar`'s `onFailure`. */
function runBackendAction(id: string): Promise<void> {
  return invoke<void, Record<never, never>>("spar", "runAction", () => JSON.stringify({ id }), ranDecoder).match({ success: () => {} });
}
