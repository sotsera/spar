# M4b step 7: the Notebook and the exit's proof

Decision "M4b step 7: the Notebook and the exit's proof"; plan M4b item 10. Run on 2026-12-05 with the .NET SDK
11.0.100 on Windows 11 Pro 10.0.26320 (the host), Windows Sandbox (the guest, build 26100, a fresh sandbox per job,
offline), and Docker 29.10.1 under Docker Desktop's WSL 2 kernel 6.18.58.1-microsoft-standard-WSL2 (the Linux
containers). Paths under the user's profile are written `%USERPROFILE%`.

## The sample

The Notebook declares the scheme `spar-notebook` (`spar-notebook:page/<id>` opens a page in its own window), `.md` as
`text/markdown` offered in "Open with" without claiming the default, its own registration on first start with an
installed-apps entry, and notifications: a finished export shows "Exported <title>" with the file's name and a "Show in
folder" button. A page's own window now has the page's shortcuts (Ctrl+S, Ctrl+E, Ctrl+P, the settings), which only
the main window had. `Notebook.Tests/LaunchTests.cs`: 4 of 4 (the project 30 of 30); the page tests 38 of 38, with
"a page's own window exports its page with Ctrl+E".

## Linux: containers

`eng/notebook-packages/launches.sh` runs after the black-box tests of `install.sh` (deb, rpm) and `flatpak.sh`, as an
ordinary user under Xvfb on a private session bus, with dunst as the notification server, the desktop portal on its
GTK backend (the save dialog; inside the Flatpak also the notification and document portals) and xdotool for the keys
of the export (Ctrl+E in the page's window, Enter in the save dialog). Each line waits for the Notebook's own log; the
times below are from the open (or the click) to the line, read every 100 ms, so they are upper bounds.

| | Ubuntu 24.04 (deb) | Debian 13 (deb) | Fedora 43 (rpm) | Flatpak (GNOME 51 runtime) |
|---|---|---|---|---|
| GTK, WebKitGTK | 4.14.5, 2.52.6 | 4.18.6, 2.54.3 | 4.20.4, 2.54.2 | 4.24.1, 2.54.4 |
| portal, portal-gtk (dunst) | 1.18.4, 1.15.1 | 1.20.3, 1.15.3 | 1.20.4, 1.15.3 (1.13.2) | 1.18.4, 1.15.1 (1.9.2; the CI image) |
| handlers (`gio mime`) | scheme, `.md` offered | same | same | same |
| a link, not running | 306 ms | 204 ms | 308 ms | 914 ms |
| a file, running | 103 ms | 102 ms | 104 ms | 204 ms |
| a file, not running | 305 ms | 305 ms | 305 ms | 812 ms |
| a link, running | 103 ms | 103 ms | 103 ms | 205 ms |
| the export notified | yes, twice | yes, twice | yes, twice | yes, three times |
| body click, running | 103 ms, page opened | 103 ms | 104 ms | 103 ms |
| button click, running | 103 ms, reached the app | 103 ms | 104 ms | 103 ms, and the folder was shown (`True`) |
| body click, app ended | not offered outside a Flatpak (decided) | | | 813 ms, D-Bus started the app and it opened the page |
| checks | 26 of 26 | 26 of 26 | 26 of 26 | 27 of 27 |

Each Notebook process count after a link or a file was one: a launch that reached the running app handed over and
exited. Outside the Flatpak the button's click reached the app, which asked the file manager to show the file; no
file manager runs in the containers, so whether a folder opened was not checked there.

Found on the way (pitfalls "The portal's save dialog opens in the session's working directory" and "`xdotool search
--name` missed a GTK 4 window of the host"): the first deb and rpm runs saved to `/` and so exported nothing; the lane
now starts its session from the user's home. The Flatpak container needs `/dev/fuse` and `SYS_ADMIN` for the document
portal that the desktop file's `--file-forwarding` uses (`flatpak-setup.sh`); the deb and rpm containers do not.

## Windows: Windows Sandbox

`tests/Spar.SandboxTests` with `SPAR_SANDBOX_DESKTOP=allow`, run 7 of the day: 60 of 60 in 22 min 50 s. The Notebook's
1.0.0 and 2.0.0 packages, published with NativeAOT and signed on the host, were installed in fresh sandboxes. After
each package's black-box tests, `Sandbox/InstalledLaunches.cs` opens a link and a `.md` file through the shell
(`ShellExecute`, as Explorer and a browser do), first with the app not running and then with it running, and waits for
the Notebook's own log line. Then it exports a page and clicks its toast in the notification centre with real input.
The job `notebook/StandardUser` runs the bare executable as a standard user. The job removes `WDAGUtilityAccount` from
Administrators and logs it off and back on. The test then checks that the session's groups have no `S-1-5-32-544`
("running as `<sandbox>\WDAGUtilityAccount`, not an administrator").

| | MSI per user | MSI per machine | MSIX | bare executable, standard user |
|---|---|---|---|---|
| a link, not running | 1,568 ms (the first start after the install) | 542 ms | 699 ms | 623 ms |
| a file, running | 121 ms | 122 ms | 156 ms | 134 ms |
| a file, not running | 918 ms | 559 ms | 682 ms | 539 ms |
| a link, running | 133 ms | 115 ms | 133 ms | 121 ms |
| the export notified | yes, twice | yes, twice | yes, twice (Ctrl+E and Enter) | yes, twice |
| toast body, running | 627 ms, page opened | 614 ms | 614 ms | 587 ms |
| toast button, app ended | 804 ms, the app started and opened the page | 690 ms | 800 ms | 578 ms |
| removal | `msiexec /x`, exit 0 | `msiexec /x`, exit 0 | `Remove-AppxPackage`, exit 0 | the entry's command, `"…\Notebook.exe" --spar-unregister`, exit 0; the entry, the scheme, the file type and the notification keys gone |

Each time is measured from the shell's open, or from the click, to the log line, which was read every 100 ms. Every
launch that reached a running app handed over and exited, so one Notebook process remained. The toast's button was
clicked only after the app had ended, when the button opens the page. With the app running, the button shows the file
in Explorer; that was not checked here. Linux checked it inside the Flatpak. Each MSI install took about 2 minutes in
the sandbox, and the MSIX installs 3 to 7 s. Run 6, the run before it, passed every launch and notification check too
(113 to 707 ms); its one failure was the removal step, a bug in the test (below).

Found on the way:
- **An MSIX's toasts under the app's own id were accepted and never shown** (pitfall "An MSIX's toasts under the plain
  app id are accepted and never shown"). With package identity, Windows shows a toast only under the package's
  AppUserModelID, `<PackageFamilyName>!App`. The Windows host now reads that id with
  `GetCurrentApplicationUserModelId`. It sends its toasts under it, and it is the id a click must name. The first fix
  sent the toasts under it, but the activator still expected the app id: the toast showed, and its click was dropped
  "for another app id".
- **A packaged executable started by its path has no package identity** (pitfall of that name). The black-box fixture
  starts an executable by its path. So the MSIX's notification check starts the app through its link, and makes the
  export with real keys: Ctrl+E, then Enter in the save dialog.
- **A page's own window had no shortcuts:** Ctrl+E did nothing in the window that a link opens. The Notebook's page
  window now registers the page's actions.
- **Closing an installed Notebook:** `CloseMainWindow` closes one window, but a link or a file opens a page in a window
  of its own. The tests now close windows until the process exits.
- **The removal test ran the entry's command through `cmd /c`.** cmd received the quoted path with backslash escapes
  and failed, in run 6. This was a bug in the test, not in Spar. The test now starts the quoted executable with its
  arguments, as Settings does.
