---
title: Packages and signing
description: Publish a Spar app as a signed executable, an MSIX package or an MSI, with its name, icon and publisher from the project.
---

# Packages and signing

`dotnet publish -c Release` makes the app's executable. To ship it, ask the same publish for packages:

```powershell
dotnet publish Notes -c Release -p:SparPackages=exe%3Bmsix%3Bmsi
```

`%3B` is an escaped `;`, the separator between formats on a command line. The packages go to `Notes/bin/Production/packages/`, named `<app>-<version>-<architecture>.<format>`:

| Format | What it is | Needs |
|---|---|---|
| `exe` | The executable alone, as people download it, with `Notes-1.4.0-x64.exe.sha256` beside it | a single-file publication: NativeAOT (the default) or `PublishSingleFile` |
| `msix` | A Windows package that installs per user, updates in place and removes cleanly | Windows 11, a signing command, the facts below |
| `msi` | A Windows Installer package, per user by default or per machine, as IT deploys it; Windows 10 too | WiX, referenced by the app (section 2), the facts below |

Packages are made on the OS they are for, as the executable is: the Windows formats on Windows, for `win-x64` or `win-arm64`. Only a Production publish (`-c Release`) makes packages or signs.

## 1. The app's facts

A package shows the app's name, icon, publisher and description, in the installer, the Start menu and Settings. They come from the app's project file (`Notes/Notes.csproj` for an app named Notes), inside `<Project>`:

<!-- project-snippet: package-facts -->
```xml
<PropertyGroup>
  <!-- What people see: the name, the icon (a square PNG of at least 256 px), the publisher and a description. -->
  <Version>1.4.0</Version>
  <SparAppName>Notes</SparAppName>
  <SparAppIcon>assets/notes.png</SparAppIcon>
  <Company>Contoso</Company>
  <Description>Notes kept on your own machine</Description>

  <!-- MSIX only: the subject of the certificate that signs the package, exactly as the certificate has it. -->
  <SparMsixPublisher>CN=Contoso, O=Contoso, C=US</SparMsixPublisher>
</PropertyGroup>
```

- `Version` is the app's version. The packages take their numbers from `FileVersion`, which is the version's numbers and a 0 unless you set it (`1.4.0` gives `1.4.0.0`). The MSIX uses all four, each at most 65535. The MSI uses the first three, as Windows Installer compares only those: the first two at most 255, the third at most 65535.
- `SparAppName` names the Start menu entry and, for the MSI, the install folder, so it cannot hold `< > : " / \ | ? *`.
- `SparAppIcon` becomes the executable's icon, the MSIX's logos and the MSI's icon in Settings.
- `Company` is the publisher people see. The MSIX and the MSI need it; the MSIX also needs `Description`, which the MSI shows when it is set.
- `SparMsixPublisher` must equal the subject of the certificate that signs the MSIX, or Windows refuses to install it. Read it from the certificate's details, or with `Get-PfxCertificate contoso.pfx | Select-Object Subject` in PowerShell.

A fact a format needs and does not have fails the publish, naming the property: SPAR143 for the MSIX, SPAR146 for the MSI.

## 2. The MSI's WiX

