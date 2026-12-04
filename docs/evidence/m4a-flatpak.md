# M4a step 7: the Flatpak

Decisions "Flatpak: the user's choices (M4a step 7)" and "Flatpak: the implementation's choices (M4a step 7)". Run on
2026-12-03 in Spar's CI image (`eng/linux-ci/Dockerfile`) with `flatpak` 1.14.6 and `flatpak-builder` 1.4.2 added
from Ubuntu 24.04, under Docker Desktop's WSL 2 kernel, as the image's own user; the GNOME runtime and SDK 51
(`org.gnome.Platform//51`: GTK 4.24.1, WebKitGTK 2.54.3) installed per user from Flathub. The apps ran under Xvfb and a
private session bus (`dbus-run-session`), with a system bus started in the container for Flatpak itself. Scripts
`spikes/packaging/Flatpak/build.sh` (the spike's hand-written manifest), `run.sh` (install, run, a second launch,
SIGTERM, remove) and `upgrade.sh` (upgrade while running, downgrade); trimmed output in
`spikes/packaging/results/flatpak/`.

## The spike: a hand-written Flatpak of WindowHost

`build.sh` wrote the files Spar would write for WindowHost's NativeAOT publication (the manifest, the desktop file, the
metainfo, the icon) and ran `flatpak-builder` and `flatpak build-bundle`. Three findings:

1. **AppStream needs a main category.** The first build stopped in flatpak-builder's AppStream compose step with
   `no-valid-category`: the desktop file had no `Categories=`. With `Categories=Utility;` it built (0.5 s for the
   build, the publication already made). This became `SparAppCategories` (user decision 4).
2. **Spar's bwrap trial fails inside the sandbox**, as the distribution spike had found; the host's Flatpak path now
   skips it (`/.flatpak-info`), and the log says so: "Inside a Flatpak: WebKitGTK sandboxes the web content through
   the Flatpak portal; no bwrap trial."
3. **Under the C locale the app aborted before its window** (`spike-c-locale/`): with no `LANG` or `LC_*` set, as in the
   container, WebKit's `flatpak-spawn --sandbox …` printed "flatpak-spawn: Invalid byte sequence in conversion input"
   and the app ended with exit 134 (SIGABRT), on the first launch and on the second. `flatpak-spawn` passes every
   environment variable as an `--env=` argument, and Flatpak sets `PS1` to a prompt holding 📦, which GLib cannot
   convert under the C locale. With `LC_CTYPE=C.UTF-8` exported (`spike-utf8/`) the same bundle started to `ui-ready`
   in 617 ms. The host now sets the character type itself inside a Flatpak when the locale is C or POSIX.

In the sandbox the app is process 2; WebKit's network process is its child, and its web process is started by the
Flatpak portal (`flatpak-portal` → `bwrap` → `WebKitWebProcess`), outside the app's process tree. After SIGTERM no
WindowHost or WebKit process was left.

## The SDK's Flatpak

`dotnet publish tests/apps/WindowHost -c Release -r linux-x64 -p:SparPackages=flatpak -p:Version=<v>` from Spar's
source tree, for 1.2.0, 1.3.0 and 1.1.0: 19 s, 15 s and 18 s, NativeAOT included, unsigned.

| Output | Bytes |
|---|---:|
| `WindowHost-1.2.0-x64.flatpak` | 2,386,688 |
| `WindowHost-1.3.0-x64.flatpak` | 2,387,360 |
| `WindowHost-1.1.0-x64.flatpak` | 2,387,136 |

The manifest Spar wrote (`sdk-files/com.example.tests.WindowHost.json`) names `org.gnome.Platform` 51 and its SDK,
`command` `WindowHost`, the eight default finish arguments and one `simple` module; flatpak-builder's `metadata`
holds them as `shared=ipc;`, `sockets=x11;wayland;fallback-x11;` (Flatpak lists `x11` with `fallback-x11` and uses it
only without Wayland), `devices=dri;`, the three session-bus names and logind on the system bus. The build folder holds
`lib/com.example.tests.WindowHost/WindowHost`, the `/app/bin/WindowHost` link, the desktop file, the metainfo, the
icon in each size up to 256 px, and the AppStream catalogue flatpak-builder composed from the metainfo
(`share/app-info/xmls/com.example.tests.WindowHost.xml.gz`).

### Installed, started and removed (`sdk-run/`)

`run.sh`, with no `LANG` or `LC_*` in the environment:

- `flatpak install --user` of the 1.2.0 bundle: 1.8 s, branch `stable`, 6.5 MB installed. The exported desktop file's
  `Exec` is `/usr/bin/flatpak run --branch=stable --arch=x86_64 --command=WindowHost com.example.tests.WindowHost`,
  with `Icon` and `StartupWMClass` the app id; the icons and the metainfo are exported.
