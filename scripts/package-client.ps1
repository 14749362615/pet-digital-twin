param([switch]$Build)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ($Build) { & (Join-Path $root 'apps/unity/scripts/editor.ps1') -Task build }
$player = Join-Path $root 'apps/unity/Builds/Windows'
if (!(Test-Path -LiteralPath (Join-Path $player 'PetHabitat.exe'))) { throw 'Build the Windows player with -Build first.' }
$out = Join-Path $root 'apps/web/downloads'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$target = Join-Path $out 'PetHabitat-Windows.zip'
$staging = Join-Path $out ([guid]::NewGuid().ToString() + '.zip')
try {
    Compress-Archive -Path (Join-Path $player '*') -DestinationPath $staging -CompressionLevel Optimal
    Move-Item -LiteralPath $staging -Destination $target -Force
} finally {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging }
}
Write-Output $target

