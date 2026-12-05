# Spike: registration, links, file types and notifications

Run 2026-12-04 (decision "M4b's decide-first questions", item 2). Moved here from `spikes/registration/` when its
proposals were accepted (decision "The registration spike's proposals"); the probe and the drivers (`Probe/`,
`Windows/`, `Linux/`) are in git history at commit 90287e1 under `spikes/registration/`. Questions:
- What does a bare executable's per-user registration cost a standard user (no administrator rights), what does it
  leave, and does its removal work through the installed-apps entry, also with that Settings page hidden by policy?
- Can a NativeAOT app show a toast through hand-written WinRT COM, at what size, and how does a click on the toast or on
  its button reach the app, through protocol activation and through a COM activator, running and not, on the bare
  executable, the MSIX and the MSI?
- On Linux, how do `org.freedesktop.Notifications` and its actions behave against a real server, and inside a Flatpak,
  how do the notification portal, the exported scheme and the exported file types reach the app?

## Windows (`Probe/`, `Windows/`)

`dotnet run spikes/registration/Windows/Driver.cs -- build` publishes the probe (`Probe/`, NativeAOT, warnings as errors,
no suppressions) with and without its toast code, makes a code-signing certificate in memory (exported under
`artifacts/` only, never imported on the host), packs and signs `RegProbe.msix` (`Windows/msix/AppxManifest.xml`) and
builds and signs `RegProbe.msi` (WiX 6, `Windows/msi/Package.wxs`, per user or per machine, installed per user here).
`… Driver.cs -- <session>` runs a session in a fresh Windows Sandbox (Windows 11 Enterprise 26100.10022, networking off),
whose user is first taken out of Administrators as SYSTEM, signed out and connected again: `whoami /groups` then shows
Medium Mandatory Level and no Administrators group, and the probe reports `admin: False` in every line. Every write is
the guest's; nothing is registered on the host. Sessions: `bare`, `msix`, `msi`, and `diag` (why no toast appeared).
Each step runs with `wsb exec` (`Windows/guest/step.ps1`); the probe appends one JSON line per start and per event to
`C:\spar\out\launches.jsonl`. Results: `results/windows/<session>/` (the text evidence, a few screenshots as JPEG).

The probe (`RegProbe.exe`) registers itself part by part in `HKCU` (`Probe/Registration.cs`):

| Part | Keys and values |
|---|---|
| `protocol` | `Software\Classes\sparreg` (`URL:RegProbe`, `URL Protocol`, `shell\open\command` = `"exe" "%1"`) |
| `file` | `Software\Classes\.sparreg\OpenWithProgids\com.example.RegProbe.sparreg`, and that ProgID (description, `AppUserModelID`, icon, open command); `default` also sets `.sparreg`'s default value to the ProgID |
| `aumid` | `Software\Classes\AppUserModelId\com.example.RegProbe`: `DisplayName`, `IconUri` (a PNG beside the exe), `CustomActivator` when `activator` is asked for too |
| `activator` | `Software\Classes\CLSID\{4E8F2B61-…}\LocalServer32` = `"exe" -ToastActivated` |
| `shortcut` | a Start menu shortcut with `System.AppUserModel.ID` and `System.AppUserModel.ToastActivatorCLSID` |
| `entry` | `Software\Microsoft\Windows\CurrentVersion\Uninstall\com.example.RegProbe`: name, version, publisher, icon, location, size, `NoModify`, `NoRepair`, `UninstallString` and `QuietUninstallString` = `"exe" unregister com.example.RegProbe` |

### Registration and removal, as a standard user (`bare`)

