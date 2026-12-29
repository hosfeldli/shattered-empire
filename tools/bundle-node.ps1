<#
  Puts a Node.js runtime (node.exe + its LICENSE) into a folder, for the release ZIP's ServerHost\node
  (host your own server, Settings > Server; LocalServerHost prefers ServerHost\node\node.exe).

    powershell -ExecutionPolicy Bypass -File tools\bundle-node.ps1 -Dest <stage>\ServerHost\node

  The runtime is the official Node $NodeVersion win-x64 build (the LTS line the Cloud Run image runs, node:22). Its ZIP
  is downloaded once from nodejs.org into the cache (default D:\Tools\node-runtime, or $env:SE_NODE_CACHE) and checked
  against the SHA-256 pinned below, which is the one nodejs.org publishes in SHASUMS256.txt for that file. A cached ZIP
  is checked again on every use. To move to a newer 22.x, update $NodeVersion and $NodeZipSha256 together from
  https://nodejs.org/dist/v<version>/SHASUMS256.txt.

  If the download fails (offline) the script falls back to this PC's node.exe and says so with a WARNING line, unless
  -NoFallback. It prints one line "NODE <version> <source>" on success, for release.ps1.
#>
param(
    [Parameter(Mandatory = $true)][string]$Dest,
    [string]$Cache = $(if ($env:SE_NODE_CACHE) { $env:SE_NODE_CACHE } else { 'D:\Tools\node-runtime' }),
    [switch]$NoFallback
)
$ErrorActionPreference = 'Stop'
$NodeVersion = 'v22.24.0'
$NodeZipSha256 = '4263b6f719b291ceec663d4416100e745429f3981e76eb97d362409e635e3366'
$name = "node-$NodeVersion-win-x64"
$url = "https://nodejs.org/dist/$NodeVersion/$name.zip"

function Get-Sha256([string]$p) { (Get-FileHash -Algorithm SHA256 -LiteralPath $p).Hash.ToLowerInvariant() }

New-Item -ItemType Directory -Force $Cache | Out-Null
$zip = Join-Path $Cache "$name.zip"
$source = $null
try {
    if ((Test-Path $zip) -and (Get-Sha256 $zip) -ne $NodeZipSha256) { Write-Host "WARNING: cached $name.zip does not match its checksum; downloading it again"; Remove-Item -Force $zip }
    if (-not (Test-Path $zip)) {
        $tmp = "$zip.part"
        if (Test-Path $tmp) { Remove-Item -Force $tmp }
        Write-Host "downloading $url"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $prev = $ProgressPreference; $ProgressPreference = 'SilentlyContinue'
        try { Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $tmp } finally { $ProgressPreference = $prev }
        $got = Get-Sha256 $tmp
        if ($got -ne $NodeZipSha256) { Remove-Item -Force $tmp; throw "checksum mismatch for $name.zip ($got)" }
        Move-Item -Force $tmp $zip
    }
    $out = Join-Path $Cache $name
    if (-not (Test-Path (Join-Path $out 'node.exe'))) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        New-Item -ItemType Directory -Force $out | Out-Null
        $za = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            foreach ($f in 'node.exe', 'LICENSE') {
                $e = $za.GetEntry("$name/$f"); if (-not $e) { throw "$name.zip has no $f" }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $out $f), $true)
            }
        } finally { $za.Dispose() }
    }
    New-Item -ItemType Directory -Force $Dest | Out-Null
    Copy-Item -Force (Join-Path $out 'node.exe') (Join-Path $Dest 'node.exe')
    Copy-Item -Force (Join-Path $out 'LICENSE') (Join-Path $Dest 'LICENSE')
    $source = "nodejs.org $name.zip (sha256 verified)"
} catch {
    if ($NoFallback) { throw }
    Write-Host "WARNING: could not get the official Node $NodeVersion ($($_.Exception.Message)); bundling this PC's node.exe instead"
    $local = Get-Command node.exe -ErrorAction SilentlyContinue
    if (-not $local) { throw 'no Node runtime to bundle: the download failed and node.exe is not on PATH' }
    New-Item -ItemType Directory -Force $Dest | Out-Null
    Copy-Item -Force $local.Source (Join-Path $Dest 'node.exe')
    $lic = Join-Path (Split-Path $local.Source) 'LICENSE'
    if (Test-Path $lic) { Copy-Item -Force $lic (Join-Path $Dest 'LICENSE') }
    $source = "this PC ($($local.Source))"
}
$v = (& (Join-Path $Dest 'node.exe') -v)
Write-Host "NODE $v $source"
