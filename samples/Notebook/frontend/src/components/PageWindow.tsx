// A page in a window of its own (Program.cs: the "page" kind), opened from a page's menu with its id as the window's
// params. It edits the page as the main window does, with the same autosave, conflicts and close guard: a save made
// in either window shows in the other.
import { windows } from "@spar/app/windows";
import { FileQuestion, X } from "lucide-react";
import { Empty, Notice, useWindowTitle } from "../App.js";
import { useNotebookActions } from "../actions.js";
import type { Notebook } from "../notebook.js";
import { PageView } from "./PageView.js";
import { TitleBar } from "./TitleBar.js";

export function PageWindow({ notebook }: { readonly notebook: Notebook }) {
  const { current } = notebook;

  // The page's own shortcuts work here as in the main window: save, export, print and the settings.
  useNotebookActions({
    save: notebook.save,
    settings: () => void notebook.editSettings(),
    exportPage: () => void notebook.exportPage(),
    print: () => void notebook.printPage(),
    hasOpenPage: () => current.kind === "open",
  });

  const title = current.kind === "open" ? current.page.title : "Notebook";
  useWindowTitle(current.kind === "open" ? `${current.page.title} — Notebook` : "Notebook");

  return (
    <>
      <div className="flex h-full flex-col">
        <TitleBar title={title} />
        <main className="flex min-h-0 flex-1 bg-sheet dark:bg-sheet-dark">
          {current.kind === "open" ? (
            <PageView
              page={current.page}
              draft={current.draft}
              save={current.save}
              onEdit={notebook.edit}
              onReload={notebook.reload}
              onKeepMine={notebook.keepMine}
              onDelete={() => void notebook.remove().then(() => windows.close())}
              mode={notebook.viewMode}
              onMode={notebook.setViewMode}
              onAddImage={notebook.addImage}
              onAddImageFile={notebook.addImageFile}
              onExport={() => void notebook.exportPage()}
              onCopy={() => void notebook.copyPage()}
              onPrint={() => void notebook.printPage()}
              onSavePdf={() => void notebook.savePdf()}
              onNotice={notebook.showNotice}
            />
          ) : current.kind === "missing" ? (
            <Empty
              icon={<FileQuestion aria-hidden className="size-8" />}
              title="This page is gone"
              text="It may have been deleted in another window."
              action={{ label: "Close this window", run: () => windows.close(), icon: <X aria-hidden className="size-4" /> }}
            />
          ) : (
            <p className="m-auto text-sm text-muted dark:text-muted-dark">Opening…</p>
          )}
        </main>
      </div>

      <Notice text={notebook.notice} onDismiss={notebook.dismissNotice} />
    </>
  );
}
