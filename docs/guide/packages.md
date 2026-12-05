---
title: Packages and signing
description: Publish a Spar app as a signed executable, an MSIX package, an MSI, a deb, an rpm or a Flatpak, with its name, icon and publisher from the project.
---

# Packages and signing

`dotnet publish -c Release` makes the app's executable. To ship it, ask the same publish for packages:

```powershell
dotnet publish Notes -c Release -p:SparPackages=exe%3Bmsix%3Bmsi
```

On Linux, the same publish makes the Linux packages:

```bash
dotnet publish Notes -c Release -p:SparPackages=deb%3Brpm%3Bflatpak
```

`%3B` is an escaped `;`, the separator between formats on a command line. The packages go to `Notes/bin/Production/packages/`, named `<app>-<version>-<architecture>.<format>`:

| Format | What it is | Needs |
|---|---|---|
| `exe` | The executable alone, as people download it, with `Notes-1.4.0-x64.exe.sha256` beside it | a single-file publication: NativeAOT (the default) or `PublishSingleFile` |
| `msix` | A Windows package that installs per user, updates in place and removes cleanly | Windows 11, a signing command, the facts below |
| `msi` | A Windows Installer package, per user by default or per machine, as IT deploys it; Windows 10 too | WiX, referenced by the app (section 2), the facts below |
| `deb` | A Debian and Ubuntu package, installed with `apt` with the libraries the app needs | `dpkg-deb` on the build machine, the facts below |
| `rpm` | A Fedora package, installed with `dnf` with the libraries the app needs | `rpmbuild` on the build machine, the facts below |
| `flatpak` | A single-file Flatpak bundle, for any distribution with Flatpak, running in Flatpak's sandbox on the GNOME runtime | `flatpak-builder`, and the GNOME runtime and SDK on the build machine (section 5), the facts below |

Packages are made on the OS they are for, as the executable is: the Windows formats on Windows, for `win-x64` or `win-arm64`, and the Linux formats on Linux, for `linux-x64` or `linux-arm64`. Only a Production publish (`-c Release`) makes packages or signs.

`dpkg-deb` comes with Debian and Ubuntu; on Fedora, install it with `sudo dnf install dpkg`. `rpmbuild` comes with `sudo dnf install rpm-build` on Fedora, and with `sudo apt install rpm` on Debian and Ubuntu. `flatpak-builder` comes with `sudo apt install flatpak flatpak-builder` on Debian and Ubuntu, and with `sudo dnf install flatpak flatpak-builder` on Fedora. `spar doctor` says whether each is installed.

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

- `Version` is the app's version. The Windows packages take their numbers from `FileVersion`, which is the version's numbers and a 0 unless you set it (`1.4.0` gives `1.4.0.0`). The MSIX uses all four, each at most 65535. The MSI uses the first three, as Windows Installer compares only those: the first two at most 255, the third at most 65535. The deb and the rpm take `Version` itself, with `~` for a prerelease's hyphen (`1.4.0-preview.1` becomes `1.4.0~preview.1`), so a prerelease sorts before its release; it may hold letters, digits and `. + -`.
- `SparAppName` names the Start menu entry and the Linux applications menu's entry and, for the MSI, the install folder, so it cannot hold `< > : " / \ | ? *`.
- `SparAppIcon` becomes the executable's icon, the MSIX's logos, the MSI's icon in Settings and the Linux packages' icon. A Linux executable also carries it at 256 px (about 3 KB for a simple icon), which the bare executable's own registration writes for its menu entry.
- `Company` is the publisher people see. The MSIX, the MSI, the deb (its maintainer) and the rpm (its vendor) need it; the MSIX also needs `Description`, which the others show when it is set. The Flatpak names `Company` as its developer when it is set.
- `SparMsixPublisher` must equal the subject of the certificate that signs the MSIX, or Windows refuses to install it. Read it from the certificate's details, or with `Get-PfxCertificate contoso.pfx | Select-Object Subject` in PowerShell.

The rpm and the Flatpak also name the app's licence: set `PackageLicenseExpression`, the [SPDX expression](https://learn.microsoft.com/nuget/reference/msbuild-targets#packing-a-license-expression-or-a-license-file) .NET packages use (`MIT`, for instance); without it the rpm says `NOASSERTION` and the Flatpak names none. The deb and the rpm are named after `SparAppId`, in lower case with hyphens for underscores (`com.example.notes`): that is the name `apt` and `dnf` show and remove. The Flatpak is named `SparAppId` itself, which for a Flatpak needs at least three parts, such as `com.example.Notes`.

