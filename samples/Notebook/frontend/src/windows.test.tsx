// The notebook's windows against a fake backend: a page opened in a window of its own, the settings modal and what it
// hands back, a page's own window, and the zoom the title bar shows.
import { pages, type Page, type PageSummary } from "@spar/app/pages";
import { preferences } from "@spar/app/preferences";
import { setColorScheme } from "@spar/app/sdk";
import { fakeSpar, type FakeSpar } from "@spar/app/testing";
import { transfer } from "@spar/app/transfer";
import { windows } from "@spar/app/windows";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { PageWindow } from "./components/PageWindow.js";
import { SettingsWindow } from "./components/SettingsWindow.js";
import { TitleBar } from "./components/TitleBar.js";
import { useNotebook, type Notebook, type NotebookPlace } from "./notebook.js";

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const welcome: Page = { id: "welcome", title: "Welcome", markdown: "# Welcome", updatedAt: "2026-11-16T09:00:00Z", revision: 3n };
const summary: PageSummary = { id: "welcome", title: "Welcome", updatedAt: "2026-11-16T09:00:00Z" };

let spar: FakeSpar;
let root: Root | undefined;
let host: HTMLElement;
let notebook: Notebook;

beforeEach(() => {
  spar = fakeSpar();
  spar.on(pages.list).succeed([summary]);
  spar.on(pages.get).succeed(welcome);
  spar.on(preferences.get).succeed({ viewMode: "Split", lastPage: "old", theme: "System" });
  spar.on(preferences.setViewMode).succeed();
  spar.on(preferences.setLastPage).succeed();
  spar.on(preferences.setTheme).succeed();
  host = document.createElement("div");
  document.body.append(host);
});

afterEach(() => {
  act(() => root?.unmount());
  root = undefined;
  host.remove();
});

function Probe({ place }: { readonly place?: NotebookPlace }) {
  notebook = useNotebook(place);
  return null;
}

function PageWindowProbe() {
  notebook = useNotebook({ page: "welcome" });
  return <PageWindow notebook={notebook} />;
}

async function render(element: React.ReactNode): Promise<void> {
  root = createRoot(host);
  await act(async () => root!.render(element));
}

async function openWelcome(): Promise<void> {
  await act(async () => notebook.open("welcome"));
  await vi.waitFor(() => expect(notebook.current.kind).toBe("open"));
}

test("a page opens in a window of its own with its id, and a refusal becomes the notice", async () => {
  await render(<Probe />);
  await openWelcome();

  await act(async () => notebook.openInWindow());
  spar.on(windows.open).fail("notOpened", { reason: "The app is closing." });
  await act(async () => notebook.openInWindow());

  expect(spar.calls(windows.open)).toEqual([{ kind: "page", params: { id: "welcome" } }, { kind: "page", params: { id: "welcome" } }]);
  expect(notebook.notice).toBe("The page did not open in its own window: The app is closing.");
});

test("saved settings change this window's view mode, and closing them without saving changes nothing", async () => {
  await render(<Probe />);
  await vi.waitFor(() => expect(spar.calls(preferences.get)).toHaveLength(1));

  await act(async () => notebook.editSettings());
  expect(notebook.viewMode).toBe("Split");
  spar.on(windows.showModal).succeed({ viewMode: "Read" });
  await act(async () => notebook.editSettings());

  expect(notebook.viewMode).toBe("Read");
  expect(spar.calls(windows.showModal)).toEqual([{ kind: "settings", params: null }, { kind: "settings", params: null }]);
});

test("a page's own window opens its page and never touches the last page", async () => {
  await render(<Probe place={{ page: "welcome" }} />);

  await vi.waitFor(() => expect(notebook.current.kind).toBe("open"));
  await act(async () => notebook.close());

  // The main window's last page ("old") is neither opened here nor replaced.
  expect(spar.calls(pages.get)).toEqual([{ id: "welcome" }]);
  expect(spar.calls(preferences.setLastPage)).toEqual([]);
});

test("a page's own window exports its page with Ctrl+E, as the main window does", async () => {
  spar.on(transfer.export).succeed("welcome.md");
  await render(<PageWindowProbe />);
  await vi.waitFor(() => expect(notebook.current.kind).toBe("open"));

  await act(async () => window.dispatchEvent(new KeyboardEvent("keydown", { key: "e", code: "KeyE", ctrlKey: true })));

  await vi.waitFor(() => expect(spar.calls(transfer.export)).toEqual([{ id: "welcome" }]));
});

test("the settings show the current choices, save both and hand the view mode to the opener", async () => {
  await render(<SettingsWindow onReady={() => undefined} />);
  await vi.waitFor(() => expect(radio("Dark")).toBeDefined());
  expect(radio("Same as the system").checked).toBe(true);
  expect(radio("Write and preview").checked).toBe(true);

  await act(async () => radio("Dark").click());
  await act(async () => radio("Preview").click());
  await act(async () => button("Save").click());

  await vi.waitFor(() => expect(spar.closedWith()).toEqual([{ viewMode: "Read" }]));
  expect(spar.calls(setColorScheme)).toEqual(["dark"]);
  expect(spar.calls(preferences.setTheme)).toEqual(["Dark"]);
  expect(spar.calls(preferences.setViewMode)).toEqual(["Read"]);
  expect(spar.calls(windows.setTitle)).toEqual([{ action: "setTitle", title: "Settings" }]);
});

test("a theme the host could not save is explained and the settings stay open", async () => {
  spar.on(setColorScheme).fail("notSaved");
  await render(<SettingsWindow onReady={() => undefined} />);
  await vi.waitFor(() => expect(radio("Light")).toBeDefined());

  await act(async () => radio("Light").click());
  await act(async () => button("Save").click());

  await vi.waitFor(() => expect(host.querySelector("[role=alert]")?.textContent).toBe("The theme applies until the notebook closes: it could not be saved."));
  expect(spar.closedWith()).toEqual([]);
});

test("Cancel and Escape close the settings without saving", async () => {
  await render(<SettingsWindow onReady={() => undefined} />);
  await vi.waitFor(() => expect(radio("Dark")).toBeDefined());

  await act(async () => button("Cancel").click());
  await act(async () => window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" })));

  // Every window action is listed under any of them: close() among them.
  const actions: readonly unknown[] = spar.calls(windows.minimize);
  expect(actions.filter(call => (call as { readonly action?: string }).action === "close")).toHaveLength(2);
  expect(spar.calls(preferences.setTheme)).toEqual([]);
  expect(spar.closedWith()).toEqual([]);
});

test("the title bar shows the window's zoom and follows each change", async () => {
  await render(<TitleBar title="Welcome" />);
  expect(button("Zoom 100 %").textContent).toBe("100 %");

  await act(async () => spar.zoom(1.25));

  expect(button("Zoom 125 %").textContent).toBe("125 %");
  expect(host.querySelector("[data-spar-titlebar]")?.textContent).toContain("Welcome");
  expect(host.querySelector("[data-spar-caption]")).not.toBeNull();
  expect(host.querySelector("[aria-label=Settings]")).toBeNull();
});

function radio(label: string): HTMLInputElement {
  const found = [...host.querySelectorAll("label")].find(element => element.textContent?.trim() === label);
  const input = found?.querySelector("input");
  if (input === null || input === undefined) {
    throw new Error(`No choice "${label}".`);
  }

  return input;
}

function button(name: string): HTMLButtonElement {
  const found = [...host.querySelectorAll("button")].find(element => (element.getAttribute("aria-label") ?? element.textContent?.trim()) === name);
  if (found === undefined) {
    throw new Error(`No button "${name}".`);
  }

  return found;
}
