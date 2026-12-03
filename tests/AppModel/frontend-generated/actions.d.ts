// Not from docs/app-model.md. Stand-in for what the generator emits from the C# actions declared in Program.cs.
import type { Action } from "@spar/app/sdk";

/** The C# actions Program.cs declares with spar.Action(id, label, run, shortcut), by id. */
export interface BackendActions {
  /** Pause monitoring. */
  readonly pause: Action;
}

/** The C# actions, to put in menus.show; importing this module also makes their shortcuts work. */
export declare const backendActions: BackendActions;
