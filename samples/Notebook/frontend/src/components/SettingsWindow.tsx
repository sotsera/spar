// The notebook's settings, in a modal window of its own (Program.cs: the "settings" kind). It may call only the
// preferences contract; Spar's own page commands (the colour scheme, closing its window) stay allowed.
import { preferences, type Theme, type ViewMode } from "@spar/app/preferences";
import { diagnostics, setColorScheme, type ColorScheme } from "@spar/app/sdk";
import { windows } from "@spar/app/windows";
import { Columns2, Eye, LifeBuoy, Monitor, Moon, PencilLine, Sun } from "lucide-react";
import { useEffect, useState, type FormEvent, type ReactNode } from "react";

/** What the settings window hands its opener when the person saves. */
export interface SettingsResult {
  readonly viewMode: ViewMode;
}

const themes: ReadonlyArray<readonly [Theme, string, ReactNode]> = [
  ["System", "Same as the system", <Monitor key="system" aria-hidden className="size-4" />],
  ["Light", "Light", <Sun key="light" aria-hidden className="size-4" />],
  ["Dark", "Dark", <Moon key="dark" aria-hidden className="size-4" />],
];

const viewModes: ReadonlyArray<readonly [ViewMode, string, ReactNode]> = [
  ["Write", "Write", <PencilLine key="write" aria-hidden className="size-4" />],
  ["Split", "Write and preview", <Columns2 key="split" aria-hidden className="size-4" />],
  ["Read", "Preview", <Eye key="read" aria-hidden className="size-4" />],
];

/** Spar's name for a theme: the host and every open window take it, and the next start shows it from its first frame. */
const schemeOf: Record<Theme, ColorScheme> = { System: "system", Light: "light", Dark: "dark" };

export function SettingsWindow({ onReady }: { readonly onReady: () => void }) {
  const [theme, setTheme] = useState<Theme>();
  const [viewMode, setViewMode] = useState<ViewMode>();
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<string>();
  const [sent, setSent] = useState<string>();

  useEffect(() => {
    void windows.setTitle("Settings").match({ success: () => undefined, failure: () => undefined });
    void preferences.get().match({
      success: current => {
        setTheme(current.theme);
        setViewMode(current.viewMode);
      },
      failure: () => setProblem("The settings could not be read."),
    }).finally(onReady);
  }, [onReady]);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        windows.close();
      }
    };

    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (theme === undefined || viewMode === undefined) {
      return;
    }

    setSaving(true);
    const saved = await save(theme, viewMode);
    if (saved !== undefined) {
      setProblem(saved);
      setSaving(false);
      return;
    }

    windows.closeWith({ viewMode } satisfies SettingsResult);
  };

  return (
    <form onSubmit={event => void submit(event)} className="flex h-full flex-col bg-sheet p-5 dark:bg-sheet-dark">
      <h1 className="text-base font-semibold">Settings</h1>

      <Choices legend="Theme" name="theme" options={themes} value={theme} onChange={setTheme} />
      <Choices legend="Pages open in" name="view" options={viewModes} value={viewMode} onChange={setViewMode} />

      <fieldset className="mt-4">
        <legend className="mb-2 text-sm font-medium">Help</legend>
        <div className="flex items-center gap-3">
          <button
            type="button"
            onClick={() => void collect().then(setSent)}
            className="inline-flex items-center gap-1.5 rounded-md border border-line px-3 py-1.5 text-sm font-medium hover:bg-line/60 dark:border-line-dark dark:hover:bg-line-dark/60"
          >
            <LifeBuoy aria-hidden className="size-4" />
            Send diagnostics…
          </button>
          <p aria-live="polite" className="min-w-0 truncate text-xs text-muted dark:text-muted-dark">
            {sent ?? "Logs and crash reports in one zip, for support."}
          </p>
        </div>
      </fieldset>

      {problem !== undefined && (
        <p role="alert" className="mt-3 text-sm text-red-600 dark:text-red-400">
          {problem}
        </p>
      )}

      <div className="mt-auto flex justify-end gap-2 pt-4">
        <button type="button" onClick={() => windows.close()} className="rounded-md px-3 py-1.5 text-sm font-medium hover:bg-line/60 dark:hover:bg-line-dark/60">
          Cancel
        </button>
        <button
          type="submit"
          disabled={saving || theme === undefined}
          className="rounded-md bg-accent px-3 py-1.5 text-sm font-medium text-white shadow-sm hover:bg-accent/90 disabled:opacity-60 dark:bg-accent-dark dark:text-paper-dark"
        >
          Save
        </button>
      </div>
    </form>
  );
}

/**
 * Packs the notebook's logs and crash records into a zip saved where the person chooses, to send to whoever helps them.
 * Called from the button's own click: the SDK reads the user's action there. Resolves with the line to show.
 */
async function collect(): Promise<string | undefined> {
  return diagnostics.collect({ title: "Save diagnostics" }).match({
    success: file => `Saved ${file.name}. Attach it to your message.`,
    errors: {
      dismissed: () => undefined,
      accessDenied: e => (e === undefined ? "That folder cannot be written." : `${e.path} cannot be written.`),
      unavailable: e => `No save dialog here: ${e.reason}`,
      busy: () => undefined,
      inUse: () => "Another program holds that file.",
      notFound: () => "That folder is gone.",
      grantExpired: () => undefined,
      failed: e => `Not saved: ${e.reason}`,
      notAllowed: e => `Not saved: ${e.reason}`,
    },
    failure: () => "Not saved: the notebook could not be reached.",
  });
}

/** Saves both choices; resolves with what to tell the person when one was not saved, or undefined. */
async function save(theme: Theme, viewMode: ViewMode): Promise<string | undefined> {
  const scheme = await setColorScheme(schemeOf[theme]).match({
    success: (): string | undefined => undefined,
    errors: { notSaved: () => "The theme applies until the notebook closes: it could not be saved." },
    failure: () => "The theme could not be changed.",
  });
  const remembered = await preferences.setTheme(theme).match({ success: () => true, failure: () => false });
  const mode = await preferences.setViewMode(viewMode).match({ success: () => true, failure: () => false });
  if (scheme !== undefined) {
    return scheme;
  }

  return remembered && mode ? undefined : "The settings could not be saved.";
}

interface ChoicesProps<T extends string> {
  readonly legend: string;
  readonly name: string;
  readonly options: ReadonlyArray<readonly [T, string, ReactNode]>;
  readonly value: T | undefined;
  readonly onChange: (value: T) => void;
}

function Choices<T extends string>({ legend, name, options, value, onChange }: ChoicesProps<T>) {
  return (
    <fieldset className="mt-4">
      <legend className="mb-2 text-sm font-medium">{legend}</legend>
      <div className="grid grid-cols-3 gap-2">
        {options.map(([option, label, icon]) => (
          <label
            key={option}
            className="flex cursor-pointer flex-col items-center gap-1.5 rounded-lg border border-line px-2 py-3 text-center text-xs has-focus-visible:ring-2 has-focus-visible:ring-accent/50 has-checked:border-accent has-checked:bg-accent/10 has-checked:text-accent dark:border-line-dark dark:has-checked:border-accent-dark dark:has-checked:bg-accent-dark/15 dark:has-checked:text-accent-dark"
          >
            <input type="radio" name={name} value={option} checked={value === option} onChange={() => onChange(option)} className="sr-only" />
            {icon}
            {label}
          </label>
        ))}
      </div>
    </fieldset>
  );
}