The Linux packages put the app in the applications menu under `SparAppCategories`, one or more [freedesktop.org categories](https://specifications.freedesktop.org/menu-spec/latest/category-registry.html) separated by semicolons, at least one of them a main category such as `Office`, `Development` or `Utility`; it is `Utility` unless you set it (`<SparAppCategories>Office;Finance</SparAppCategories>`).

A fact a format needs and does not have fails the publish, naming the property: SPAR143 for the MSIX, SPAR146 for the MSI, SPAR147 for the deb and the rpm, SPAR148 for the Flatpak.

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

On Linux the command gets the same files, through `/bin/sh`: the executable, then the deb, the rpm and the Flatpak. Linux checks no signature on an executable, and `apt` checks the signature of the repository a deb comes from rather than of the deb itself. An rpm can carry a signature of its own, made with a GPG key by `rpmsign --addsign` and checked by `rpm -K`. Flatpak, like `apt`, checks the signatures of the repositories it installs from, and installs a bundle file without one. A command that signs only the rpm can look at `{file}`'s extension and leave the other files as they are.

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

**`deb` and `rpm`:** the signed executable and everything published beside it (debug symbols aside) in `/usr/lib/<app id>/`, an entry in the applications menu named `SparAppName`, and the app's icon in each size up to `SparAppIcon`'s. Both name GTK 4 and WebKitGTK 6.0 at the versions Spar needs, so the package manager installs them with the app. No command is added to `PATH`: people start the app from the applications menu, or by its full path.

| Distribution | Install | Remove |
|---|---|---|
| Debian, Ubuntu | `sudo apt install ./Notes-1.4.0-x64.deb` | `sudo apt remove com.example.notes` |
| Fedora | `sudo dnf install ./Notes-1.4.0-x64.rpm` | `sudo dnf remove com.example.notes` |

Keep the `./`: without it, `apt` and `dnf` look for a package of that name in their repositories. A newer version installs over the one installed, also while the app runs: the running app goes on until it exits, and its next start is the new version. `apt` asks before installing an older version than the one installed, and `apt install -y` refuses it unless `--allow-downgrades` is added; `dnf` installs it. The older app then refuses to start on data a newer version wrote, as on Windows. The app keeps its settings and data in `~/.local/share/<app id>`, and removing the package leaves them there.

**`flatpak`:** the signed executable and everything published beside it (debug symbols aside), an entry in the applications menu named `SparAppName`, the app's icon in each size up to `SparAppIcon`'s, and its AppStream description, which software centres show: the name, the first line of `Description` as its summary, `Company` as its developer, the licence and the version. The app runs on the GNOME runtime, which brings GTK 4 and WebKitGTK; The bundle names Flathub as the runtime's source, so a machine without the runtime can get it from there with the app (the runtime and its graphics drivers take about 1.6 GB on disk, once for every app on it).

| Install | Start | Remove |
|---|---|---|
| `flatpak install --user ./Notes-1.4.0-x64.flatpak` | from the applications menu, or `flatpak run com.example.Notes` | `flatpak uninstall --user com.example.Notes` |

Without `--user`, Flatpak installs for every user and asks for an administrator. A newer version installs over the one installed, also while the app runs: the running app goes on until it exits, and its next start is the new version. Installing an older bundle replaces the newer one too; the older app then refuses to start on data a newer version wrote, as on Windows. The app keeps its settings and data in `~/.var/app/<app id>/data/<app id>`, Flatpak's folder for the app, and removing it leaves them there (`flatpak uninstall --delete-data` removes them too).

The sandbox lets the app show its window (Wayland, or X11 where there is no Wayland), use the GPU, and reach the desktop services Spar's features use: the notification area's icon, the file manager for "show in folder", and the session's lock and sleep signals. An app that declares notifications shows them through the desktop's notification portal, and the Flatpak exports a session-bus service under the app id, so a click on one of its notifications starts the app when it is not running. Files the user picks in an open or save dialog reach the app through Flatpak's portal. Nothing else is open: no network, no files beyond the app's own folder and what the user picks, no devices. To open more, add [Flatpak's permissions](https://docs.flatpak.org/en/latest/sandbox-permissions.html) to `SparFlatpakPermissions`, separated by semicolons:

```xml
<PropertyGroup>
  <!-- The app reaches a server, and reads and writes the user's Documents folder. -->
  <SparFlatpakPermissions>--share=network;--filesystem=xdg-documents</SparFlatpakPermissions>
</PropertyGroup>
```

Each permission widens what the app, and any page or code it runs, can reach on the user's machine, and software centres list them before installing. `--share=network` lets it reach any server and the local network; `--filesystem=home` or `host` lets it read and change all of the user's files, more than any one feature usually needs; `--device=all` gives it every device, cameras and microphones included; `--socket=session-bus` or `system-bus`, and `--talk-name` with a wildcard, let it call any desktop or system service, which can be a way out of the sandbox. Ask for the narrowest one that serves the feature.

## 5. The Flatpak's runtime

`flatpak-builder` builds the app against the GNOME runtime and SDK, version 51 unless `SparFlatpakRuntimeVersion` says another (`<SparFlatpakRuntimeVersion>50</SparFlatpakRuntimeVersion>`). Spar never installs them: install them once on the build machine from Flathub (about 4 GB on disk with the graphics drivers Flatpak adds):

```bash
flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
flatpak install --user flathub org.gnome.Platform//51 org.gnome.Sdk//51
```

A publish without them fails with SPAR148, giving this command. The bundle names Flathub as where its runtime comes from, so `flatpak install` on a machine without the runtime fetches it from there.

## 6. Errors

| Code | Meaning |
|---|---|
| SPAR141 | `SparPackages` names a format Spar does not build, or one for another OS or runtime identifier |
| SPAR142 | Packages or signing on a publish that is not Production |
| SPAR143 | The MSIX lacks a fact, has one it cannot use, or has no `SparSignCommand` |
| SPAR144 | `SparSignCommand` has no `{file}`, or it failed for a file |
| SPAR145 | `exe` on a publication that is not a single file |
| SPAR146 | The MSI has no WiX reference or no `SparWixLicenseAccepted`, lacks a fact, or has one it cannot use |
| SPAR147 | The deb or the rpm lacks a fact or has one it cannot use, or `dpkg-deb` or `rpmbuild` is not installed; `SparAppCategories` is not a list of menu categories |
| SPAR148 | The Flatpak lacks a fact or has one it cannot use (`SparAppId` with fewer than three parts, `SparFlatpakPermissions` or `SparFlatpakRuntimeVersion` it cannot read), or `flatpak-builder`, the GNOME runtime or its SDK is not installed |
