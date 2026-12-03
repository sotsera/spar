# M4a step 6: the deb and the rpm

Decision "The deb and the rpm: the implementation's choices (M4a step 6)". Run on 2026-12-03: the packages built in
Spar's CI image (`eng/linux-ci/Dockerfile`, with `rpm` added) under Docker Desktop's WSL 2 kernel
(6.18.58.1-microsoft-standard-WSL2), installed in stock `ubuntu:24.04`, `debian:13` and `fedora:43` containers. Scripts
`spikes/packaging/Linux/build.sh` and `install.sh`; trimmed output in `spikes/packaging/results/linux-sdk/`.

## Packages built

`build.sh`: `dotnet publish tests/apps/WindowHost -c Release -r linux-x64 -p:SparPackages=deb%3Brpm -p:Version=<v>
-p:Company=Contoso -p:Description="Spar's window test app"` from Spar's source tree, for 1.2.0, 1.3.0 and 1.1.0
(52.1 s for the first, NativeAOT included; 11.2 s and 14.7 s after it), unsigned:

| Output | Bytes |
|---|---:|
| `WindowHost` in the publication | 6,467,560 |
| `WindowHost-1.2.0-x64.deb` (xz) | 2,369,112 |
| `WindowHost-1.2.0-x64.rpm` | 3,001,334 |

The publication folder held `WindowHost`, `WindowHost.dbg`, `Spar.pdb` and `Spar.Linux.pdb`, and no `Spar.Windows.pdb`
(`SparDropOtherHostSymbols`); the packages hold neither `.pdb` nor `.dbg`. From packages, as `Spar.PackageTests`
builds a new app, the publication holds only the executable and its `.dbg`, so the other host's symbols are a matter
of Spar's own source tree only.

`dpkg-deb --field`: `Package: com.example.tests.windowhost`, `Version: 1.2.0`, `Architecture: amd64`,
`Maintainer: Contoso`, `Installed-Size: 6332`, `Depends: libgtk-4-1 (>= 4.10), libwebkitgtk-6.0-4 (>= 2.48),
desktop-file-utils, shared-mime-info`. `dpkg-deb --contents`: every entry `root/root`, the executable `-rwxr-xr-x`, the
desktop file and the icons (16, 24, 32, 48, 64, 128 and 256 px, the source being 256 px) `-rw-r--r--`. `rpm -qip`:
release 1, `x86_64`, licence `NOASSERTION`, vendor Contoso, no signature; its requirements are the four named by hand
plus those rpm found in the executable itself (glibc's `libc.so.6`, `libm.so.6` and `ld-linux-x86-64.so.2` symbol
versions, up to `GLIBC_2.34`); its files are only the app's own (its folder under `/usr/lib`, the executable, the
desktop file, the icons), no shared folder and no `/usr/lib/.build-id` link.

`Spar.PackageTests`' `LinuxPackagesTests` (a new app from the template with the guide's facts, from a folder named
`Packaged Äpp`, signed by a stand-in command) passed 5 of 5 in the same image in 44.8 s: the executable, then the deb,
then the rpm given to the signing command; both packages read back with `dpkg-deb` and `rpm`; `msi` and `flatpak`
refused before NativeAOT. Its first run found two faults, both fixed: rpmbuild failed with "File not found" under
`BUILDROOT` while `%{buildroot}` was unquoted (the space in the folder), and the signing command got
`…/bin//Production/packages/…` (pitfalls, "Build, MSBuild and packages").

## Installed on three distributions

`install.sh` in each container: the package manager installs 1.2.0 from the file with its dependencies; then, as a
new user `tester` under `dbus-run-session` and `xvfb-run`, `gio launch` of the installed desktop file (the way a
desktop's launcher reads `Exec`), 1.3.0 installed while 1.2.0 runs, the next start from the same entry, 1.1.0 offered
as a downgrade, and removal.

| | Ubuntu 24.04.5 | Debian 13 | Fedora 43 |
|---|---|---|---|
| Install command | `apt-get install -y ./…deb` | `apt-get install -y ./…deb` | `dnf install -y ./…rpm` |
| Dependencies installed (defaults: recommends, weak dependencies) | 284 new, 10 upgraded; 175 MB downloaded, 733 MB on disk | 469 new; 327 MB, 1,232 MB | 293 MiB downloaded, 1 GiB on disk |
| WebKitGTK / GTK 4 resolved | 2.52.6 / 4.14.5 | 2.54.3 / 4.18.6 | 2.54.2 / 4.20.4 |
| First install, downloads included | 302.0 s | 311.8 s | 182.9 s |
| `desktop-file-validate` | no problems | no problems | no problems |
| 1.2.0 from its menu entry: `ui-ready` | 325.2 ms | 338.9 ms | 345.1 ms |
| 1.3.0 installed while it runs | 1.06 s; the running process stays (same pid) | 1.18 s; the same | 0.64 s; the same |
| The next start | the upgrade hook 1.2.0 → 1.3.0, `ui-ready` 336.4 ms | the same, 329.5 ms | the same, 324.3 ms |
| 1.1.0 offered | refused: "Packages were downgraded and -y was used without --allow-downgrades" (exit 100), 1.3.0 stays | the same | installed ("Downgrading", exit 0) |
| The older app on 1.3.0's data | not reached (1.3.0 still installed) | not reached | refused: "Start-up problem NewerData … Exit code 12", the problem's dialog shown |
| Removal | 0.90 s, every file gone | 0.71 s, every file gone | 2.53 s, every file gone, the unused dependencies removed too |
| Data in `~/.local/share/<app id>` after removal | kept, `app-version.json` 1.3.0 | kept | kept |

Each app ended with exit 0 at its `SIGTERM`, WebKit's bubblewrap sandbox running (`bwrap` around each web process). The
hicolor theme's `icon-theme.cache` was rewritten at install by the distribution's own triggers on all three, with no script of the package's. The
downgraded app's dialog waited for an answer until the script's 30-second `timeout` ended it (exit 124), as the
start-up problem's dialog is designed to; no one dismissed it, so exit 12 itself was not seen here (the upgrade tests
see it, decision "Upgrades: the implementation's choices").

## Not verified

- A desktop session: the applications menu, the icon in it and the dock's grouping by `StartupWMClass` (a check that
  needs the user at the PC, or a VM with a desktop).
- An interactive `apt install` of an older version, which asks before downgrading, and `apt install --allow-downgrades`.
- A signed rpm (`rpmsign`) and `rpm -K`; a repository.
- `linux-arm64` packages, and distributions other than these three.
- The packages built on a Fedora machine (`dpkg` from dnf, `rpm-build`), and on GitHub's `ubuntu-latest` runner (CI's
  new step installs `rpm` there; CI has not run since).
