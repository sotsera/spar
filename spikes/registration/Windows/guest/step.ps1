# One step of the registration spike inside Windows Sandbox (RESULTS.md); the driver runs each with wsb exec. Results go
# to C:\spar\out as JSON, text and PNG.
#   step.ps1 snapshot <label>          registry, Start menu, packages and folders that name the probe
#   step.ps1 screenshot <label>
#   step.ps1 open <target> <label>     Start-Process on a URI or a file, then a screenshot
#   step.ps1 click <what> <label>      opens the notification centre and clicks the newest toast's body ("body") or
#                                      its button with the real mouse, then a screenshot, then clears the centre
#   step.ps1 settings <label>          Settings' installed apps, then a screenshot
param([string]$Step, [string]$A, [string]$B)
$ErrorActionPreference = 'Continue'
$out = 'C:\spar\out'

Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Mouse {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    public static void Click(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(150);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(80);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public static void WinN() {
        keybd_event(0x5B, 0, 0, UIntPtr.Zero); keybd_event(0x4E, 0, 0, UIntPtr.Zero);
        keybd_event(0x4E, 0, 2, UIntPtr.Zero); keybd_event(0x5B, 0, 2, UIntPtr.Zero);
    }
    public static void Escape() { keybd_event(0x1B, 0, 0, UIntPtr.Zero); keybd_event(0x1B, 0, 2, UIntPtr.Zero); }
}
'@

function Save($label, $value) {
    $value | ConvertTo-Json -Depth 6 | Out-File -Encoding utf8 (Join-Path $out "$label.json")
}

function Screenshot($label) {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save((Join-Path $out "$label.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
}

function Keys($root) {
    $found = @()
    foreach ($path in @("$root\Software\Classes\sparreg", "$root\Software\Classes\.sparreg", "$root\Software\Classes\com.example.RegProbe.sparreg",
                        "$root\Software\Classes\AppUserModelId\com.example.RegProbe", "$root\Software\Classes\CLSID\{4E8F2B61-9C3A-4D5E-8A7B-1C2D3E4F5A6B}\LocalServer32",
                        "$root\Software\Microsoft\Windows\CurrentVersion\Uninstall\com.example.RegProbe")) {
        if (Test-Path "Registry::$path") {
            $found += [pscustomobject]@{ key = $path; values = (Get-ItemProperty "Registry::$path" | Select-Object * -ExcludeProperty PS*) }
        }
    }
    $found
}

function Elements($element, $depth) {
    $list = @()
    if ($depth -gt 12) { return $list }
    $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
    $child = $walker.GetFirstChild($element)
    while ($child) {
        $c = $child.Current
        $list += [pscustomobject]@{ depth = $depth; name = $c.Name; type = $c.ControlType.ProgrammaticName; class = $c.ClassName; id = $c.AutomationId
            rect = "$([int]$c.BoundingRectangle.X),$([int]$c.BoundingRectangle.Y),$([int]$c.BoundingRectangle.Width),$([int]$c.BoundingRectangle.Height)" }
        $list += Elements $child ($depth + 1)
        $child = $walker.GetNextSibling($child)
    }
    $list
}

switch ($Step) {
    'snapshot' {
        $packages = Get-AppxPackage -Name '*RegProbe*' | Select-Object Name, Version, PackageFamilyName, InstallLocation
        $shell = New-Object -ComObject Shell.Application
        $shortcuts = foreach ($dir in @("$env:APPDATA\Microsoft\Windows\Start Menu\Programs", "$env:ProgramData\Microsoft\Windows\Start Menu\Programs")) {
            Get-ChildItem $dir -Recurse -Filter '*RegProbe*.lnk' -ErrorAction SilentlyContinue | ForEach-Object {
                $item = $shell.Namespace($_.DirectoryName).ParseName($_.Name)
                [pscustomobject]@{ path = $_.FullName; aumid = $item.ExtendedProperty('System.AppUserModel.ID'); activator = "$($item.ExtendedProperty('System.AppUserModel.ToastActivatorCLSID'))" }
            }
        }
        $apps = Get-StartApps | Where-Object { $_.Name -like '*RegProbe*' }
        Save $A ([pscustomobject]@{ user = "$env:USERNAME"; hkcu = @(Keys 'HKEY_CURRENT_USER'); hklm = @(Keys 'HKEY_LOCAL_MACHINE'); shortcuts = @($shortcuts); startApps = @($apps); packages = @($packages) })
    }
    'screenshot' { Screenshot $A }
    'open' {
        $result = [ordered]@{ target = $A }
        try { Start-Process $A; $result.started = $true } catch { $result.error = "$_" }
        Start-Sleep -Seconds 4
        Screenshot $B
        Save $B $result
    }
    'click' {
        # Banners never appear in the Sandbox (RESULTS.md), but every toast reaches the notification centre, which
        # UI Automation cannot see from a wsb exec process: open it with Win+N and click the newest toast by position
        # (the Sandbox's 1520x823 screen): its body, or its chevron and then its one button. Then clear the centre.
        $result = [ordered]@{ what = $A }
        Start-Sleep -Seconds 2
        [Mouse]::WinN()
        Start-Sleep -Seconds 2
        Screenshot "$B-centre"
        if ($A -eq 'body') {
            $result.at = '1300,160'
            [Mouse]::Click(1300, 160)
        } else {
            [Mouse]::Click(1248, 116)
            Start-Sleep -Milliseconds 1500
            Screenshot "$B-expanded"
            $result.at = '1340,217'
            [Mouse]::Click(1340, 217)
        }
        Start-Sleep -Seconds 4
        Screenshot $B
        [Mouse]::Escape()
        Start-Sleep -Seconds 1
        [Mouse]::WinN()
        Start-Sleep -Seconds 2
        [Mouse]::Click(1459, 32)
        Start-Sleep -Seconds 1
        [Mouse]::Escape()
        Save $B $result
    }
    'settings' {
        Start-Process 'ms-settings:appsfeatures'
        Start-Sleep -Seconds 6
        Screenshot $A
        $settings = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Settings')))
        $names = if ($settings) { @(Elements $settings 0 | Where-Object { $_.name } | ForEach-Object { $_.name } | Select-Object -Unique -First 200) } else { @() }
        Save $A ([ordered]@{ window = [bool]$settings; names = $names; regprobe = [bool]($names | Where-Object { $_ -like '*RegProbe*' }) })
        Get-Process SystemSettings -ErrorAction SilentlyContinue | Stop-Process -Force
    }
}
