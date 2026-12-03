import * as Menu from "@radix-ui/react-dropdown-menu";
import { find, zoom } from "@spar/app/sdk";
import { NotebookPen, Search, Settings2 } from "lucide-react";
import { useEffect, useState } from "react";

/** The zoom steps the menu moves through, as a browser's are. */
const zoomSteps = [0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3];

interface TitleBarProps {
  /** What the window shows: the open page's title, or the notebook's name. */
  readonly title: string;
  /** Opens the settings; the main window has them, a page's own window does not. */
  readonly onSettings?: () => void;
}

/**
 * The window's title bar, drawn by the page (Program.cs: `TitleBar(TitleBar.Custom)`): the whole bar drags the window
 * and double-clicks maximize it; its buttons stay clickable. The empty `data-spar-caption` gets the system's minimize,
 * maximize and close buttons from Spar.
 */
export function TitleBar({ title, onSettings }: TitleBarProps) {
  return (
    <header
      data-spar-titlebar
      className="flex h-10 shrink-0 items-center gap-1 border-b border-line bg-paper pl-3 dark:border-line-dark dark:bg-paper-dark"
    >
      <NotebookPen aria-hidden className="size-4 shrink-0 text-accent dark:text-accent-dark" />
      <span className="ml-1.5 min-w-0 truncate text-[13px] text-muted dark:text-muted-dark">{title}</span>
      <div className="ml-auto flex items-center gap-0.5 pr-1">
        <ZoomMenu />
        <BarButton label="Find in page (Ctrl+F)" onClick={() => find.openBar()}>
          <Search aria-hidden className="size-4" />
        </BarButton>
        {onSettings && (
          <BarButton label="Settings (Ctrl+,)" onClick={onSettings}>
            <Settings2 aria-hidden className="size-4" />
          </BarButton>
        )}
      </div>
      <div data-spar-caption />
    </header>
  );
}

function BarButton({ label, onClick, children }: { readonly label: string; readonly onClick: () => void; readonly children: React.ReactNode }) {
  return (
    <button
      type="button"
      onClick={onClick}
      title={label}
      aria-label={label.replace(/ \(.*\)$/, "")}
      className="rounded-md p-1.5 text-muted hover:bg-line/60 hover:text-ink dark:text-muted-dark dark:hover:bg-line-dark/60 dark:hover:text-ink-dark"
    >
      {children}
    </button>
  );
}

/**
 * The window's zoom, with a menu to change it. Ctrl+wheel and Ctrl+plus, minus and 0 zoom too; Spar remembers each
 * window's zoom with its place, so the next start opens at it.
 */
function ZoomMenu() {
  const factor = useZoom();
  const percent = `${Math.round(factor * 100)} %`;
  const larger = zoomSteps.find(step => step > factor + 0.005);
  const smaller = [...zoomSteps].reverse().find(step => step < factor - 0.005);
  const item =
    "flex cursor-default items-center justify-between gap-6 rounded-md px-2.5 py-1.5 text-sm outline-none data-disabled:opacity-40 data-highlighted:bg-line/60 dark:data-highlighted:bg-line-dark/60";

  return (
    <Menu.Root modal={false}>
      <Menu.Trigger
        aria-label={`Zoom ${percent}`}
        className="rounded-md px-2 py-1 text-xs font-medium tabular-nums text-muted hover:bg-line/60 hover:text-ink dark:text-muted-dark dark:hover:bg-line-dark/60 dark:hover:text-ink-dark"
      >
        {percent}
      </Menu.Trigger>
      <Menu.Portal>
        <Menu.Content
          align="end"
          sideOffset={6}
          className="min-w-44 rounded-lg border border-line bg-sheet p-1 shadow-lg dark:border-line-dark dark:bg-sheet-dark"
        >
          <Menu.Item className={item} disabled={larger === undefined} onSelect={() => setZoom(larger)}>
            Zoom in <kbd className="text-xs text-muted dark:text-muted-dark">Ctrl +</kbd>
          </Menu.Item>
          <Menu.Item className={item} disabled={smaller === undefined} onSelect={() => setZoom(smaller)}>
            Zoom out <kbd className="text-xs text-muted dark:text-muted-dark">Ctrl −</kbd>
          </Menu.Item>
          <Menu.Item className={item} onSelect={() => setZoom(1)}>
            Actual size <kbd className="text-xs text-muted dark:text-muted-dark">Ctrl 0</kbd>
          </Menu.Item>
        </Menu.Content>
      </Menu.Portal>
    </Menu.Root>
  );
}

function setZoom(factor: number | undefined): void {
  if (factor !== undefined) {
    // A window whose zoom is off refuses it; the menu then changes nothing.
    void zoom.set(factor).match({ success: () => undefined, failure: () => undefined });
  }
}

/** The window's zoom factor, following every change, whoever made it. */
function useZoom(): number {
  const [factor, setFactor] = useState(() => zoom.get());
  useEffect(() => {
    setFactor(zoom.get());
    return zoom.onChange(setFactor);
  }, []);

  return factor;
}
