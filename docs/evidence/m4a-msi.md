# M4a step 5: the MSI

Decisions "The MSI installs per user by default" and "The MSI: the implementation's choices (M4a step 5)". Run on
2026-12-03, Windows 11 Pro build 26320 (host), .NET SDK pinned by `global.json`, `WixToolset.Sdk` 6.0.2 restored from
nuget.org (Spar's own tests use WiX as non-revenue use, decision "The MSI needs the app's own WiX"), no Windows SDK
used.

## The trial build

A hand-written `.wixproj` importing WiX's SDK from the restored package, with no package references, built with
`dotnet msbuild -t:Build` and no restore (3.7 s). `Scope="perUserOrMachine"`, the only dual-purpose value WiX 6.0.2's
compiler knows, wrote `ALLUSERS=2` and `MSIINSTALLPERUSER=1` (read back with `wix msi decompile`): per user by
default, which the user then chose. With the Start menu shortcut on the executable's component, validation failed with
ICE43 and ICE57; in a component of its own keyed by an `HKMU` value it failed with ICE57 alone, and `[#file]` as its
target added ICE69, which `[INSTALLFOLDER]<exe>` avoids.

## Packages built on the host

`dotnet publish tests/apps/WindowHost -c Release -p:SparPackages=msi -p:Version=<v>`, with the WiX reference,
`SparWixLicenseAccepted`, `Company` and `Description` added to the project for the run only, for 1.1.0, 1.2.0 and
1.3.0, unsigned:

| Output | Bytes |
|---|---:|
| `WindowHost.exe` in the publication | 6,818,304 |
| `WindowHost-1.2.0-x64.msi` | 2,535,424 |
| `WindowHost-1.3.0-x64.msi` | 2,539,520 |

The source Spar wrote (`obj/…/spar/msi/Package.wxs`) and WiX's own decompilation of the MSI agree: `ALLUSERS=2`,
`MSIINSTALLPERUSER=1`, the upgrade code `43E66512-C5F1-55DE-9685-408B7C76CC6F` for every version (a version-5 GUID of
`com.example.tests.WindowHost`), a new product code per build, `ARPCOMMENTS`, `ARPPRODUCTICON`, the executable under
`ProgramFiles64Folder\Spar Window Host`, the shortcut with `System.AppUserModel.ID` `com.example.tests.WindowHost`
and its `HKMU\Software\Spar\com.example.tests.WindowHost` key path. WiX's build of the generated project took
4.6–4.9 s from a fresh `dotnet msbuild` (its start included) and 0.8 s with nothing changed; a whole publish with
NativeAOT about 33 s.

## The SDK's MSI in Windows Sandbox

The packaging spike's new session (`dotnet run spikes/packaging/Driver.cs -- msi-sdk`, guest script
`spikes/packaging/guest/msi.ps1`), the three MSIs in `artifacts/packaging/payload/msi-sdk/`, a fresh offline Windows
Sandbox, guest build 26100.10022, `msiexec … /qn /l*v` as the signed-in guest user `WDAGUtilityAccount` (an
administrator). Raw results: `spikes/packaging/results/msi-sdk/`.

| Step | Time | Result |
|---|---:|---|
| `msiexec /i WindowHost-1.2.0-x64.msi` (no scope given) | 122.1 s | exit 0; per user: `%LOCALAPPDATA%\Programs\Spar Window Host\WindowHost.exe`, the user's Start menu entry, `Get-StartApps` listing `com.example.tests.WindowHost`, `HKCU\Software\Spar\com.example.tests.WindowHost` `Installer` = `msi`, one uninstall entry (version 1.2.0, publisher Contoso, the description as its comments) |
| Started from the Start menu shortcut | 20 s wait | the installed executable ran with its window and its taskbar icon (`11-started-1.2.0.png`); the data root `%LOCALAPPDATA%\com.example.tests.WindowHost` recorded 1.2.0 |
| `msiexec /i WindowHost-1.3.0-x64.msi` with 1.2.0 running | 123.3 s | exit 0; the Restart Manager "successfully shut down all applications … that held files in use", 1.3.0 replaced 1.2.0 in the same folder, one uninstall entry (version 1.3.0, a new product code); the app was not started again |
| 1.3.0 started from the same shortcut | 20 s wait | ran; the data root recorded 1.3.0 (the upgrade ran); closed on `WM_CLOSE` |
| `msiexec /i WindowHost-1.1.0-x64.msi` | 121.0 s | exit 1603, "A newer version of Spar Window Host is already installed."; 1.3.0 left in place |
| `msiexec /x WindowHost-1.3.0-x64.msi` | 1.8 s | exit 0; the folder, the shortcut, the Start entry, the `HKCU` key and the uninstall entry gone; the data root kept, recording 1.3.0 |
| `msiexec /i WindowHost-1.3.0-x64.msi ALLUSERS=1` | 121.6 s | exit 0; the log shows `ALLUSERS` changed from 2 to 1 and `MSIINSTALLPERUSER` deleted; `C:\Program Files\Spar Window Host`, the all-users Start menu entry, `HKLM\Software\Spar\com.example.tests.WindowHost`, one uninstall entry |
| `msiexec /x … ALLUSERS=1` | 1.2 s | exit 0; all of it gone |

Each install's 120 s is Windows Installer's software restriction check in an offline guest: the 1.2.0 log has 120.3 s
between "Verifying package … against software restriction policy" and "… is not digitally signed". The distribution
spike saw the same wait with signed MSIs and put it down to the signature; it happens unsigned too (pitfall "An MSI on
an offline machine waits 120 s before installing, signed or not"). The rest of each install took 1.5–2.5 s.

Both per-user and per-machine installs put the uninstall entry under `HKLM\…\Uninstall\{product code}` for this
administrator, as the distribution spike saw.

## Tests

- `Spar.Sdk.Tasks.Tests`, `MsiTasksTests`: 33 tests (the product version, the upgrade code with a fixed vector, the
  install folder's name, the source and the project with escaping, write-if-changed, every fact's SPAR146). With the
  rest of the project: 185 of 185.
- `Spar.PackageTests`: `AppPackagesTests` publishes a new app from the packed template with the guide's facts and WiX
  blocks as `exe;msix;msi`, signed through the environment; the MSI carries the test certificate, and the restored
  `wix.exe` decompiles it (properties, folder, the executable byte for byte the published one, shortcut, upgrade rule);
  the licence's SPAR146 fails before NativeAOT. `MsiWithoutWixTests` checks SPAR146 on the main consumer, which has no
  WiX. With the guide-block checks: 8 of 8 in 2 min 10 s, packing Spar's packages included; the new app's exe 6,655,264
  B, its MSIX 2,976,117 B, its MSI 2,572,288 B.
- `Spar.Tool.Tests`, `SkillsTests` (the shipping skill's new text): 12 of 12. `eng/check-size.cs`: clean.

## Not verified

- A standard user: the per-user install without administrator rights and the per-machine install's elevation prompt
  (the guest user is an administrator; M4b's standard-user check).
- An install opened from Explorer, with its user interface; every install here ran with `/qn`.
- A signed MSI's install, and any MSI on a machine with a network: only the build signs it (`Spar.PackageTests`).
- The icon Settings shows for the installed app, and a high-DPI display.
- A per-user and a per-machine install of the same app side by side.
- `win-arm64` MSIs: no Arm64 machine.
- Windows 10: the MSI is the Windows 10 package, still to be run there (M4c's Windows 10 run).
