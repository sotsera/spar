# Why a toast does not appear in Windows Sandbox (RESULTS.md): the notification services and settings, then a toast
# from PowerShell under its own registered AppUserModelId and one from the probe, with the top-level windows listed
# every 250 ms for 10 s, the toast history read back, and the notification centre opened (Win+N) for a screenshot.
#   diag.ps1 <label> <aumid>
param([string]$Label, [string]$Aumid)
$ErrorActionPreference = 'Continue'
$out = 'C:\spar\out'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Keys {
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public static void WinN() {
        keybd_event(0x5B, 0, 0, UIntPtr.Zero); keybd_event(0x4E, 0, 0, UIntPtr.Zero);
        keybd_event(0x4E, 0, 2, UIntPtr.Zero); keybd_event(0x5B, 0, 2, UIntPtr.Zero);
    }
}
'@

function Screenshot($name) {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save((Join-Path $out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
}

function TopLevel {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
    @($all | ForEach-Object { "$($_.Current.Name) [$($_.Current.ClassName)]" })
}

function Watch($seconds) {
    $before = TopLevel
    $seen = @{}
    $deadline = (Get-Date).AddSeconds($seconds)
    $shot = $false
    while ((Get-Date) -lt $deadline) {
        foreach ($name in TopLevel) {
            if ($before -notcontains $name -and -not $seen.ContainsKey($name)) { $seen[$name] = (Get-Date).ToString('HH:mm:ss.fff') }
        }
        if ($seen.Count -gt 0 -and -not $shot) { Start-Sleep -Milliseconds 400; Screenshot "$Label-popup"; $shot = $true }
        Start-Sleep -Milliseconds 250
    }
    $seen
}

$result = [ordered]@{}
$result.services = @(Get-Service -Name 'Wpn*' -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) $($_.Status) $($_.StartType)" })
$result.processes = @(Get-Process -Name ShellExperienceHost, StartMenuExperienceHost, explorer -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) $($_.Id) session $($_.SessionId)" })
$keys = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications', 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings',
        'HKCU:\Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications', 'HKLM:\Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications',
        'HKCU:\Software\Policies\Microsoft\Windows\Explorer', 'HKLM:\Software\Policies\Microsoft\Windows\Explorer'
$result.registry = foreach ($key in $keys) {
    if (Test-Path $key) { [pscustomobject]@{ key = $key; values = (Get-ItemProperty $key | Select-Object * -ExcludeProperty PS* | ConvertTo-Json -Compress); children = @(Get-ChildItem $key -ErrorAction SilentlyContinue | ForEach-Object { $_.PSChildName }) } }
    else { [pscustomobject]@{ key = $key; missing = $true } }
}

# A toast from PowerShell's own AppUserModelId, which Windows registers through its Start menu shortcut.
$powershell = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
try {
    [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
    [void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
    $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
    $xml.LoadXml('<toast><visual><binding template="ToastGeneric"><text>PowerShell toast</text><text>diagnostic</text></binding></visual></toast>')
    $notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($powershell)
    $result.powershellSetting = "$($notifier.Setting)"
    $notifier.Show([Windows.UI.Notifications.ToastNotification]::new($xml))
    $result.powershellShown = $true
} catch { $result.powershellError = "$_" }
$result.powershellWindows = Watch 10
try { $result.powershellHistory = @([Windows.UI.Notifications.ToastNotificationManager]::History.GetHistory($powershell)).Count } catch { $result.powershellHistoryError = "$_" }

# The probe's toast, under the AppUserModelId the driver registered.
& "$env:LOCALAPPDATA\Programs\RegProbe\RegProbe.exe" toast $Aumid protocol diag | Out-Null
Start-Sleep -Milliseconds 1500
Screenshot "$Label-banner"
$result.probeWindows = Watch 10
try { $result.probeHistory = @([Windows.UI.Notifications.ToastNotificationManager]::History.GetHistory($Aumid)).Count } catch { $result.probeHistoryError = "$_" }

[Keys]::WinN()
Start-Sleep -Seconds 3
Screenshot "$Label-centre"
$result.centreWindows = TopLevel
$result | ConvertTo-Json -Depth 6 | Out-File -Encoding utf8 (Join-Path $out "$Label.json")

# The notification centre's UI Automation tree: every named element under the root, raw view, to find the toasts.
function Named($element, $depth, [ref]$count) {
    $list = @()
    if ($depth -gt 30 -or $count.Value -gt 4000) { return $list }
    $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
    $child = $walker.GetFirstChild($element)
    while ($child) {
        $count.Value++
        $c = $child.Current
        if ($c.Name -or $c.AutomationId) {
            $toggle = $null
            try { $toggle = "$($child.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)" } catch { }
            $list += [pscustomobject]@{ depth = $depth; name = $c.Name; type = $c.ControlType.ProgrammaticName; class = $c.ClassName; id = $c.AutomationId; pid = $c.ProcessId; toggle = $toggle
                rect = "$([int]$c.BoundingRectangle.X),$([int]$c.BoundingRectangle.Y),$([int]$c.BoundingRectangle.Width),$([int]$c.BoundingRectangle.Height)" }
        }
        $list += Named $child ($depth + 1) $count
        $child = $walker.GetNextSibling($child)
    }
    $list
}
$count = 0
Named ([System.Windows.Automation.AutomationElement]::RootElement) 0 ([ref]$count) | ConvertTo-Json -Depth 3 | Out-File -Encoding utf8 (Join-Path $out "$Label-tree.json")
Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -or $_.Name -like '*Experience*' } | ForEach-Object { "$($_.Name) $($_.Id)" } | Out-File (Join-Path $out "$Label-processes.txt")

# The user's notification state (6 = quiet time, the first hour after a new user's first sign-in) and the notification
# centre's own windows, found by process, with their UI Automation trees.
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class Shell {
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
    delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    public static List<string> Windows(uint pid) {
        var list = new List<string>();
        EnumWindows((hwnd, data) => {
            uint owner; GetWindowThreadProcessId(hwnd, out owner);
            if (owner == pid) {
                var c = new StringBuilder(256); GetClassName(hwnd, c, 256);
                var t = new StringBuilder(256); GetWindowText(hwnd, t, 256);
                list.Add(hwnd.ToInt64() + "|" + c + "|" + t + "|" + IsWindowVisible(hwnd));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
'@
$state = 0
$hr = [Shell]::SHQueryUserNotificationState([ref]$state)
$extra = [ordered]@{ notificationState = $state; hr = $hr }
[System.Windows.Forms.SendKeys]::SendWait("{ESC}")
Start-Sleep -Seconds 1
[Keys]::WinN()
Start-Sleep -Seconds 3
$shellHost = Get-Process ShellExperienceHost -ErrorAction SilentlyContinue | Select-Object -First 1
$extra.windows = if ($shellHost) { @([Shell]::Windows([uint32]$shellHost.Id)) } else { @() }
$extra.trees = @()
foreach ($line in $extra.windows) {
    $parts = $line.Split('|')
    if ($parts[3] -ne 'True') { continue }
    try {
        $element = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr][long]$parts[0])
        $n = 0
        $extra.trees += [pscustomobject]@{ window = $line; elements = @(Named $element 0 ([ref]$n)) }
    } catch { $extra.trees += [pscustomobject]@{ window = $line; error = "$_" } }
}
Screenshot "$Label-centre2"
$extra | ConvertTo-Json -Depth 6 | Out-File -Encoding utf8 (Join-Path $out "$Label-extra.json")

# The centre is drawn but not reachable through UI Automation from here, so the newest toast is clicked by position:
# its chevron (expands it, showing its buttons), then its body.
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Pointer {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    public static void Click(int x, int y) {
        SetCursorPos(x, y); System.Threading.Thread.Sleep(200);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(80); mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }
}
'@
[Pointer]::Click(1248, 116)
Start-Sleep -Seconds 2
Screenshot "$Label-expanded"
[Pointer]::Click(1300, 160)
Start-Sleep -Seconds 5
Screenshot "$Label-clicked"
