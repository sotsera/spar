# Whether a notification-area icon with this GUID is on the taskbar now, the entries Windows keeps for icons, the app's
# own tray lines from its log, and a screenshot (RESULTS.md, the moved executable's tray icon).
#   tray.ps1 <guid> <label>
param([string]$Guid, [string]$Label)
$ErrorActionPreference = 'Continue'
$out = 'C:\spar\out'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class TrayProbe {
    [StructLayout(LayoutKind.Sequential)]
    public struct Identifier { public uint cbSize; public IntPtr hWnd; public uint uID; public Guid guidItem; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll")]
    public static extern int Shell_NotifyIconGetRect(ref Identifier identifier, out Rect rect);
    public static string Find(Guid guid) {
        var id = new Identifier { cbSize = (uint)Marshal.SizeOf(typeof(Identifier)), guidItem = guid };
        Rect rect;
        var hr = Shell_NotifyIconGetRect(ref id, out rect);
        return hr == 0 ? string.Format("present at {0},{1},{2},{3}", rect.Left, rect.Top, rect.Right, rect.Bottom) : string.Format("absent (0x{0:x8})", hr);
    }
}
'@

$entries = @(Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' -ErrorAction SilentlyContinue | ForEach-Object {
    $p = Get-ItemProperty $_.PSPath
    [pscustomobject]@{ key = $_.PSChildName; executable = $p.ExecutablePath; iconGuid = $p.IconGuid; uid = $p.UID; tooltip = $p.InitialTooltip; promoted = $p.IsPromoted }
})

$log = @(Get-ChildItem "$env:LOCALAPPDATA\com.example.tests.WindowHost" -Recurse -File -Filter 'app*.log' -ErrorAction SilentlyContinue |
    ForEach-Object { Get-Content $_.FullName | Where-Object { $_ -match 'tray' } | ForEach-Object { [string]$_ } })

[pscustomobject]@{
    guid = $Guid
    icon = [TrayProbe]::Find([Guid]$Guid)
    processes = @(Get-Process WindowHost -ErrorAction SilentlyContinue | Select-Object Id, Path)
    entries = $entries
    trayLog = $log
} | ConvertTo-Json -Depth 5 | Out-File -Encoding utf8 (Join-Path $out "$Label.json")

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
$bitmap.Save((Join-Path $out "$Label.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$graphics.Dispose(); $bitmap.Dispose()
