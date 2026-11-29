// The native context menu step of the bridge probe (M3e step 2): plain text over the whole window shows a menu on the
// test's real right click, with an action, a separator, a checked item, a disabled item and a submenu; what the menu
// ran, a dismissal, and a click that reached the page are notes in the backend's log.
import { actions, menus } from "@spar/app/sdk";
import { probe } from "@spar/app/probe";

const note = text => probe.note(text).unwrap();

export const menuSteps = () => ({
  async "native-menu"() {
    const target = document.createElement("div");
    target.textContent = "Context menu target";
    target.style.cssText = "position:fixed;inset:0;width:100vw;height:100vh;margin:0;z-index:10;user-select:none";
    document.body.append(target);

    let ran = "nothing";
    let wrap = true;
    const own = actions.define({ search: { label: "Search", shortcut: "Ctrl+K", run: () => { ran = "search"; } } });
    const items = () => [
      own.search,
      "-",
      { label: "Wrap lines", checked: wrap, run: () => { wrap = !wrap; ran = `wrap ${wrap ? "on" : "off"}`; } },
      { label: "Disabled item", enabled: false, run: () => { ran = "disabled item"; } },
      { label: "More", items: [{ label: "Inside", run: () => { ran = "inside"; } }] },
    ];

    target.addEventListener("click", () => void note("page click"));
    target.addEventListener("contextmenu", event => {
      event.preventDefault();
      void menus.show(event, items()).match({
        success: () => note(`menu: chose ${ran}`),
        errors: { dismissed: () => note("menu: dismissed") },
        failure: error => note(`menu: ${error.kind} ${error.code}`),
      });
    });
    await note("native menu ready");
  },
});
