# M4a step 4: signing and the exe and msix packages

Decision "Packages and signing: the implementation's choices (M4a step 4)". Run on 2026-12-03, Windows 11 Pro build
26320 (host), .NET SDK pinned by `global.json`, `Microsoft.Windows.SDK.BuildTools` 10.0.28000.3231 restored from
nuget.org, no Windows SDK used. Test certificates were made in memory with `CertificateRequest`, written as `.pfx`
files under the scratch or run folders, and trusted only inside Windows Sandbox.

## Packages built on the host

`dotnet publish tests/apps/WindowHost -c Release -p:SparPackages=exe%3Bmsix`, with `SparSignCommand` running signtool
on a test `.pfx`, and `SparMsixPublisher`, `Company` and `Description` on the command line:

| Output | Bytes | Signing |
|---|---:|---|
| `WindowHost.exe` in the publication | 6,820,144 | 171–204 ms |
| `WindowHost-1.2.0-x64.exe` | 6,820,144 | (the signed executable, copied) |
| `WindowHost-1.2.0-x64.exe.sha256` | 92 | matches `Get-FileHash` |
| `WindowHost-1.2.0-x64.msix` | 2,972,484 | 244 ms |

The MSIX's entries: `WindowHost.exe` (the signed one), `Assets/StoreLogo.png` (50 px), `Assets/Square44x44Logo.png`
(44 px), `Assets/Square150x150Logo.png` (150 px), `AppxManifest.xml`, `AppxBlockMap.xml`, `[Content_Types].xml`,
`AppxMetadata/CodeIntegrity.cat` and `AppxSignature.p7x`. `Get-AuthenticodeSignature` named the test certificate as
signer of both files, with status `UnknownError` (its root is trusted nowhere on the host). The manifest has the same
elements as the packaging spike's `excluded` variant (`spikes/packaging/msix/AppxManifest.xml` with the exclusion),
with Spar's names for the logos.

## The SDK's MSIX installed in Windows Sandbox

The Notebook published by the SDK with `-p:SparPackages=msix`, `SparMsixPublisher=CN=Spar Spike` and the spike's
certificate (`Notebook-0.1.0-dev-x64.msix`, 6,003,052 B), put in place of the spike's own `excluded` package in its
payload, then the spike's session `data-excluded` (`dotnet run spikes/packaging/Driver.cs -- data-excluded`) in a fresh
offline Windows Sandbox, guest build 26100.10022. The spike's own package was put back afterwards.

| Step | Result |
|---|---|
| Certificate trusted in the guest (`certutil -addstore TrustedPeople`) | 472 ms |
| `Add-AppxPackage` | 5.9 s; version 0.1.0.0, family `com.example.Notebook_vgm383gq5ayrp`, under `C:\Program Files\WindowsApps\` |
| Started from its Start-menu entry | the packaged `Notebook.exe` ran from the package folder |
| Data root, packaged | `%LOCALAPPDATA%\com.example.Notebook`, 157 files (`app-version.json` among them); the package's `LocalCache\Local\com.example.Notebook` never created |
| The same app as a bare executable | the same folder, 180 files |
| Packaged again | the same folder, 181 files; the package's folder still absent |
| `Remove-AppxPackage` | the data folder stays, 179 files |

The same outcome the spike measured for its hand-written `excluded` manifest.

## Tests

- `Spar.Sdk.Tasks.Tests`, `PackageTasksTests`: 38 tests (the manifest, names, versions and publisher check; the
  layout and every SPAR143 fact; the checksum line; the signing command's quoting, order, failure and a password that
  never reaches the log). With the rest of the project: 152 of 152.
- `Spar.PackageTests`, `AppPackagesTests`: a new app from the packed template with the packages guide's facts block,
  published with both packages and signed through the environment by signtool from the restored package; the
  wrong-request cases fail before NativeAOT with SPAR141, SPAR142 and SPAR143. With the guide-block checks
  (`GuideSnippetTests`): 6 of 6 in 1 min 4 s, packing Spar's packages included; the new app's exe 6,655,264 B, its
  MSIX 2,976,107 B.

## Not verified

- An app signed with a real certificate or Azure Artifact Signing (a check that needs the user's account).
- `win-arm64` packages: no Arm64 machine; the manifest's architecture comes from the runtime identifier.
- The MSIX on a high-DPI display: the logos are single nominal-size files, so Windows scales them.
- The executable's taskbar grouping inside the package (the host sets its own AppUserModelID; M4b).