- `flatpak run`: "Inside a Flatpak with the C locale: LC_CTYPE=C.UTF-8, so WebKit's flatpak-spawn reads the sandbox's
  environment." at 5.8 ms, the bwrap trial skipped, the window at 304 ms, `ui-ready` at 635 ms. The data root is
  `~/.var/app/com.example.tests.WindowHost/data/com.example.tests.WindowHost`. Without a Settings portal, a tray or a
  system bus in the container, the theme fell back to light and the power events were unavailable, each logged.
- A second `flatpak run` while the first ran: handed to the running instance in 108 ms, exit 0; the first presented
  its window. The second logs "process 0" as the running instance's id: the sandboxes' process ids differ.
- SIGTERM: the page's close guard answered at once and the app exited; no WindowHost or WebKit process was left.
- `flatpak uninstall --user`: 0.6 s; the exported desktop file is gone and the data folder (2.4 MB) stays.

### Upgrade and downgrade (`sdk-upgrade/`)

`upgrade.sh`, in one session:

| Step | Result |
|---|---|
| 1.2.0 installed and started | `ui-ready` at 619 ms |
| 1.3.0 installed while 1.2.0 runs | 2.3 s, exit 0; `flatpak ps` lists the running instance, which went on until SIGTERM (exit 0) |
| 1.3.0 started | "Upgrade from 1.2.0 to 1.3.0: the app's upgrade hook runs", done in 0 ms; `ui-ready` at 598 ms |
| 1.1.0 installed over 1.3.0 | 2.1 s, exit 0, no question asked |
| 1.1.0 started | "Start-up problem NewerData … last used by version 1.3.0 … Exit code 12", and the problem's dialog shown; `app-version.json` still says 1.3.0 |

The dialog waited for an answer, as the start-up problem's dialog is designed to; the script's SIGTERM ended it (exit
143), so exit 12 itself was not seen here, as with the deb and the rpm (`docs/evidence/m4a-linux-packages.md`).

## flatpak-builder's two options (`builder-checks/`)

The spike's manifest built again from a folder named `Äpp check`:

| Run | Result |
|---|---|
| no `LANG` or `LC_*`, `--disable-rofiles-fuse` | exit 1 at once: "Option parsing failed: Invalid byte sequence in conversion input" |
| `LC_ALL=C.UTF-8`, rofiles-fuse left on | exit 1 at the module's first command: "Build directory …/state/rofiles/rofiles-… not initialized, use flatpak build-init" |
| `LC_ALL=C.UTF-8`, `--disable-rofiles-fuse` (what Spar runs) | exit 0 |

## Package tests

`Spar.PackageTests`' `LinuxPackagesTests` in the same container (the tree copied with `run.sh copy`, git added to the
image and the copy committed inside the container, because the fixture compares `git status` before and after
packing): 6 of 6 passed in 56 s after the pack. The new Flatpak test publishes a second new app from `Flatpak Äpp`
with `SparPackages=flatpak`, `SparAppCategories=Office;Finance` and `SparFlatpakPermissions=--share=network` in
9.4 s (6,318,672 B executable, 2,410,696 B bundle), then reads flatpak-builder's build folder: the executable's bytes,
no `.dbg`, `Exec=Ledger` and the categories, the 256 px icon, the metainfo's developer and release, the composed
AppStream catalogue, and `metadata` with the runtime, the command, the tray and logind names, and `ipc` and `network` in `shared`.
The wrong requests include an app id of two parts, refused with SPAR148 before NativeAOT (0.9 s). The first run found
two faults in the test itself: `-p:SparAppId=Ledger` is refused earlier by SPAR130 (an app id needs two parts), and a
search for a folder named `flatpak` also found AppStream's `app-info/icons/flatpak`.

Installed sizes in the container's user installation: `org.gnome.Platform//51` 1.1 GB, `org.gnome.Sdk//51` 2.5 GB, and
the two `org.freedesktop.Platform.GL.default` 26.08 extensions about 470 MB each; the repository holding them is 3.8 GB.

## Not verified here

- A real desktop: the tray icon through `org.kde.StatusNotifierItem-2-1`, the file manager, the portals (file dialogs,
  Settings, the camera), logind's signals, Wayland, a software centre's page. A row in the plan's "Checks that need the
  user at the PC".
- Installing a bundle on a machine without the runtime, which fetches it from Flathub (`--runtime-repo`); the container
  already had it.
- `linux-arm64` (`aarch64`), a system-wide install, and an app with `SparFlatpakPermissions` run in the sandbox.
- The host's list of WebKit processes inside the sandbox, which misses the web process (decision item 7).
