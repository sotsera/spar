import { windows } from "@spar/app/windows";
import { StrictMode, useCallback, useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App.js";
import { PageWindow } from "./components/PageWindow.js";
import { SettingsWindow } from "./components/SettingsWindow.js";
import { useNotebook } from "./notebook.js";
import { describeFailure, startSpar } from "./spar.js";
import "./styles.css";

let report: (message: string) => void = () => undefined;
const connection = startSpar(error => report(describeFailure(error)));

/** The main window: the list of pages and the open one. */
function MainRoot() {
  const notebook = useNotebook();
  report = notebook.showNotice;

  // The page is usable once the first render is on screen: tell the host, which removes the splash (index.html) first.
  useEffect(() => connection.ready(), []);

  return <App notebook={notebook} />;
}

/** A page's own window: its params name the page; without them it shows that the page is gone. */
function PageRoot() {
  const [id, setId] = useState<string | null>();

  useEffect(() => {
    void windows.params<{ readonly id: string }>().match({
      success: params => setId(params?.id ?? null),
      failure: () => setId(null),
    });
  }, []);

  if (id === undefined) {
    return null;
  }

  return <PageWindowRoot id={id ?? ""} />;
}

function PageWindowRoot({ id }: { readonly id: string }) {
  const notebook = useNotebook({ page: id });
  report = notebook.showNotice;
  useEffect(() => connection.ready(), []);

  return <PageWindow notebook={notebook} />;
}

/** The settings, a modal window: ready once it has read the current choices. */
function SettingsRoot() {
  const ready = useCallback(() => connection.ready(), []);
  return <SettingsWindow onReady={ready} />;
}

/** Each window of the app shows the same frontend at its own route (Program.cs), and this picks its view. */
function Root() {
  switch (location.pathname) {
    case "/page":
      return <PageRoot />;
    case "/settings":
      return <SettingsRoot />;
    default:
      return <MainRoot />;
  }
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <Root />
  </StrictMode>,
);
