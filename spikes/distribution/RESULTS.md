# Spike: distribution formats (M4)

Run 2026-12-02, unattended (decision "M4's decide-first questions", item 2), before M4's branch exists: the spike is in
the working tree of `m3` and moves to `m4` when M3 is merged. Questions, from that item:
- What does each format give a Spar app on Windows (the single executable with a per-user registration Spar writes;
  MSIX; an MSI built with WiX) and on Linux (deb and rpm with WebKitGTK as a dependency; Flatpak on the GNOME runtime;
  AppImage)?
- With notifications, a deep link and a file association as the test of registration: what does each format register,
  and does each work right after installation?
- Per-user and per-machine installs, size, signing cost, and how an update replaces a running app.

Nothing was registered or installed on the host: every Windows step ran in a fresh Windows Sandbox (one per session),
every Linux step in a stock distribution container. The signing certificate was made in memory by the driver and
exported to `artifacts/` only; it was trusted inside the guests, never on the host.

## The probe

`Probe/` is a NativeAOT executable (2.13 MB) that appends one JSON line per start to `launches.jsonl`: its arguments,
version, path, package identity (`GetCurrentPackageFullName`) and explicit AppUserModelID. A deep link or a file
association is proved by the launch it causes, an update by the version of the next launch. `register <aumid>` and
`unregister <aumid>` write and remove the per-user registration a single executable would need:
- `HKCU\Software\Classes\sparprobe` (URL protocol, `shell\open\command` = `"exe" "%1"`);
- `HKCU\Software\Classes\.sparnote` → ProgID `com.example.DistProbe.sparnote` (with `OpenWithProgids`, the ProgID's
  `AppUserModelID`, `DefaultIcon` and command);
- `HKCU\Software\Classes\AppUserModelId\com.example.DistProbe` with `DisplayName`;
- a Start menu shortcut whose `System.AppUserModel.ID` is the app id (IShellLinkW and its IPropertyStore through
  `[GeneratedComInterface]`);
- an uninstall entry under `HKCU\…\Uninstall\com.example.DistProbe` (DisplayName, DisplayVersion, Publisher,
  InstallLocation, UninstallString, EstimatedSize, NoModify, NoRepair), then `SHChangeNotify(SHCNE_ASSOCCHANGED)`.

## Windows

