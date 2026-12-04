# One step of the distribution spike inside Windows Sandbox (RESULTS.md); the driver runs each with wsb exec. Results
# go to C:\spar\out as JSON and PNG.
#   step.ps1 snapshot <label>            registry, Start menu, packages and install folders that name the probe
#   step.ps1 toast <aumid> <label>       a notification for that AppUserModelID: the notifier's setting, history, a screenshot
#   step.ps1 open <target> <label>       Start-Process on a URI or a file, then a screenshot and the launches seen
#   step.ps1 screenshot <label>
param([string]$Step, [string]$A, [string]$B)
$ErrorActionPreference = 'Continue'
$out = 'C:\spar\out'

function Save($label, $value) {
    $value | ConvertTo-Json -Depth 6 | Out-File -Encoding utf8 (Join-Path $out "$label.json")
}

function Screenshot($label) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save((Join-Path $out "$label.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
}

function Keys($root) {
    $found = @()
    foreach ($path in @("$root\Software\Classes\sparprobe", "$root\Software\Classes\sparprobe-msix", "$root\Software\Classes\.sparnote",
                        "$root\Software\Classes\com.example.DistProbe.sparnote", "$root\Software\Classes\AppUserModelId\com.example.DistProbe")) {
        if (Test-Path "Registry::$path") {
            $found += [pscustomobject]@{ key = $path; values = (Get-ItemProperty "Registry::$path" | Select-Object * -ExcludeProperty PS*) }
        }
    }
    foreach ($view in @('Software\Microsoft\Windows\CurrentVersion\Uninstall', 'Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall')) {
        Get-ChildItem "Registry::$root\$view" -ErrorAction SilentlyContinue | ForEach-Object {
            $p = Get-ItemProperty $_.PSPath
            if ($p.DisplayName -like '*DistProbe*') {
                $found += [pscustomobject]@{ key = $_.Name; values = ($p | Select-Object DisplayName, DisplayVersion, Publisher, InstallLocation, UninstallString, EstimatedSize, SystemComponent, WindowsInstaller) }
            }
        }
    }
    $found
}

function Shortcuts {
    $shell = New-Object -ComObject Shell.Application
    $dirs = @("$env:APPDATA\Microsoft\Windows\Start Menu\Programs", "$env:ProgramData\Microsoft\Windows\Start Menu\Programs")
    foreach ($dir in $dirs) {
        Get-ChildItem $dir -Recurse -Filter '*DistProbe*.lnk' -ErrorAction SilentlyContinue | ForEach-Object {
            $item = $shell.Namespace($_.DirectoryName).ParseName($_.Name)
            [pscustomobject]@{ path = $_.FullName; aumid = $item.ExtendedProperty('System.AppUserModel.ID'); target = $item.ExtendedProperty('System.Link.TargetParsingPath') }
        }
    }
}

switch ($Step) {
    'snapshot' {
        $packages = Get-AppxPackage -Name '*DistProbe*' | Select-Object Name, Version, PackageFamilyName, InstallLocation, SignatureKind
        $folders = @("$env:LOCALAPPDATA\Programs\DistProbe", "$env:ProgramFiles\DistProbe", "$env:LOCALAPPDATA\Programs\Notebook") | Where-Object { Test-Path $_ } |
            ForEach-Object { [pscustomobject]@{ folder = $_; files = (Get-ChildItem $_ -Recurse -File | ForEach-Object { "$($_.Name) $($_.Length)" }) } }
        $apps = Get-StartApps | Where-Object { $_.Name -like '*DistProbe*' -or $_.Name -like '*Notebook*' }
        Save $A ([pscustomobject]@{ hkcu = @(Keys 'HKEY_CURRENT_USER'); hklm = @(Keys 'HKEY_LOCAL_MACHINE'); shortcuts = @(Shortcuts); startApps = @($apps); packages = @($packages); folders = @($folders) })
    }
    'toast' {
        $result = [ordered]@{ aumid = $A }
        try {
            [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
            [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
            $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
            $xml.LoadXml("<toast><visual><binding template='ToastGeneric'><text>DistProbe $B</text><text>A notification from the distribution spike</text></binding></visual></toast>")
            $toast = [Windows.UI.Notifications.ToastNotification]::new($xml)
            $toast.Tag = $B
            $notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($A)
            $result.setting = "$($notifier.Setting)"
            $notifier.Show($toast)
            $result.shown = $true
        } catch { $result.error = "$_" }
        Start-Sleep -Seconds 2
        Screenshot $B
        try { $result.history = @([Windows.UI.Notifications.ToastNotificationManager]::History.GetHistory($A)).Count } catch { $result.historyError = "$_" }
        Save $B $result
    }
    'open' {
        $before = if (Test-Path "$out\launches.jsonl") { (Get-Content "$out\launches.jsonl").Count } else { 0 }
        $result = [ordered]@{ target = $A }
        try { Start-Process $A; $result.started = $true } catch { $result.error = "$_" }
        Start-Sleep -Seconds 4
        Screenshot $B
        $lines = if (Test-Path "$out\launches.jsonl") { @(Get-Content "$out\launches.jsonl") } else { @() }
        $result.launches = [string[]]@($lines | Select-Object -Skip $before)
        $result.windows = @(Get-Process | Where-Object { $_.MainWindowTitle } | ForEach-Object { "$($_.ProcessName): $($_.MainWindowTitle)" })
        Save $B $result
    }
    'screenshot' { Screenshot $A }
}
