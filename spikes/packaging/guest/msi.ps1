# What the SDK's MSI of WindowHost left on the guest (M4a step 5, docs/evidence/m4a-msi.md): the install folders, the
# Start menu shortcuts and their AppUserModelID, Spar's HKMU value, the uninstall entries, the running process and the
# data root's app-version.json, written to C:\spar\out\<label>.json.
#   msi.ps1 <label>
param([string]$Label)
$ErrorActionPreference = 'Continue'
$out = 'C:\spar\out'
$name = 'Spar Window Host'
$id = 'com.example.tests.WindowHost'

$folders = foreach ($folder in @("$env:LOCALAPPDATA\Programs\$name", "$env:ProgramFiles\$name")) {
    [pscustomobject]@{
        folder = $folder
        exists = (Test-Path $folder)
        files = @(Get-ChildItem $folder -File -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) $($_.Length) $($_.VersionInfo.FileVersion)" })
    }
}

$shell = New-Object -ComObject WScript.Shell
$shortcuts = foreach ($menu in @("$env:APPDATA\Microsoft\Windows\Start Menu\Programs", "$env:ProgramData\Microsoft\Windows\Start Menu\Programs")) {
    $link = Join-Path $menu "$name.lnk"
    if (Test-Path $link) {
        $target = $shell.CreateShortcut($link).TargetPath
        [pscustomobject]@{ link = $link; target = $target }
    }
}

$apps = @(Get-StartApps | Where-Object { $_.AppID -eq $id -or $_.Name -eq $name } | ForEach-Object { "$($_.Name) | $($_.AppID)" })

$keys = foreach ($root in @('HKCU:', 'HKLM:')) {
    $key = "$root\Software\Spar\$id"
    [pscustomobject]@{ key = $key; installer = (Get-ItemProperty $key -ErrorAction SilentlyContinue).Installer }
}

$uninstall = foreach ($root in @('HKCU:', 'HKLM:')) {
    Get-ChildItem "$root\Software\Microsoft\Windows\CurrentVersion\Uninstall" -ErrorAction SilentlyContinue |
        ForEach-Object { Get-ItemProperty $_.PSPath } |
        Where-Object { $_.DisplayName -eq $name } |
        ForEach-Object { [pscustomobject]@{ root = $root; key = $_.PSChildName; version = $_.DisplayVersion; publisher = $_.Publisher; icon = $_.DisplayIcon; comments = $_.Comments; location = $_.InstallLocation } }
}

$process = @(Get-Process WindowHost -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Id) $($_.Path)" })
$record = "$env:LOCALAPPDATA\$id\app-version.json"

[pscustomobject]@{
    label = $Label
    folders = $folders
    shortcuts = @($shortcuts)
    startApps = $apps
    sparKeys = $keys
    uninstall = @($uninstall)
    processes = $process
    appVersion = if (Test-Path $record) { [IO.File]::ReadAllText($record) } else { $null }
    dataRootExists = (Test-Path "$env:LOCALAPPDATA\$id")
} | ConvertTo-Json -Depth 5 | Out-File -Encoding utf8 (Join-Path $out "$Label.json")
