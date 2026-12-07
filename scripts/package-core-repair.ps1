param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$WinresPath,
    [Parameter(Mandatory)][string]$BridgeArtifactManifest,
    [string]$Version = '3.7.3.6'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path $output) { throw 'Use a new output directory.' }
New-Item -ItemType Directory $output | Out-Null
$revision = git -C $root rev-parse HEAD
if ($LASTEXITCODE) { throw 'Cannot resolve source revision.' }
$bridgeArtifact = Get-Content -LiteralPath $BridgeArtifactManifest -Raw | ConvertFrom-Json
if ($bridgeArtifact.version -ne $Version) { throw 'Verified bridge version mismatch.' }
foreach ($pin in $bridgeArtifact.productionPins.PSObject.Properties) {
    if ((Get-FileHash -LiteralPath (Join-Path $root $pin.Name)).Hash.ToLowerInvariant() -ne $pin.Value) {
        throw "Bridge source changed after verification: $($pin.Name)"
    }
}
if ((Get-FileHash -LiteralPath $bridgeArtifact.bridgeExecutable).Hash.ToLowerInvariant() -ne $bridgeArtifact.sha256) {
    throw 'Verified bridge executable changed.'
}
if ((Get-Item -LiteralPath $bridgeArtifact.bridgeExecutable).VersionInfo.FileVersion -ne $Version) {
    throw 'Verified bridge PE version mismatch.'
}
$upstreamUrl = 'https://github.com/TIANLI0/THRM/releases/download/v3.7.3/THRM-windows-portable.zip'
$upstreamHash = '1e8a7d1f25cc702260b4fed61abd83d0d68277f0c79bd6e7ba957fa067175c21'
$download = Join-Path $output 'upstream.zip'
Invoke-WebRequest $upstreamUrl -OutFile $download
if ((Get-FileHash $download -Algorithm SHA256).Hash -ne $upstreamHash) { throw 'Upstream digest mismatch.' }
$unpacked = Join-Path $output 'upstream'
Expand-Archive $download $unpacked
$gui = @(Get-ChildItem $unpacked -Recurse -Filter THRM.exe)
if ($gui.Count -ne 1) { throw 'Unexpected upstream portable layout.' }
$package = Join-Path $output "THRM-$Version-windows-x64"
New-Item -ItemType Directory $package | Out-Null
Copy-Item $gui[0].FullName $package
Copy-Item (Join-Path $gui[0].DirectoryName 'bridge') $package -Recurse
Copy-Item -LiteralPath $bridgeArtifact.bridgeExecutable -Destination (Join-Path $package 'bridge/THRM TempBridge.exe') -Force
& (Join-Path $PSScriptRoot 'build-core-repair.ps1') -OutputDirectory (Join-Path $output 'core') -WinresPath $WinresPath -Version $Version
Copy-Item (Join-Path $output 'core/THRM Core.exe') $package
Copy-Item (Join-Path $root 'LICENSE') $package
Copy-Item (Join-Path $root 'docs/GUI-REOPEN-REPAIR.md') (Join-Path $package 'REPAIR.md')
$files = @(Get-ChildItem $package -File -Recurse | ForEach-Object {
    @{path=[IO.Path]::GetRelativePath($package,$_.FullName); sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
})
@{version=$Version; coreSource=$revision; bridgeSource=$revision; bridgeSourceFingerprint=$bridgeArtifact.sourceFingerprint; bridgeSha256=$bridgeArtifact.sha256; upstreamSource='2131102526c8772211896ce23dd24a93065a37d3'; maintenanceCommits=@('efa8176e288b4cb876f17f495cab86b431baf29a','172568b0d3cfd62ba6ac1a3e112d10255b97b8dc','ac3acb7dc3ea039170d17b1211ca5e16e5f1b645','6637f14c5d5c9ca250ed1dfd1215d1f50a4a2afb','cf405d20ee43609b12e4150eca8fa3736c39b4dd','68e99d09b6861b106b188b8d97d040ae0c4a2799','7ae35fec1f1c9c2f514806ebc8adaa5889ce5436','d2355962c09e006fff7e073c18170db656705e66','da0c69e1e760e1f5d2ae5fe05782ecd7efef1fd9','b9787fdda8daf2a657d8086bef0ae31a67cdb22c','8fec66b813a8695e231f4f153b91a896ed49a8d8'); maintenanceAdaptation='Deterministic IPC shutdown plus NVIDIA D3 power-snapshot bridge repair; original GUI, bridge DLLs/config, wire protocol and permissions retained'; evaluatedUpstream='8fec66b813a8695e231f4f153b91a896ed49a8d8'; upstreamVersion='3.7.3'; upstreamUrl=$upstreamUrl; upstreamSha256=$upstreamHash; files=$files} |
    ConvertTo-Json -Depth 8 | Set-Content (Join-Path $package 'provenance.json') -Encoding utf8NoBOM
$archive = Join-Path $output "THRM-$Version-windows-x64.zip"
Compress-Archive -Path (Join-Path $package '*') -DestinationPath $archive -CompressionLevel Optimal
"$((Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($archive))" |
    Set-Content (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
Get-Item $archive