`dotnet run spikes/distribution/Windows/Driver.cs -- build` publishes the probe in two versions and the Notebook,
packs and signs everything; `-- single msix msix-update msi-user msi-machine notebook` runs each session in its own
Sandbox, the guest offline. Guest: Windows 11 Enterprise Insider Preview 10.0.26100.10022, the signed-in user
`WDAGUtilityAccount`, an administrator. Tools: makeappx and signtool 10.0.26100 (Windows SDK), WiX 6.0.2 as a local
.NET tool (WiX 7 asks to accept its maintenance-fee EULA, which is the user's call; 6.0.2 asked nothing). Results:
`results/windows/`.

### Size and signing (host, 32 CPUs)

| Artifact | Bytes | Signing (signtool, local key, no timestamp) |
|---|---:|---|
| Probe executable | 2,132,480 | 198 ms, +1,736 bytes |
| Probe MSIX | 1,005,004 | 177 ms (makeappx 196 ms) |
| Probe MSI (WiX, either scope) | 860,160 | 107–111 ms, size unchanged (the signature fits the compound file's sectors); `wix build` 774–959 ms |
| Notebook executable (NativeAOT, Production) | 12,973,568 | — |
| Notebook MSIX | 5,963,253 | 225 ms (makeappx 449 ms) |
| Notebook zip (Optimal) | 6,011,878 | — |

The MSIX's signature covers its files; the MSI's covers the MSI only, so an MSI's executable needs its own signature
first (the probe's was not signed inside the MSI).

### What each format registered and what worked

| | Single exe + own registration | MSIX | MSI per user | MSI per machine |
|---|---|---|---|---|
| Install | copy 299 ms, `register` 33.9 ms in the process (357 ms with the process start) | `Add-AppxPackage` 3.7 s | `msiexec /qn` 121 s, 120 s of it the signature check (below) | the same, as SYSTEM |
| Where | `%LOCALAPPDATA%\Programs\DistProbe` | `C:\Program Files\WindowsApps\<full name>` (read-only) | `%LOCALAPPDATA%\Programs\DistProbe` | `C:\Program Files\DistProbe` |
| Registration written | the five `HKCU` entries above and the shortcut | written by the system from the manifest: `HKCUSoftwareClassessparprobe-msix` (URL Protocol) and `HKCUSoftwareClasses.sparnote`, removed with the package | the same keys under `HKCU` (WiX `HKMU`), the shortcut with its `System.AppUserModel.ID` | the same keys under `HKLM`, the shortcut in the all-users Start menu |
| Protocol link `Start-Process <scheme>:…` | launched with the URI as its argument | launched with the URI, with package identity | launched with the URI | launched with the URI |
| `.sparnote` file opened | launched with the path, no "how do you want to open" prompt | launched with the path, with package identity | launched with the path | launched with the path |
| Start menu | the shortcut, AUMID `com.example.DistProbe`; `Get-StartApps` lists it | `PFN!App`, no shortcut file | the shortcut, with the AUMID | the all-users shortcut, with the AUMID |
| Notification (toast through `ToastNotificationManager.CreateToastNotifier(aumid)`) | shown, titled "DistProbe" with the exe's icon | shown, titled "DistProbe" with the package's logo | shown, "DistProbe" with the exe's icon | shown, "DistProbe" with the exe's icon |
| Settings' installed apps | `HKCU\…\Uninstall\com.example.DistProbe` | the package | `HKLM\…\Uninstall\{product code}` (the user is an administrator) | `HKLM\…\Uninstall\{product code}` |
| Removal leaves | nothing of the registration, but the program folder: `unregister` cannot delete its own running executable | no package folder, no data folder | nothing (keys, shortcut, folder) | nothing |

Notifications without any registration: `CreateToastNotifier("com.example.DistProbe")` succeeded, `Show` raised no
error and the history counted the toast, but nothing appeared on screen and the notifier's `Setting` was empty. With
only the `HKCU\Software\Classes\AppUserModelId\<id>` key (first run, before the shortcut worked) the toast appeared, but
titled with the raw id `com.example.DistProbe` and no icon; with the Start menu shortcut it showed "DistProbe" and the
icon. So a single executable needs both the AppUserModelId key and the shortcut for a proper notification.

### Updating a running app

| Format | What happened |
|---|---|
| Single exe | Overwriting the running executable failed (`copy` exit 1). Renaming it (`DistProbe.old.exe`) and copying the new one succeeded while it ran; the next launch, through the protocol, was 2.0.0. |
| MSIX, `Add-AppxPackage` | `0x80073D02`: "the following apps need to be closed"; 1.0.0 stayed, the app kept running. |
| MSIX, `-ForceApplicationShutdown` | the app was closed and 2.0.0 installed (35.9 s); the next link ran 2.0.0. |
| MSIX, `-DeferRegistrationWhenPackagesAreInUse` | returned at once (3.2 s); the running 1.0.0 finished normally; 2.0.0 was registered once it closed and the next launch ran 2.0.0. |
| MSIX, `.appinstaller` file (`OnLaunch`, `HoursBetweenUpdateChecks="0"`, a local `file:///` URI) | installed with `Add-AppxPackage -AppInstallerFile`, without the App Installer app (absent from the guest). After the host changed the file to 2.0.0, the first start ran 1.0.0 and updated in the background (2.0.0 within 20 s); the second start ran 2.0.0. |
| MSIX downgrade | refused, `0x80073D06` (`-ForceUpdateFromAnyVersion` exists, not tried). |
| MSI major upgrade, `/qn`, app running | the Restart Manager "shut down all applications that held files in use" (the probe was ended, its wait never finished), 2.0.0 installed, exit 0; the log scheduled a reboot to delete a rollback file (`Info 1903`) without asking for one. |
| MSI downgrade | refused by `MajorUpgrade`, exit 1603. |

### MSIX per machine

`Add-AppxProvisionedPackage -Online -SkipLicense` as SYSTEM (4.5 s) provisioned the package for every user, and the
signed-in user had it registered within 5 s (`Get-AppxPackage` 1.0.0.0).

### The Notebook as an MSIX

The Notebook's Production NativeAOT executable, packed as it is (no change to the app) with a full-trust manifest,
installed in 4.1 s and started from the Start menu entry (`shell:AppsFolder\PFN!App`): it ran from
`C:\Program Files\WindowsApps\com.example.Notebook_1.0.0.0_x64__…\Notebook.exe` with its twelve WebView2 processes
(Runtime 158.0.4370.45) and showed its page (`results/windows/notebook-packaged.png`); the taskbar showed the package's
logo. Its data root, `%LOCALAPPDATA%\com.example.Notebook` to the app, was redirected by the system to
`%LOCALAPPDATA%\Packages\com.example.Notebook_<hash>\LocalCache\Local\com.example.Notebook` (logs, crashes and the
WebView2 profile). The same executable started from a plain folder afterwards wrote to the real
`%LOCALAPPDATA%\com.example.Notebook`: the two never see each other's data. Removing the package deleted its redirected
folder, data and profile included; the unpackaged copy's folder stayed.

### The signed MSI on an offline machine

Each `msiexec` spent 120 s between "Verifying package … against software restriction policy" and "has a digital
signature", with the certificate untrusted and again with it in the guest's trusted roots. The guest had no network.
Not established: the cause (presumably revocation or chain retrieval timing out) and whether a certificate from a
public CA on an online machine waits at all. The MSIX installs, signed by the same certificate, took 3–4 s.

## Linux

`Linux/build.sh` publishes the Notebook with NativeAOT in Spar's CI image (Ubuntu 24.04) and stages one tree:
`/usr/lib/com.example.Notebook/Notebook`, a launcher `/usr/bin/com.example.Notebook` (`files/launcher.sh`, which
records each start in `launches.log` and with `DISTPROBE_ONLY` set only records), the desktop file
`com.example.Notebook.desktop` (`MimeType=x-scheme-handler/sparnotebook;application/x-sparnote;`, `Exec=… %u`), the
MIME type `*.sparnote` and an icon. `rpm.sh`, `appimage.sh` and `flatpak.sh` package that tree in stock containers;
`test-pkg.sh`, `test-appimage.sh` and `test-flatpak.sh` install and run it in stock `ubuntu:24.04`, `debian:13` and
`fedora:43` containers (Docker Desktop 29.9.3, WSL 2 kernel 6.18.58.1; seccomp and `/proc` unmasked for WebKit's bwrap
sandbox, as Spar's CI container), as an ordinary user, under Xvfb and a private session bus. Results:
`results/linux/`.

### The executable

| | |
|---|---|
| Notebook, NativeAOT linux-x64 | 12,983,624 bytes, published in 141 s |
| glibc floor (highest `GLIBC_` symbol) | 2.34, although built on glibc 2.39 |
| Linked (`NEEDED`) | `libc.so.6`, `libm.so.6`, `ld-linux-x86-64.so.2` only |
| Loaded at run time | `libgtk-4.so.1`, `libwebkitgtk-6.0.so.4`, `libjavascriptcoregtk-6.0.so.1`, `libsoup-3.0.so.0`, GLib, GIO, GObject |
| Also in the publish folder | `Spar.pdb`, `Spar.Linux.pdb`, `Spar.OpenTelemetry.pdb` and `Spar.Windows.pdb` (the projects' portable symbols), not packaged here |

Because WebKitGTK and GTK are loaded at run time, nothing in the binary tells a package manager about them: the deb
and rpm name them by hand, and rpm's automatic requirements found only glibc and libm.

### Formats

| | deb | rpm | AppImage | Flatpak |
|---|---|---|---|---|
| Built with | `dpkg-deb -Zxz`, 2.9–3.2 s | `rpmbuild`, 2.5 s | appimagetool (continuous, 2026-11-06), squashfs zstd, 1.8 s; its 0.94 MB runtime is downloaded at build time | see below |
| Size | 4,942,960 | 5,289,109 | 6,707,704 | see below |
| Dependencies declared | `libwebkitgtk-6.0-4, libgtk-4-1` | `webkitgtk6.0`, `gtk4` | none: the system's WebKitGTK | the GNOME runtime |

### Installing on stock containers

| | Ubuntu 24.04 (deb) | Debian 13 (deb) | Fedora 43 (rpm) | Ubuntu 24.04 (AppImage) |
|---|---|---|---|---|
| What the manager added | 283 packages, 173 MB downloaded, 739 MB on disk | 468 packages, 327 MB, 1,238 MB | 342 packages, 293 MiB, 1 GiB | nothing; `apt install libwebkitgtk-6.0-4 libgtk-4-1` afterwards: 189 packages, 82 MB (after the test's own Xvfb tools) |
| WebKitGTK / GTK | 2.52.6 / 4.14.5 | 2.54.3 / 4.18.6 | 2.54.2 / 4.20.4 | 2.52.6 / 4.14.5 |
| Notebook under Xvfb | ran 25 s to the timeout, `ui-ready` 389 ms, web process in bwrap | ran, `ui-ready` 361 ms | ran, `ui-ready` 416 ms | ran, `ui-ready` 441 ms |
| Without WebKitGTK | — | — | — | Spar's own check: exit 3 at 9 ms, "Missing: GTK 4 … Install it with: sudo apt install libwebkitgtk-6.0-4" on stderr and in the log; "No start-up message could be shown" (no dialog tool in a minimal system) |
| Data | `~/.local/share/com.example.Notebook` (logs, WebKit, cache, crashes) | the same | the same | the same |
| Upgrade while running | 2.0.0 installed under the running process, which kept running to its end; the next link ran 2.0.0 | the same | the same | — (replacing the file is the user's) |
| Removal | the files went; the data folder in the home stayed | the same | the same, and dnf also removed 282 dependencies no longer needed (826 MiB) | — |

### The deep link and the file association

The desktop file is registered when GIO can find it in `mimeinfo.cache`, which `update-desktop-database`
(`desktop-file-utils`) writes. Neither stock container had `desktop-file-utils`, and installing the deb or the rpm with
its dependencies did not bring it:
- without the cache, `gio mime x-scheme-handler/sparnotebook` found no application, `gio open sparnotebook:…` failed
  with "Operation not supported" and the `.sparnote` file had no default application (Ubuntu, Debian; and Fedora
  checked separately with the rpm alone);
- with `desktop-file-utils` installed first, the package's own installation fired its file trigger, the cache listed
  both types and `gio open` started the launcher with the URI and with the file's path (Ubuntu, checked separately;
  Fedora, where the test's `xdg-utils` pulled it in before the checks);
- `desktop-file-utils` installed after the app did not index it: the trigger only covers packages installed later.

So a package that registers handlers depends on `desktop-file-utils` and `shared-mime-info` (desktop installations
have both). `xdg-open` found no method in every container: without a display session it falls back to text browsers.
An AppImage registers nothing; its desktop file would have to be written by the app itself (as the Windows single
executable does) or by a helper such as AppImageLauncher, not tried.

### Flatpak

Built with flatpak-builder 1.4 on the newest GNOME runtime on Flathub, `org.gnome.Platform//51` (GTK 4.24.1, WebKitGTK
2.54.3, both already in the runtime: the app carries only its executable), finish-args `--share=ipc --socket=wayland
--socket=fallback-x11 --device=dri`, exported with `flatpak build-bundle --runtime-repo=<Flathub>`:

| | |
|---|---|
| Bundle | 4,945,104 bytes (the app installed: 13.0 MB) |
| First build | the SDK and runtime downloaded from Flathub in about 12 minutes; the icon's export check failed as root in the container (bwrap cannot create its namespace there), so the bundle has no icon |
| Installing the bundle per user on stock Fedora 43 | 440 s: `org.gnome.Platform//51` 1.1 GB, `org.freedesktop.Platform.GL.default` 26.08 and its `-extra` 470 MB each, `codecs-extra` 46 MB (2.5 GB of runtimes) |
| Installing needed | a session bus, and a system bus: without them `Failed to install bundle … Could not connect: No such file or directory`, after the runtimes were already in (two runs); with a system `dbus-daemon` it installed. A desktop has both |
| Exported | `~/.local/share/flatpak/exports/share/applications/com.example.Notebook.desktop`, `Exec=/usr/bin/flatpak run … --file-forwarding com.example.Notebook @@u %u @@`, the `MimeType` line kept, the MIME package exported; flatpak warned that the exports folder was not in `XDG_DATA_DIRS` until the session sets it (`/etc/profile.d/flatpak.sh` at login) |
| GIO handlers | none found, as with the deb without `desktop-file-utils` (no `mimeinfo.cache` in the exports) |
| Data folder | `~/.var/app/com.example.Notebook/data/com.example.Notebook` (Spar's data root follows `XDG_DATA_HOME`, which Flatpak redirects) |

**The Notebook did not start in the Flatpak.** Spar's own prerequisite check (`src/Spar.Linux/Prerequisites.cs`) runs a
`bwrap` trial before starting WebKit; inside Flatpak's sandbox it failed in 1.1 ms ("No permissions to create a new
namespace"), and Spar stopped with "Start-up problem Broken: Web content sandbox", showing its dialog. Inside a Flatpak,
WebKitGTK does not run bwrap itself: it starts its web processes through the Flatpak portal's sub-sandbox
(`flatpak-spawn --sandbox`, the `org.freedesktop.portal.Flatpak` service, which the session bus activated in this run).
So the trial asks the wrong question there. Not established: whether WebKitGTK would then have started its web process
in this container (the check stopped first), and the same run on a desktop (expected the same: Flatpak's seccomp filter
refuses new user namespaces inside the sandbox; not run). Spar has no Flatpak detection anywhere today.

## Summary and proposals for M4a

Every format installed the probe and registered a deep link and a file type that worked right after installation,
with two Linux conditions (`desktop-file-utils` present; Flatpak's exports in `XDG_DATA_DIRS`). What differs is what
the app or Spar must do itself, and how updates meet a running app:

| | Windows: single exe + Spar's registration | MSIX | MSI (WiX) | deb / rpm | Flatpak | AppImage |
|---|---|---|---|---|---|---|
| Size of the Notebook | 12.97 MB exe | 5.96 MB | not built for the Notebook (probe: 0.86 MB) | 4.94 / 5.29 MB | 4.95 MB + 1.1–2.5 GB of runtimes, shared | 6.71 MB |
| Registration | Spar writes it (34 ms) and must remove it | the manifest; the system | the MSI's tables | the package's files; needs `desktop-file-utils` | exported by flatpak | none |
| Notifications show the app's name and icon | with the AppUserModelId key and the shortcut | yes | yes | (not tested) | (not tested) | (not tested) |
| Update while running | the app's own: rename, replace, relaunch | `-DeferRegistrationWhenPackagesAreInUse` or `.appinstaller` on next start; otherwise refused or the app closed | the Restart Manager closes the app | files replaced under the running app; next start is new | (not tested) | the user's |
| Where data goes | `%LOCALAPPDATA%\<id>` | redirected into the package, removed with it | `%LOCALAPPDATA%\<id>` | `~/.local/share/<id>` | `~/.var/app/<id>/data/<id>` | `~/.local/share/<id>` |
| Signing | Authenticode | required (package signature) | Authenticode; the exe separately | distribution's or the repository's | Flathub's or none | none |

Proposals, for the user to decide (not decided here):
1. **Windows: MSIX as the packaged format, and the single executable with Spar's own per-user registration as the
   unpackaged one.** MSIX gives identity, notifications, protocol and file type from the manifest, per-machine
   provisioning and updates the app can defer (no updater of Spar's); the single executable stays for portable and
   Citrix-style deployments, with `spar` writing and removing the five registrations measured here. An MSI only when
   an organisation asks for one: it adds WiX and the Restart Manager closing a running app, and gave nothing the
   other two lack in these runs.
2. **MSIX moves the data root.** A Spar app that is ever both packaged and unpackaged sees two data roots; the
   upgrade design (decision "M4's decide-first questions", item 4) has to say which one an app uses, or turn off the
   file-system redirection for the data root in the manifest (not tried).
3. **Linux: deb and rpm first, with `desktop-file-utils` and `shared-mime-info` among the dependencies, and WebKitGTK
   and GTK named by hand** (the executable links only glibc). The glibc floor of 2.34 already covers Ubuntu 22.04 and
   Debian 12 if their WebKitGTK is new enough (not checked).
4. **Flatpak needs a Spar change before it works:** the start-up check recognises a Flatpak (`/.flatpak-info`) and
   leaves the web content sandbox to WebKitGTK's own Flatpak path instead of the bwrap trial; then a run on a desktop.
5. **AppImage: not proposed.** Without bundling WebKitGTK it is a deb without the dependency and the registration;
   bundling WebKitGTK was not tried (its helper processes' paths are fixed when it is built).
6. **The publish folder carries the Spar projects' `.pdb` files on Linux,** `Spar.Windows.pdb` included: whether
   symbols ship is M4e's question, but the Linux folder should not carry the Windows host's.

## Not verified

- A standard (non-administrator) user on Windows: the guest's user is an administrator, which may be why the per-user
  MSI's uninstall entry is under HKLM.
- SmartScreen and Smart App Control: the guest is offline and the certificate self-made.
- An installation file beside the executable (the Citrix setup): not possible inside an MSIX package's read-only folder
  unless the package carries it; not tried with the MSI.
- WebView2 Runtime delivery (bootstrapper, offline installer, fixed version): not part of these runs.
