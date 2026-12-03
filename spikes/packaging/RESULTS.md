# Spike: packaging (M4a step 1)

The three questions M4a's plan left open before Spar's SDK builds packages (plan, "M4a", decision 1; decision "M4a's
decide-first questions", item 1):

1. whether an MSIX package can keep a Spar app's data root out of MSIX's file-system redirection, so the packaged app,
   the bare executable and the MSI's copy see the same data (the distribution spike found them apart);
2. whether makeappx, signtool and WiX taken from their NuGet packages work on a machine with no Windows SDK;
3. whether a bare executable's tray icon survives being moved to another folder (Windows ties a notification-area GUID
   to the executable's path, pitfall "notification-area icon"; Spar's Production GUID comes from the app id alone).

Run on 2026-12-03 on `m4` (head `bc23afc`, the Notebook and WindowHost published as Production NativeAOT from that tree).
Host: Windows 11 Pro 10.0.26320, 32 CPUs. Guest: Windows Sandbox, Windows 11 Enterprise 10.0.26100.10022, offline, the
signed-in user `WDAGUtilityAccount` (an administrator), WebView2 Runtime as shipped in the image. Raw evidence:
`results/` (screenshots of the data sessions halved, the tray's cropped to the taskbar's corner; the tray JSON's
`trayLog` rewritten as plain lines, the same lines, after PowerShell had serialised each with its object properties;
the host's repository path in `build.json` written as `<repo>`).

## How

`Driver.cs`, a file-based C# program, as the distribution spike's:
- `dotnet run spikes/packaging/Driver.cs -- build` publishes the Notebook and WindowHost (Production, `win-x64`,
  NativeAOT), makes a code-signing certificate in memory (exported to the payload, never imported on the host), packs
  the Notebook's three MSIX variants with makeappx and signs them with signtool, both from
  `Microsoft.Windows.SDK.BuildTools` 10.0.28000.3231, and stages each session's payload under `artifacts/packaging/`.
- `dotnet run spikes/packaging/Driver.cs -- data-redirected data-desktop6 data-excluded tools tray` runs each session in
  a fresh Sandbox: `wsb start` with the payload read-only and the results folder writable, `wsb connect`, then each step
  with `wsb exec` as the signed-in user or as SYSTEM.
- `guest/data.ps1` lists the files under the real `%LOCALAPPDATA%\com.example.Notebook` and under the package's
  redirected copy (`%LOCALAPPDATA%\Packages\com.example.Notebook_<hash>\LocalCache\Local\com.example.Notebook`) and
  copies every `app.log` it finds; `guest/tray.ps1` asks `Shell_NotifyIconGetRect` for the icon's GUID, lists
  `HKCU\Control Panel\NotifyIconSettings` and the app's tray lines, and takes a screenshot.
- `msix/AppxManifest.xml` is the Notebook's manifest with the variants' markers; `msi/Package.wxs` is the distribution
  spike's probe MSI.

## 1. The data root under MSIX

Three packages of the same Notebook executable, each installed, started from its Start menu entry
(`shell:AppsFolder\<family>!App`), closed; then the same executable started bare from
`%LOCALAPPDATA%\Programs\Notebook`, closed; then the package started again, closed; then the package removed.

| Variant | Manifest additions |
|---|---|
| redirected | none (MSIX's default) |
| desktop6 | `<desktop6:FileSystemWriteVirtualization>disabled</…>` in `Properties`, the restricted capability `unvirtualizedResources`; minimum Windows 10.0.19045 kept |
| excluded | `<virtualization:FileSystemWriteVirtualization><virtualization:ExcludedDirectories><virtualization:ExcludedDirectory>$(KnownFolder:LocalAppData)\com.example.Notebook</…>` in `Properties`, `unvirtualizedResources`; minimum 10.0.22000 |

makeappx accepted all three (0.46–0.51 s each on the host), signtool signed them (0.25–0.28 s), and each installed in
about 6 s (`Add-AppxPackage` through PowerShell, its start included) and was removed in 4.3–5.5 s; sizes 5,968,511 to
5,968,601 bytes.

| Stage | redirected | desktop6 | excluded |
|---|---|---|---|
| Packaged, first start | all files (157) in the package's copy; the real folder absent | 157 files in the real folder; no package copy | the same as desktop6 |
| Bare start | the real folder made (158 files); the package's copy untouched | the same real folder: its `app.log` holds both runs | the same as desktop6 |
| Packaged again | back in the package's copy: its `app.log` holds runs 1 and 3, the real one run 2 | the real folder: one `app.log` with all three runs | the same as desktop6 |
| Package removed | the package's copy deleted; the real folder (the bare run's) stays | the real folder stays, 178 files | the same |

Every run reached `ui-ready` (0.49–0.62 s after start in the opt-out variants). In the redirected variant Spar's own log
line names the real folder (`App id com.example.Notebook, folder C:\Users\…\AppData\Local\com.example.Notebook`) while
its files are in the package's copy: the app cannot tell where its data really is.

Learn's pages on these elements (read 2026-12-03): both need `unvirtualizedResources`; `desktop6:` turns redirection off
for all of AppData and its page says it "is currently intended to be used only by certain types of desktop PC games
that are published by Microsoft and our partners"; the `virtualization:` exclusions name folders under AppData only, up
to 1,000, and the pages disagree on their minimum (Windows 10 build 20348 on the schema pages, Windows 11 on the
overview page; 10.0.22000 was used here and worked on 26100). `unvirtualizedResources` is a restricted capability: a
sideloaded package installed with it here; a Store submission would need the Store's approval (not tried).

## 2. The tools from NuGet, with no SDK

The guest had no `C:\Program Files (x86)\Windows Kits`, no `dotnet`, and no `vcruntime140.dll` in System32; .NET
Framework release 533320 (4.8.1). From the payload, read-only:

| Step | Tool (from) | Result | Time in the tool |
|---|---|---|---|
| Pack the Notebook's staging folder | `makeappx.exe` (`Microsoft.Windows.SDK.BuildTools`, `bin\10.0.28000.0\x64`) | "Package creation succeeded", exit 0; 5,968,511 bytes | 941 ms |
| Sign the MSIX | `signtool.exe` (same folder), a PFX | exit 0 | 614 ms |
| Sign an executable (the distribution spike's probe) | `signtool.exe` | exit 0 | 282 ms |
| Build the per-user MSI from `Package.wxs` | `wix.exe build` (`WixToolset.Sdk` 6.0.2, `tools\net472\x64`) | exit 0; 864,256 bytes | 3,986 ms |
| Sign the MSI | `signtool.exe` | exit 0 | 314 ms |
| Verify all three (`/pa`), the certificate trusted in the guest | `signtool.exe verify` | "Successfully verified" ×3, no timestamp | — |
| Install the guest-built MSIX | `Add-AppxPackage` | installed, `com.example.Notebook_1.0.0.0_x64__vgm383gq5ayrp` | 2,710 ms |
| Install the guest-built MSI per user | `msiexec /i … /qn` | exit 0, the probe in `%LOCALAPPDATA%\Programs\DistProbe` | 121.9 s |

The MSI's 121.9 s is the distribution spike's offline signature wait again (pitfall "signed MSI offline"), here with
the certificate in the guest's trusted roots.

Sizes: the `x64` folder of `Microsoft.Windows.SDK.BuildTools` 19,304,928 bytes (its package 22,427,665, with x86 and
arm64 and more tools); WiX's `net472\x64` folder 12,050,269 bytes (its package 21,367,146). Neither package asked for
anything when restored or run. `WixToolset.Sdk` 6.0.2 declares its licence as `OSMFEULA.txt`, the Open Source
Maintenance Fee EULA that WiX 7 asks to accept; it binds by use (decision "The MSI needs the app's own WiX"). The
`wix.exe` here ran as Spar's non-revenue use, as that decision allows.

## 3. The bare executable's tray icon, moved

WindowHost's Production executable with `--tray` (its Production GUID `{BA5471EE-67BE-5B75-9E70-8A35B4DA92AC}`, from
the app id alone), copied to two folders. Between runs the app was ended (`taskkill /f`) and Explorer restarted, so no
icon of an ended process stayed on the taskbar.

| Run | Icon (`Shell_NotifyIconGetRect`) | Spar's log | `NotifyIconSettings` entry for the GUID |
|---|---|---|---|
| From folder A | present | "tray: icon added at 62.5 ms" | one entry, `ExecutablePath` folder A |
| From folder B | present | "added at 55 ms" | the same entry, its `ExecutablePath` now folder B |
| From B, folder A deleted | present | "added at 65.1 ms" | the same entry, folder B |
| From B again | present | "added at 58 ms" | the same entry, folder B |

On this Windows the GUID followed the executable: Windows rewrote its one entry's path instead of refusing the icon.
Not tried: Windows 10, where `NOTIFYICONDATA`'s documentation of the GUID's tie to the path may still hold; two copies
running at once (Spar's single instance keeps one per data root); a promoted icon's setting after the move.

## Summary and proposals

1. **MSIX keeps Spar's data root with the `virtualization:` exclusion,** written by Spar into every MSIX it builds:
   `$(KnownFolder:LocalAppData)\<app id>` excluded, the `unvirtualizedResources` capability, and a minimum of Windows
   10.0.22000. The packaged app, the bare executable and the MSI's copy then share one data root, and the data stays
   when the package is removed, as with the other formats. Not proposed: `desktop6:`, which works the same here but is
   all of AppData and documented for certain games. Open for the user: a minimum of Windows 11 for the MSIX (the plan's
   floor is Windows 10 22H2); an app that must install as MSIX on Windows 10 could carry `desktop6:` as well, which
   Learn says older Windows read instead, not tried. An app that wants MSIX's own behaviour (data removed with the
   package) could turn the exclusion off with a property.
2. **Windows' tools from their NuGet packages, as M4a's decision 3 recommended:** makeappx and signtool from
   `Microsoft.Windows.SDK.BuildTools` (pinned by Spar, its `x64` or `arm64` folder for the build machine), and WiX's
   `wix.exe` from the app's own `WixToolset.Sdk` reference, all of which worked with no SDK, no .NET SDK and no VC
   runtime. Spar runs `wix.exe` from the referenced package's `tools\net472\<arch>` folder, or builds a generated
   `.wixproj` with the app's `WixToolset.Sdk` in-process; the second keeps WiX's own MSBuild logic and is proposed.
3. **The tray needs no change for a moved executable on Windows 11:** Spar's Production GUID from the app id alone
   held. The same check on Windows 10 joins M4c's Windows 10 run (a check that needs the user's VM).
4. **The signed MSI's offline wait stays a known cost** (121.9 s again): it belongs in the MSI guide, with the note that
   an online machine with a public certificate was not measured.

## Not verified

- MSIX with the exclusion on Windows 10, and `desktop6:` as a fallback there.
- A Store submission with `unvirtualizedResources`.
- A standard (non-administrator) user (M4b's check).
- The tray on Windows 10.
- The arm64 tool folders.