Spar builds the MSI with the [WiX Toolset](https://wixtoolset.org/), which the app references itself. WiX's binaries come under its [Open Source Maintenance Fee EULA](https://github.com/wixtoolset/wix/blob/main/OSMFEULA.txt): using them binds you to it, and users that generate revenue pay its fee. Spar never accepts it for you. Read it, and once you accept it, add WiX and say so in the app's project:

<!-- project-snippet: msi-wix -->
```xml
<ItemGroup>
  <!-- WiX, which builds the MSI. Spar keeps its build files out of the app's own build. -->
  <PackageReference Include="WixToolset.Sdk" Version="6.0.2" />
</ItemGroup>

<PropertyGroup>
  <!-- I have read WiX's licence, the Open Source Maintenance Fee EULA, and accept it. -->
  <SparWixLicenseAccepted>true</SparWixLicenseAccepted>
</PropertyGroup>
```

With central package management, the version goes in `Directory.Packages.props` as usual. Without both the reference and the property, `msi` fails with SPAR146.

## 3. Signing

Windows warns before it runs an unsigned executable from the internet, and installs no unsigned MSIX. Spar signs with your own command: set `SparSignCommand` to the command line that signs one file, with `{file}` where the file goes. After a Production publish, Spar runs it once for the executable, before packing it, then once for each package. `{file}` becomes the file's full path in double quotes. The command runs through `cmd.exe` (on Linux, `/bin/sh`) in the project's folder; when it fails, the publish fails with its output. Spar never writes the command line to the build's log, since it may carry a password; keep a password out of the project file anyway, and pass the command from the environment or the command line.

[SignTool](https://learn.microsoft.com/windows/win32/seccrypto/signtool) comes with the Windows SDK. With a certificate file, its password in the environment variable `PFX_PASSWORD`:

```powershell
$env:SparSignCommand = 'signtool sign /fd SHA256 /f C:\keys\contoso.pfx /p %PFX_PASSWORD% /tr http://timestamp.digicert.com /td SHA256 {file}'
dotnet publish Notes -c Release -p:SparPackages=exe%3Bmsix%3Bmsi
```

MSBuild reads an environment variable as the property of the same name, as a CI secret is usually passed. `%PFX_PASSWORD%` is expanded by `cmd.exe` when the command runs. With a certificate installed in your certificate store, name it by its thumbprint instead of `/f` and `/p`: `/sha1 <thumbprint>`. The timestamp (`/tr`, `/td`) keeps the signature valid after the certificate expires; use your certificate authority's timestamp server.

With [Azure Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/how-to-signing-integrations) (formerly Trusted Signing), SignTool signs through the service's client library and a `metadata.json` naming the account, as that page shows:

```powershell
$env:SparSignCommand = 'signtool sign /fd SHA256 /tr http://timestamp.acs.microsoft.com /td SHA256 /dlib C:\tools\ArtifactSigning\bin\x64\Azure.CodeSigning.Dlib.dll /dmdf C:\keys\metadata.json {file}'
```

An MSIX must be signed with SHA-256 (`/fd SHA256`), the hash makeappx packs it with ([sign an app package using SignTool](https://learn.microsoft.com/windows/msix/package/sign-app-package-using-signtool)).

An MSI need not be signed to install; sign it so Windows can name you as its publisher. Before it installs, Windows Installer checks every MSI against the machine's software restriction policy. On a machine with no network that check took about 120 seconds in our tests, signed or not, while the same machine installed an MSIX in a few seconds.

## 4. What each package holds

**`exe`:** the signed executable, and a `.sha256` file with its SHA-256 as `sha256sum` writes it, which people can check with `Get-FileHash` or `sha256sum -c`.

**`msix`:** the signed executable and everything published beside it (debug symbols aside), the logos made from `SparAppIcon`, and the package's manifest: the app's name and description, `Company` as the publisher's name people see, a full-trust desktop app for Windows 11 or later. Spar takes makeappx from Microsoft's `Microsoft.Windows.SDK.BuildTools` package, which it restores only for an `msix` publish, so the build machine needs no Windows SDK for it.

MSIX normally redirects what an app writes under `%LOCALAPPDATA%` into the package's own folder. A Spar app's package excludes its data folder, `%LOCALAPPDATA%\<app id>`, from that redirection: the packaged app keeps its settings and data in the same folder as the executable alone would, so people moving between the formats keep their data, and removing the package leaves the data in place. That exclusion needs Windows 11; on Windows 10, ship the `msi` or the `exe`.

**`msi`:** the signed executable and everything published beside it (debug symbols aside), a Start menu entry, and an entry in Settings' installed apps with the app's icon. One MSI installs either way:

| How it is installed | Where | Rights |
|---|---|---|
| Opened, or `msiexec /i Notes-1.4.0-x64.msi` | the user's `%LOCALAPPDATA%\Programs\Notes`, the user's Start menu | none: no administrator prompt |
| `msiexec /i Notes-1.4.0-x64.msi ALLUSERS=1` | `C:\Program Files\Notes`, every user's Start menu | an administrator; add `/qn` for a silent install, as deployment tools do |

Each version replaces the one installed the same way, a rebuild of the same version included, and Windows Installer closes the app first if it runs. An older version than the one installed is refused. A per-user and a per-machine install are separate: one does not replace the other. The app keeps its settings and data in `%LOCALAPPDATA%\<app id>`, as the executable alone does, and removing the MSI leaves them there. Remove it from Settings, or with `msiexec /x Notes-1.4.0-x64.msi` (with `ALLUSERS=1` for a per-machine install).

## 5. Errors

| Code | Meaning |
|---|---|
| SPAR141 | `SparPackages` names a format Spar does not build, or one for another OS or runtime identifier |
| SPAR142 | Packages or signing on a publish that is not Production |
| SPAR143 | The MSIX lacks a fact, has one it cannot use, or has no `SparSignCommand` |
| SPAR144 | `SparSignCommand` has no `{file}`, or it failed for a file |
| SPAR145 | `exe` on a publication that is not a single file |
| SPAR146 | The MSI has no WiX reference or no `SparWixLicenseAccepted`, lacks a fact, or has one it cannot use |
