// The notebook's actions (docs/app-model.md 6.4): each declared once, with its label and shortcut, and run by its
// shortcut anywhere in the window or from a menu. A text field keeps its own keys: "/" types a slash in the editor and
// focuses the search box elsewhere. Each window gives them what to do, since that changes with the open page; a page's
// own window has no list, so it leaves out the new page and the search.
import { actions } from "@spar/app/sdk";
import { useEffect } from "react";

/** What the window does for each action, and whether a page is open for the page's own. */
export interface NotebookActionHandlers {
  newPage?(): void;
  save(): void;
  search?(): void;
  settings(): void;
  exportPage(): void;
  print(): void;
  hasOpenPage(): boolean;
}

let handlers: NotebookActionHandlers | undefined;

const pageIsOpen = (): boolean => handlers?.hasOpenPage() ?? false;
const hasList = (): boolean => handlers?.newPage !== undefined;

export const notebookActions = actions.define({
  newPage: { label: "New page", shortcut: "Ctrl+N", run: () => handlers?.newPage?.(), enabled: hasList },
  save: { label: "Save", shortcut: "Ctrl+S", run: () => handlers?.save(), enabled: pageIsOpen },
  search: { label: "Search pages", shortcut: "/", run: () => handlers?.search?.(), enabled: hasList },
  settings: { label: "Settings", shortcut: "Ctrl+,", run: () => handlers?.settings() },
  exportPage: { label: "Export…", shortcut: "Ctrl+E", run: () => handlers?.exportPage(), enabled: pageIsOpen },
  print: { label: "Print…", shortcut: "Ctrl+P", run: () => handlers?.print(), enabled: pageIsOpen },
});

/** The window's handlers for the actions while it is shown; the newest render's. */
export function useNotebookActions(next: NotebookActionHandlers): void {
  useEffect(() => {
    handlers = next;
    return () => {
      if (handlers === next) {
        handlers = undefined;
      }
    };
  }, [next]);
}
