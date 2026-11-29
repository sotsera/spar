// The native context menu and dialog steps of the bridge probe (M3e steps 2 and 3): plain text over the whole window
// shows a menu on the test's real right click, with an action, a separator, a checked item, a disabled item and a
// submenu; what the menu ran, a dismissal, and a click that reached the page are notes in the backend's log.
import { actions, dialogs, menus } from "@spar/app/sdk";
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

// The native dialogs step (M3e step 3): a message from the page, then the browser's alert, confirm (twice) and prompt
// (twice), one after another; the test answers each as it shows, and each answer is a note.
export const dialogSteps = () => ({
  async "native-dialogs"() {
    await note("dialogs ready");
    const message = await dialogs.message({
      title: "Delete the order?",
      text: "The order and its lines are deleted.",
      buttons: ["Delete", "Keep"],
      kind: "warning",
      default: "Keep",
      cancel: "Keep",
    }).match({ success: button => button, errors: { dismissed: () => "dismissed" } });
    await note(`dialog: message ${message}`);
    alert("The order went out.");
    await note("dialog: alert closed");
    await note(`dialog: confirm ${confirm("Send the order?") ? "OK" : "Cancel"}`);
    await note(`dialog: confirm ${confirm("Send the order?") ? "OK" : "Cancel"}`);
    const first = prompt("Name the order:", "Order 7");
    await note(`dialog: prompt ${first === null ? "cancelled" : `"${first}"`}`);
    const second = prompt("Name the order:", "Order 7");
    await note(`dialog: prompt ${second === null ? "cancelled" : `"${second}"`}`);
  },
});
