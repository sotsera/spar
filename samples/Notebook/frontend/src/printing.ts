// Printing the open page (docs/app-model.md 3.8): the system's print dialog, or a PDF saved where the person chooses.
// The window's print styles (App.tsx, PageView.tsx) leave only the page's rendered preview on paper. Each resolves with
// the line to tell the person, or undefined when there is nothing to say (printed, or the dialog closed).
import { print } from "@spar/app/sdk";

/** Opens the print dialog for the open page. */
export async function printPage(): Promise<string | undefined> {
  return print.show().match({
    success: (): string | undefined => undefined,
    errors: {
      dismissed: (): string | undefined => undefined,
      noPrinter: () => "No printer is set up on this computer. Save the page as a PDF instead.",
      unavailable: e => `Printing is not available here: ${e.reason}`,
      failed: e => `Not printed: ${e.reason}`,
    },
    failure: () => "Not printed: the notebook could not be reached.",
  });
}

/** Saves the open page as an A4 PDF, named after its title, where the person chooses. */
export async function savePageAsPdf(title: string): Promise<string | undefined> {
  return print.toPdf({ title: `Save “${title}” as PDF`, suggestedName: `${fileName(title)}.pdf` }).match({
    success: (file): string | undefined => `Saved as ${file.name}.`,
    errors: {
      dismissed: (): string | undefined => undefined,
      busy: (): string | undefined => undefined,
      noPrinter: (): string | undefined => undefined,
      accessDenied: e => `${e.path} cannot be written.`,
      unavailable: e => `No save dialog here: ${e.reason}`,
      failed: e => `The PDF was not saved: ${e.reason}`,
    },
    failure: () => "The PDF was not saved: the notebook could not be reached.",
  });
}

/** A title as a file name: the characters no file name may hold become dashes. */
export function fileName(title: string): string {
  const name = title.replace(/[\\/:*?"<>|]/g, "-").trim();
  return name.length > 0 ? name : "Page";
}
