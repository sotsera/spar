# Where the Notebook's data went (RESULTS.md, the data root): the files under the real %LOCALAPPDATA%\com.example.Notebook
# and under the package's redirected copy, and each app.log found, copied to C:\spar\out\<label>-*.log.
#   data.ps1 <label>
param([string]$Label)
$ErrorActionPreference = 'Continue'
$out = 'C:\spar\out'
$roots = @("$env:LOCALAPPDATA\com.example.Notebook")
$roots += @(Get-ChildItem "$env:LOCALAPPDATA\Packages" -Directory -Filter 'com.example.Notebook_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\com.example.Notebook' })

$found = foreach ($root in $roots) {
    $files = @()
    if (Test-Path $root) {
        $files = @(Get-ChildItem $root -Recurse -File -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch '\\(Default|EBWebView)\\.*\\(Cache|Code Cache|GPUCache|Service Worker)\\' } |
            Select-Object -First 400 |
            ForEach-Object { [pscustomobject]@{ path = $_.FullName.Substring($root.Length); bytes = $_.Length; written = $_.LastWriteTimeUtc.ToString('o') } })
    }
    [pscustomobject]@{ root = $root; exists = (Test-Path $root); fileCount = $files.Count; files = $files }
}

$found | ConvertTo-Json -Depth 5 | Out-File -Encoding utf8 (Join-Path $out "$Label.json")

$index = 0
foreach ($root in $roots) {
    Get-ChildItem $root -Recurse -File -Filter 'app*.log' -ErrorAction SilentlyContinue | ForEach-Object {
        $index++
        Copy-Item $_.FullName (Join-Path $out "$Label-$index-$($_.Name)")
        "$($_.FullName)" | Out-File -Append -Encoding utf8 (Join-Path $out "$Label-logs.txt")
    }
}
