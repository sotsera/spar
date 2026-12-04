# The MSIX relaunch spike (RESULTS.md) on the host: stages the probe, the Notebook's signed 2.0 MSIX and its
# certificate (as tests/Spar.SandboxTests published them), starts a Windows Sandbox (no network), trusts the
# certificate as SYSTEM, opens the user session, runs guest.ps1 there and stops the sandbox. Output in
# artifacts/msix-relaunch/out.
#   dotnet publish spikes/msix-relaunch/Probe -c Release -o artifacts/msix-relaunch/in/probe
#   pwsh spikes/msix-relaunch/run.ps1
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
$in = "$repo\artifacts\msix-relaunch\in"
$out = "$repo\artifacts\msix-relaunch\out"
$packages = "$repo\tests\Spar.SandboxTests\obj\sandbox-payloads\Notebook.EndToEndTests\notebook-packages"
Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item "$packages\2.0.0\Notebook-2.0.0-x64.msix", "$packages\notebook.cer", "$PSScriptRoot\guest.ps1" $in -Force

$config = "<Configuration><Networking>Disable</Networking><ClipboardRedirection>Disable</ClipboardRedirection>" +
    "<MappedFolders><MappedFolder><HostFolder>$in</HostFolder><SandboxFolder>C:\spike\in</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>" +
    "<MappedFolder><HostFolder>$out</HostFolder><SandboxFolder>C:\spike\out</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders></Configuration>"
$id = [guid]::NewGuid().ToString()
$clock = [Diagnostics.Stopwatch]::StartNew()
function Note($text) { $line = "{0,7:0.0} s  {1}" -f $clock.Elapsed.TotalSeconds, $text; $line; Add-Content "$out\host.txt" $line }

function Wait-Exec($runAs) {
    for ($i = 0; $i -lt 120; $i++) {
        wsb exec --id $id -r $runAs -c "cmd /c exit 0" --raw *> $null
        if ($LASTEXITCODE -eq 0) { return }
        Start-Sleep -Milliseconds 1000
    }
    throw "the guest never answered as $runAs"
}

try {
    Note "start: $(wsb start --id $id --config $config --raw 2>&1)"
    Wait-Exec System
    Note 'system ready'
    $webview = 'cmd /c for /d %d in ("C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1*") do if exist "%d\msedgewebview2.exe" (reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v pv /t REG_SZ /d "%~nxd" /f & reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\ClientState\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v EBWebView /t REG_SZ /d "%d" /f)'
    Note "webview2 registration: $(wsb exec --id $id -r System -c $webview --raw 2>&1 | Select-Object -Last 1)"
    Note "certificate: $(wsb exec --id $id -r System -c 'certutil -addstore TrustedPeople C:\spike\in\notebook.cer' --raw 2>&1 | Select-Object -Last 1)"
    $connect = Start-Process wsb -ArgumentList 'connect', '--id', $id, '--raw' -PassThru -WindowStyle Minimized
    Wait-Exec ExistingLogin
    Note 'user session ready'
    $guest = wsb exec --id $id -r ExistingLogin -c 'powershell -NoProfile -ExecutionPolicy Bypass -File C:\spike\in\guest.ps1' --raw 2>&1
    Note "guest: $($guest | Select-Object -Last 2)"
}
finally {
    Note "stop: $(wsb stop --id $id --raw 2>&1)"
    if ($connect -and -not $connect.HasExited) { $connect.Kill() }
}
