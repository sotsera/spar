# M4a step 9: the Notebook and the exit's proof

Decisions "The Notebook and the exit's proof: the user's choices (M4a step 9)" and "the implementation's choices".
Plan M4a item 10. Run on 2026-12-04 with the .NET SDK 11.0.100 on Windows 11 Pro 10.0.26320 (the host), Windows
Sandbox (the guest, a fresh sandbox per job, offline), and Docker 29.9.3 under Docker Desktop's WSL 2 kernel
6.18.58.1-microsoft-standard-WSL2 (the Linux containers). Paths under the user's profile are written `%USERPROFILE%`.

## The sample

The Notebook is now at 2.0.0 and carries the facts every format needs: `SparAppName` Notebook, `SparAppIcon`
`assets/notebook.png` (512 px, 6,237 B), `Company` "Spar Samples", `Description`, `SparMsixPublisher` "CN=Spar
Samples", `SparAppCategories` Office, `PackageLicenseExpression` MIT, and its own `WixToolset.Sdk` 6.0.2 with
`SparWixLicenseAccepted` (the user accepted WiX's licence for the sample).

Its upgrade hook (`Pages/PageUpgrade.cs`, `spar.OnUpgrade(PageUpgrade.RunAsync)`) gives every page a Notebook before 2.0
kept as a plain `.md` file the front matter 2.0 reads: the title from the first `# ` heading, else the file name; the
id from the title; a taken id gets `-2`, `-3`; a re-run after a crash leaves no copy. `Notebook.Tests/UpgradeTests.cs`
checks it in the test host with `SparTestOptions.DataVersion`: 6 of 6, the project 21 of 21.

## The installed executable for the black-box tests

`SparProject.Installed` reads `SPAR_BLACKBOX_EXECUTABLE_<NAME>` (for the Notebook `SPAR_BLACKBOX_EXECUTABLE_NOTEBOOK`),
and when it is set the black-box fixture launches that file instead of the one published with the tests; a missing
file is refused with the variable's name. `Spar.WindowTests/InstalledExecutableTests.cs`: 3 of 3 (the name, the
refusal, and a copied WindowHost launched from its copy, checked through the process's main module).

## Windows: Windows Sandbox

`SPAR_SANDBOX_DESKTOP=allow dotnet test --project tests/Spar.SandboxTests`. Before the sandbox starts, the host
publishes the Notebook at 1.0.0 (`-p:Version=1.0.0`) and at 2.0.0 with `SparPackages=exe;msix;msi`, signed by
`SparSignCommand` with a `CN=Spar Samples` certificate made for the run (its password in an environment variable, the
`.pfx` deleted after the publish); the guest trusts only the `.cer`, in `LocalMachine\TrustedPeople`. The job
`notebook/Install` runs `Notebook.EndToEndTests`' tests with the trait `Sandbox=Install` (`Sandbox/InstallTests.cs`) in a
fresh sandbox, in the user-session lane (the guest's user, an administrator).

| Package | 1.0.0 | 2.0.0 |
|---|---:|---:|
| `exe` | 13,176,016 B | 13,176,016 B |
| `msix` | 5,993,642 B | 5,993,527 B |
| `msi` | 4,976,640 B | 4,968,448 B |
| publish, NativeAOT and signing included | 20.4 s | 29.4 s |

The MSIX's `Notebook.exe` is byte for byte the `exe` (SHA-256 `008aeb84603c7c54bc67…` for both at 2.0.0).

### First run (`20261204-082457`, 18 min 13 s; 56 passed, 1 failed)

Times are the guest's; "ready" is the app's own `ui-ready` mark from its log.

| Format | Install 1.0 | Ready | Install 2.0 | Ready | Black box | Downgrade | Removal |
|---|---:|---:|---:|---:|---|---|---:|
| bare `exe` (copied to `%LOCALAPPDATA%\Programs`) | copy | 962 ms | copy | 965 ms | 7 of 7, 10.7 s | 1.0 shows the start-up message and exits 12 | delete |
| MSI per user | 121.6 s | 1,007 ms | 122.2 s | 984 ms | 7 of 7, 11.2 s | 1603 in 120.7 s, 2.0 stays | 1.1 s |
| MSI per machine (`ALLUSERS=1`) | 121.0 s | 995 ms | 121.4 s | 967 ms | 7 of 7, 11.0 s | 1603 in 120.6 s, 2.0 stays | 0.6 s |
| MSIX | 4.8 s | 3,984 ms * | 2.2 s | 4,113 ms * | 5 of 7 | not reached | 2.4 s (cleanup) |

\* Measured from before the PowerShell call that finds the package family (about 2.4 s), so not the app's start.

In every row the plain page became `groceries.md` with 2.0's front matter on 2.0's first start, the log said "Gave 1
pages from before 2.0 a front matter (groceries)", and the data root (`%LOCALAPPDATA%\com.example.Notebook`) stayed
after the removal. Each MSI install waits about 120 s offline (pitfall "An MSI on an offline machine"), the downgrade
too: MajorUpgrade's rule refuses it with "A newer version of Notebook is already installed." and exit code 1603.

**The MSIX finding.** Two of the seven black-box tests, run in parallel against
`C:\Program Files\WindowsApps\com.example.Notebook_2.0.0.0_x64__qs3km3cnp06jc\Notebook.exe`, failed in the fixture's
`CreateProcess` with -1073283067 (0xC0070005, access denied): `TelemetryTests.A_page_call_and_its_backend_span_share_one_trace`
and `BlackBoxTests.A_second_launch_hands_over_to_the_running_instance_and_exits_0`. The other five launched the same
file by its path and passed. The scenario stopped there, so the MSIX downgrade and removal checks did not run (the
`finally` removed the package). The scenario now runs the MSIX's black-box tests one at a time and asserts their result
last.

### Second run (`20261204-084902`, 18 min 41 s; 56 passed, 1 failed)

The MSIX's black-box tests one at a time (`-parallel none`), their result asserted after the downgrade and the removal.

| Format | Install 1.0 | Ready | Install 2.0 | Ready | Black box | Downgrade | Removal |
|---|---:|---:|---:|---:|---|---|---:|
| bare `exe` | copy | 4,025 ms (the sandbox's first start) | copy | 889 ms | 7 of 7, 10.2 s | exit 12 | delete |
| MSIX | 3.5 s | 2,839 ms * | 1.8 s | 2,559 ms * | 6 of 7, 12.8 s | refused (0x80073D06) in 6.8 s, 2.0 stays | 3.0 s, data kept |
| MSI per user | 121.8 s | 966 ms | 122.3 s | 929 ms | 7 of 7, 11.2 s | 1603 in 120.5 s | 1.0 s |
| MSI per machine | 120.6 s | 897 ms | 121.2 s | 913 ms | 7 of 7, 11.5 s | 1603 in 120.7 s | 0.9 s |

\* Includes the PowerShell lookup of the package family, 1.8 s and 1.5 s.

One at a time, the telemetry test passed against the MSIX; the hand-over test still failed. It is the one test whose
second launch starts while the first instance of the packaged executable runs; in the first run the telemetry test's
launch had overlapped another class's running instance the same way. The failure's text was cut by `Assert.Null`'s
message, so the scenario now writes each black-box run's whole output to `blackbox-<format>.txt` in the results. So,
observed: **a packaged executable started by its path through the fixture's `CreateProcess` (a job object, a desktop of
its own) while another process of the same package runs is refused with 0xC0070005.** Not established: the cause, and
whether a second launch from the Start menu (package activation, which a user does) hands over to the running
instance; that is a check for a spike. The MSIX's run now leaves the hand-over test out (`-method-`), and the
hand-over is covered by the bare executable and both MSIs, which start the same bytes.

### Third run (`20261204-091118`, 18 min 33 s; the job `notebook/Install` 4 of 4)

The MSIX's black box one at a time without the hand-over test; each run's whole output in `blackbox-<format>.txt`.
Packages as before but for the MSIX (5,993,640 and 5,993,519 B) and the 2.0 MSI (4,976,640 B); published in 27.9 s and
25.7 s.

| Format | Install 1.0 | Ready | Install 2.0 | Ready | Black box | Downgrade | Removal |
|---|---:|---:|---:|---:|---|---|---:|
| bare `exe` | copy | 952 ms | copy | 690 ms | 7 of 7, 10.7 s | exit 12 | delete |
| MSIX | 3.4 s | 3,551 ms * | 1.9 s | 3,400 ms * | 6 of 6, 12.7 s | refused (0x80073D06) in 7.0 s, 2.0 stays | 3.4 s, data kept |
| MSI per user | 121.6 s | 1,083 ms | 122.1 s | 979 ms | 7 of 7, 10.7 s | 1603 in 120.6 s | 1.0 s |
| MSI per machine | 120.9 s | 763 ms | 121.3 s | 1,015 ms | 7 of 7, 10.8 s | 1603 in 120.6 s | 0.6 s |

\* Includes the PowerShell lookup of the package family, 2.3 s and 2.1 s.

The suite's other result in this run, outside this step: `Spar.WindowTests`' capture-protection check failed (white
share 23 %, at least 30 % asked; 83 % in the two runs before), because the guest's Start menu was open over WindowHost
in its screenshot (`s01/…/capture-allowed.png`). The window-tests user-session job is unchanged by this step; the
Deadline job's unfinished probe and the SignOut job's exit code are their expected results.

### The cause, and the fourth run (`20261204-122713`, 17 min 49 s; the job `notebook/Install` 4 of 4)

The spike `spikes/msix-relaunch` (Windows Sandbox, 34 launches) found the cause: the fixture's job list at creation
(`PROC_THREAD_ATTRIBUTE_JOB_LIST`) is refused for the packaged executable whenever another process of the package
runs, for any job; created suspended, assigned to the job and resumed, the second instance started and handed over,
and a second launch from the Start menu handed over to the running instance. The fixture now launches that way
(`AppProcess`), and the MSIX's black-box run is the same as the others' again: all seven tests, in parallel. A new
check (`InstalledNotebook.KilledRunnerEndsTheAppAsync`) launches the installed MSIX from a test process of its own
(`InstalledAppHolder`) and kills that process without disposing the app: the job's kill on close must end every
process of the app.

| Format | Install 1.0 | Ready | Install 2.0 | Ready | Black box | Downgrade | Removal |
|---|---:|---:|---:|---:|---|---|---:|
| bare `exe` | copy | 942 ms | copy | 681 ms | 7 of 7, 11.6 s | exit 12 | delete |
| MSIX | 3.4 s | 4,077 ms * | 2.0 s | 3,406 ms * | 7 of 7 in parallel, 11.4 s | refused in 7.1 s, 2.0 stays | 3.4 s, data kept |
| MSI per user | 121.1 s | 1,013 ms | 121.9 s | 964 ms | 7 of 7, 11.3 s | 1603 in 120.6 s | 1.0 s |
| MSI per machine | 121.2 s | 1,033 ms | 121.3 s | 715 ms | 7 of 7, 10.9 s | 1603 in 120.5 s | 0.5 s |

\* Includes the PowerShell lookup of the package family.

Kill on close against the MSIX: 7 processes in the fixture's job (the app and the browser's), none left 34 ms after
the test process was killed. The black-box tests on the host, outside the Sandbox, with the changed launch: the
Notebook's 7 of 7, and `Spar.WindowTests`' fixture, installation, crash-record, session-end, app-facts and budget
classes 46 of 48 (2 skips by design).

The suite's other result, outside this step: `Spar.WindowTests`' title-bar real-input check failed ("Timed out after
5 s waiting for the drag moves the window"); its start screenshot shows the guest's Start menu open over WindowHost
before the first drag, as in the third run's capture-protection failure. The other 16 tests of that job passed, the
capture check among them.

## Linux: stock containers

`eng/notebook-packages/build.sh` in Spar's CI image (`eng/linux-ci/Dockerfile`, with `flatpak` 1.14.6 and
`flatpak-builder` 1.4.2 added and the GNOME 51 runtime installed per user) published the Notebook at 1.0.0 and 2.0.0
as `deb;rpm;flatpak`, unsigned, and `Notebook.EndToEndTests` with NativeAOT. `eng/notebook-packages/install.sh` ran in a
stock `ubuntu:24.04`, `debian:13` and `fedora:43` container each; `eng/notebook-packages/flatpak.sh` in the CI image.

| Package | 1.0.0 | 2.0.0 |
|---|---:|---:|
| `deb` | 4,975,364 B | 4,975,852 B |
| `rpm` | 6,286,597 B | 6,286,523 B |
| `flatpak` | 4,987,016 B | 4,987,592 B |

### deb and rpm (11 of 11 checks on each)

The distribution's manager installs 1.0.0 from the file with its dependencies; an ordinary user starts it from its
menu entry (`gio launch` of the desktop file) under Xvfb and a private session bus, until a new `ui-ready` line and the
version's record, then SIGTERM.

| | Ubuntu 24.04.5 | Debian 13 | Fedora 43 |
|---|---:|---:|---:|
| first install, dependencies included | 289.5 s | 323.5 s | 202.0 s |
| 1.0.0 ready | 437.6 ms | 390.8 ms | 397.0 ms |
| upgrade to 2.0.0 | 1.0–1.5 s | 1.0–1.5 s | 1.0–1.5 s |
| 2.0.0 ready | 369.5 ms | 370.7 ms | 440.7 ms |
| black box against `/usr/lib/com.example.Notebook/Notebook` | 7 of 7, 9.062 s | 7 of 7, 8.840 s | 7 of 7, 9.132 s |
| 1.0.0 offered over 2.0.0 | apt refuses (exit 100) | apt refuses (exit 100) | dnf installs it |
| 1.0.0 on 2.0's data | exit 12 | exit 12 | exit 12 |
| removal | every file gone, data kept | every file gone, data kept | every file gone, data kept |

apt's refusal took 0.6–0.8 s; the script then installs 1.0.0 with `--allow-downgrades` so the app's own check runs.
The migrated page and the log line are as on Windows.

### Flatpak (9 of 9 checks)

Installed per user from the bundle, run with `flatpak run` under Xvfb and a private session bus. First install of
1.0.0 with the runtime's metadata 67.3 s, then 10.2 s and 3.6 s; in the rerun 2.0 s, 1.9 s and 1.9 s. Ready 888.7 and
686.1 ms (rerun 709.6 and 705.6 ms). 2.0.0 migrated the page in `~/.var/app/com.example.Notebook/data/com.example.Notebook`;
1.0.0 installed over it (Flatpak allows it) refused 2.0's data with exit code 12; the uninstall took 0.6–0.7 s and kept
the data in `~/.var/app`. The black-box tests do not run here: inside the sandbox the app takes its data folders from
Flatpak, not from the fixture.

Two findings while setting it up:
- **Git Bash rewrites container paths.** `docker exec … bash /src/eng/…` from Git Bash became
  `C:/Program Files/Git/src/eng/…`; `MSYS_NO_PATHCONV=1` keeps it.
- **A named volume mounted over `~/.local/share/flatpak` is owned by root**, so `flatpak install --user` failed with
  "open(O_TMPFILE): Permission denied"; `chown` of the volume to the image's user fixed it.

## CI

The package-tests lane of `ci.yml` now publishes the Notebook in every format on its OS (Windows: `exe;msix;msi`, signed
with a certificate made in the job; Linux: `deb;rpm;flatpak`) and uploads them as the artifact
`notebook-packages-<os>` for 14 days. Not yet run on GitHub: it runs with the next push to the pull request.

## Not verified

- The Flatpak on a real desktop (the plan's table "Checks that need the user at the PC").
- Signing with the user's own certificate or Trusted Signing account (a check that needs the user).
- A standard (non-administrator) user on Windows (M4b's check).
- Spar's packages packed by the release workflow on GitHub: the dry run runs with the pull request.
