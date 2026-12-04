# In the guest's user session (wsb exec -r ExistingLogin): installs the Notebook's signed 2.0 MSIX (its certificate
# already in TrustedPeople), runs the probe against it, and copies the app's log to the output.
$ErrorActionPreference = 'Stop'
$in = 'C:\spike\in'
$out = 'C:\spike\out'
Start-Transcript -Path "$out\guest-transcript.txt" | Out-Null
try {
    Add-AppxPackage "$in\Notebook-2.0.0-x64.msix"
    $package = Get-AppxPackage com.example.Notebook
    "package $($package.PackageFullName) at $($package.InstallLocation)"
    $exe = Join-Path $package.InstallLocation 'Notebook.exe'
    New-Item -ItemType Directory -Force C:\work | Out-Null
    Copy-Item -Recurse -Force "$in\probe" C:\work\probe
    & C:\work\probe\Probe.exe $package.PackageFamilyName $exe "$out\probe.txt" *> "$out\probe-console.txt"
    "probe exit $LASTEXITCODE"
    Copy-Item "$env:LOCALAPPDATA\com.example.Notebook\logs\app.log" "$out\app.log" -ErrorAction SilentlyContinue
}
finally {
    Stop-Transcript | Out-Null
    Set-Content "$out\guest-done.txt" 'done'
}
