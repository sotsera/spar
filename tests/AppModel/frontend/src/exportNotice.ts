import { notifications } from "@spar/app/sdk";

/** Tells the user a long export finished while the window was in the background. */
export async function exportFinished(file: string): Promise<void> {
  if (document.hasFocus()) {
    return;
  }

  await notifications.show({ title: "Export finished", body: file, id: "export" }).match({
    success: () => undefined,
    errors: {
      notAllowed: () => undefined,
      failed: error => console.warn(`No notification: ${error.reason}`),
    },
  });
}
