# Spar

Spar builds desktop apps for Windows and Linux from a C# backend and a web page. The page runs in WebView2 on Windows
and in WebKitGTK on Linux; the backend's contracts become typed TypeScript modules the page imports, and the app
publishes as one NativeAOT executable per OS, with its packages (exe, MSIX, MSI, deb, rpm, Flatpak) from the same
publish.

An app starts from the template:

```bash
dotnet new install Spar.Templates
dotnet new spar-app -n Notes
```

The new app names `Spar.Sdk` in its project and brings in the other Spar packages at the same version; it never
references them one by one.

- [Getting started](https://github.com/sotsera/spar/blob/main/docs/guide/getting-started.md), from an empty machine
  to a published app.
- [Packages and signing](https://github.com/sotsera/spar/blob/main/docs/guide/packages.md).
- [Source and issues](https://github.com/sotsera/spar).

Spar is at `0.x`: its API may change between minor versions. It is licensed under the MIT licence.