| Measure | Result |
|---|---|
| `protocol,file,aumid` written | 2.7–3.4 ms (3 runs) |
| `default` (the file type's default as well) | 2.8–3.5 ms |
| `aumid,activator` | 3.6–4.0 ms |
| `aumid,activator,shortcut,entry` | 84.2–91.5 ms: the shortcut's `IShellLink` and `IPropertyStore` save is the cost |
| The installed-apps page | lists "RegProbe, 1.0.0, Spar spike, 12/4/2026" (`32-installed-apps.json`) |
| That page hidden by policy (`SettingsPageVisibility` = `hide:appsfeatures`) | `ms-settings:appsfeatures` opens Settings' Home instead; the entry is not reachable there |
| Removal through the entry's own `UninstallString`, run as the user | exit 0, 5.3–7.8 ms; every key above and the shortcut removed, the snapshot after it empty (`36-removed.json`) |
| `sparreg:hello?from=link` (`Start-Process`) | the probe started with the URI |
| `a.sparreg` with "Open with" only (no default) | the probe started with the path, **no chooser**: it is the only handler of a new extension (screenshot `16-file-open-with-only`, and `taskkill OpenWith.exe` found nothing) |
| `a.sparreg` with the default | the probe started with the path |

### Toasts from NativeAOT (`Probe/Toasts.cs`, `Probe/Activator.cs`)

No projection: `RoActivateInstance` for `Windows.Data.Xml.Dom.XmlDocument` (`IXmlDocumentIO.LoadXml`, slot 6),
`RoGetActivationFactory` for `ToastNotification` (`IToastNotificationFactory.CreateToastNotification`, slot 6),
`IToastNotification2.put_Tag` (slot 6), `IToastNotificationManagerStatics.CreateToastNotifierWithId` (slot 7),
`IToastNotifier.Show` (slot 6) and `get_Setting` (slot 8), all through function pointers. The COM activator is a
hand-made `IClassFactory` and `INotificationActivationCallback` (`{53E31837-6600-4A81-9395-75CFFE746F94}`) registered
with `CoRegisterClassObject(CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE)`.

- **Size:** the probe is 2,253,824 bytes with the toast and activator code, 2,238,976 without: **14,848 bytes** (0.7 %).
- **Show takes 16–36 ms** in a fresh process (the WinRT factories' first use included).
- **`get_Setting` is not a reliable gate:** it failed with `0x80070490` for the first toast of an AUMID that had just
  been registered (`diag`, `msi` t1) while the toast was shown, and returned 0 (enabled) for the later ones.
- **The `AppUserModelId` key with `DisplayName` and `IconUri` is enough for the app's name and icon,** with no Start
  menu shortcut (`diag`, and `bare` t1–t5 before the shortcut existed: screenshot `21-com-body-not-running-centre`).
  This differs from `spikes/distribution`, whose key had `DisplayName` without `IconUri` and whose toast showed the raw
  ID until the shortcut existed.
- **An unregistered AUMID still shows** (in the notification centre, under the raw ID `com.example.RegProbe`, no icon;
  screenshot `11-toast-unregistered-centre`), and a click on it does nothing. **After the probe removed its keys, a toast
  is dropped silently:** `Show` succeeded and the centre stayed empty (`37-toast-after-removal-centre`).
- **Banners show in Windows Sandbox as a standard user,** with the app's name, icon and button, about 1.5 s after
  `Show` (`diag-banner`), and are gone well before 12 s, when the first run's screenshots were taken. The banner and the
  notification centre are invisible to UI Automation and to `EnumWindows` from the `wsb exec` process (the run's root
  had only the taskbar and the desktop), so the click step opens the centre (Win+N) and clicks the newest toast by
  position on the Sandbox's 1520×823 screen: its body, or its chevron and then its button (a click on the banner itself
  was not tried). `SHQueryUserNotificationState` was 5 (accepts notifications) for the standard user and 7 (`QUNS_APP`)
  for the administrator.

### A click on a toast, every format (`bare`, `msix`, `msi`)

Protocol toasts carry `activationType="protocol"` with `sparreg:toast?tag=…&part=body` (the button: `part=button`;
`sparreg-msix:` in the package). COM toasts carry plain `launch` and button `arguments`, and reach the activator.

| Format | Activation | Running? | Click | What reached the probe |
|---|---|---|---|---|
| bare | protocol | no | body, button | a new process with `sparreg:toast?tag=t1&part=body` / `…t2&part=button` |
| bare | protocol | yes | body | **a new process** with the URI; the running one saw nothing |
| bare | COM, `CustomActivator` on the AUMID key, no shortcut | no | body | COM started `"exe" -ToastActivated -Embedding`; `Activate` with `tag=t3&part=body` 3–5 ms after it registered its class |
| bare | COM, same | yes | button | `Activate` with `tag=t4&part=button` **inside the running process**, no new process |
| bare | COM, shortcut with `ToastActivatorCLSID` as well | no | body | as without the shortcut |
| MSIX | protocol (`uap:Protocol`) | no | body | a new packaged process with the URI |
| MSIX | COM (`com:ExeServer` with `-ToastActivated`, `desktop:ToastNotificationActivation`) | no / yes | body / button | as the bare executable's COM rows, inside the package |
| MSI (per user, `HKMU` keys, shortcut with both properties) | protocol | no | body | a new process with the URI |
| MSI | COM | no / yes | body / button | as the bare executable's COM rows |

Links and files on the packages: `sparreg-msix:` and `b.sparregmsix` started the packaged probe, `sparreg:` and
`a.sparreg` the MSI's. Removal (`Remove-AppxPackage`, `msiexec /x`) left no key, shortcut or package
(`18-removed.json`, `16-removed.json`). The MSI install took 122 s, of which 120 s waiting at "Verifying package
against software restriction policy" with no network (pitfall "An MSI on an offline machine waits 120 s"); the rest
took about 2 s.

## Linux (`Linux/`)

`Linux/setup.sh` (as root) adds dunst 1.9.2, xdg-desktop-portal 1.18.4 with its GTK backend 1.15.1, Flatpak 1.14.6 and
flatpak-builder 1.4.2 to Spar's Linux CI image (Ubuntu 24.04.5, GLib 2.80), in a container with `/dev/fuse` and
`SYS_ADMIN` for the document portal. `Linux/run.sh` (as the image's user, core limit 1 byte) installs GNOME 51 per user
from Flathub, builds and installs the probe's Flatpak (`com.example.RegProbe.json`: `--socket=fallback-x11`,
`--share=ipc`, no `--talk-name`, no filesystem access), then runs `Linux/session.sh` under Xvfb on a private session bus
whose service folders include Flatpak's exports, with `XDG_RUNTIME_DIR=/run/user/1000`. dunst is the notification
server; `dunstctl action 0` clicks the newest notification's body, `dunstctl context` with a menu script picks its
"Open" button. Each step first closes every notification and waits 4 s. The probe (`files/regprobe.py`) logs one JSON
line per start and event: `results/linux/launches.jsonl` on the host, `flatpak-launches.jsonl` from the sandbox's data
folder; `monitor.txt` is `dbus-monitor` on the notification, portal and `org.freedesktop.Application` interfaces.
`REGPROBE_EXEC_ONLY=1` repeats it with the main desktop file not `DBusActivatable` (`results/linux-exec-only/`).

| Step | What | Result |
|---|---|---|
| H1, H2 | fdo `Notify` (actions `default` "Show" and `open` "Open", hint `desktop-entry`) from a host process that stays | `ActionInvoked (id, 'default')` for the body, `(id, 'open')` for the button, to the sending connection |
| H3 | the same, the process gone | the server emits `ActionInvoked` to a name that no longer exists: nothing starts |
| H4–H6 | portal `AddNotification` from a host process | shown (through the GTK backend, which calls fdo `Notify`); the clicks reach the backend, then nothing reaches the app, running or not: without systemd the portal finds no app ID for a host process |
| H7 | GNotification from a host GApplication | GLib used fdo; the body's click ran `app.default` with its target |
| F1 | the Flatpak's exports | the exported desktop file is the default for `x-scheme-handler/sparreg` and `application/x-sparreg`, and `a.sparreg` has that MIME type from the exported shared-mime-info file |
| F2 | `gio open sparreg:hello?from=link` | `DBusActivatable`: `org.freedesktop.Application.Open(["sparreg:hello?from=link"])` to the app's name, starting it; exec-only: `flatpak run … --file-forwarding` with the URI as the argument |
| F3 | `gio open ~/a.sparreg` | both ways the app got `file:///run/user/1000/doc/<id>/a.sparreg`, a document-portal path, **readable inside the sandbox** ("note") |
| F3b | the second, Exec-only desktop file (`com.example.RegProbe.Exec.desktop`) | the same: the URI as the argument, the file through the document portal and readable |
| F4 | fdo `Notify` from inside the sandbox | `ServiceUnknown`: blocked without `--talk-name=org.freedesktop.Notifications` |
| F5 | portal from the sandbox, the app running | the body: `ActivateAction("default", ["f5"])` on the app's bus name; the button: `ActivateAction("open", ["f5b"])` |
| F5c | portal from the sandbox, the app gone | D-Bus activation through the exported `com.example.RegProbe.service` started the app, which got `ActivateAction("default", ["f5c"])` |
| F6–F8 | GNotification from the sandbox (GLib's portal backend), running and gone, body and button | the action with its target each time; gone: started through D-Bus activation first |

The exec-only variant gave the same F4–F8 results: the portal starts an app that is not running through its exported
D-Bus service file, whether or not its desktop file says `DBusActivatable`.

## Not tested

- A click on a banner rather than in the notification centre, and banners on a real desktop.
- GNOME Shell's and KDE Plasma's notification servers, and the portal for a host (deb, rpm) app on a desktop that runs
  apps in systemd scopes, where the portal can name the app: already a check that needs the user (decision "M4b's
  decide-first questions", item 10).
- Windows 10, ARM64, a per-machine MSI, and an MSIX installed for all users.
- Another handler for the same extension present ("Open with" only may then show the chooser).
- A click that arrives while the app is starting or closing.

## What it means for M4b (proposed; for the user)

1. **Toast clicks go through a COM activator on every Windows format, not protocol activation.** It reaches the
   running instance in-process (protocol activation always starts a second process, which Spar would then hand over
   through its single-instance pipe), and it starts the app with `-ToastActivated -Embedding` when it is not running,
   which Spar turns into an `OnNotification` call once the page is ready (decision item 5). Protocol activation would
   also make a toast's click indistinguishable from a link any web page can open, so notification data would arrive
   through the deep-link channel; with COM, only the notification platform calls the activator.
2. **The activator's registration:** the AUMID key's `CustomActivator` and `CLSID\{…}\LocalServer32` = `"exe"
   -ToastActivated` (the bare executable in `HKCU`, the MSI in `HKMU`); the MSIX manifest's `com:ExeServer` and
   `desktop:ToastNotificationActivation`. No Start menu shortcut is needed. The CLSID is derived from the app ID by the
   build (a name-based UUID), so the three formats and every version agree. The host registers its class object at
   start only when notifications are declared.
3. **A bare executable that declares `spar.Notifications()` writes its AUMID key and activator on start** (3–4 ms,
   rewritten when the path changes, removed by `--spar-unregister`), even without `spar.Registration(…)`: without the
   key a toast shows under the raw ID and its click does nothing, and after removal toasts vanish. Skipped with package
   identity or the MSI's marker, as decided for registration (item 6). The alternative is to make `Notifications()`
   on a bare executable require `Registration(…)`.
4. **`INotifications.ShowAsync` reports a failure only when `Show` fails;** it does not read `IToastNotifier.Setting`,
   which failed for a working AUMID's first toast.
5. **Hand-written WinRT for toasts,** about 15 KB, in line with decision "CsWinRT 3.0 preview: not now".
6. **The bare executable's registration as decided (item 6), without a Start menu shortcut:** the keys cost 3–4 ms,
   the shortcut 80 ms more. The installed-apps entry's `UninstallString` and `QuietUninstallString` are the exe with
   `--spar-unregister`, which worked as a standard user and with the page hidden by policy.
7. **"Open with" only stays the default for file types (item 3):** for a new extension it opens the app without a
   chooser.
8. **Linux, inside a Flatpak: notifications through the portal**, never fdo directly (blocked without `--talk-name`).
   A click arrives as `org.freedesktop.Application.ActivateAction(<action>, [<target>])` on the app ID's bus name,
   running or not. Spar's host owns that name and exports `org.freedesktop.Application` itself through GDBus,
   without GApplication (whose uniqueness waits forever on a hung instance; decision "Linux start-up: prerequisites,
   single instance, theme and the software-GPU default"). The Flatpak exports `<app id>.service`, whose `Exec` starts
   the app so that D-Bus activation can deliver a click after exit. The desktop file keeps `Exec` and is not
   `DBusActivatable`, so links and files keep arriving as arguments through Spar's single-instance socket; files come
   through the document portal, readable in the sandbox.
9. **Linux, outside a Flatpak (deb, rpm, the bare executable): fdo `Notify` directly,** with the `desktop-entry` hint
   and the buttons as actions; a click reaches a running app through `ActionInvoked`. A click after the app exited is
   not delivered there; the documentation says so. If the real-desktop check (item 10) shows the portal naming host
   apps on GNOME and KDE, the packages can move to the portal and a D-Bus service file later.
10. **Tests (item 8):** the Windows Sandbox lane checks a toast through `ToastNotificationHistory`, a screenshot of its
    banner, and a click on it in the notification centre by position, because neither the banner nor the centre is
    visible to UI Automation from `wsb exec`. The Linux container lane uses dunst as a real server and `dunstctl` to
    click, in a container with `/dev/fuse`, `SYS_ADMIN` and an `XDG_RUNTIME_DIR` for the document portal; unit tests
    keep the fake server on the private bus.
