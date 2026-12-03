param([string]$Editor = $env:TUANJIE_EDITOR)
$ErrorActionPreference = 'Stop'
if (!$Editor) { $Editor = 'D:\Tuanjie\Editor\Tuanjie.exe' }
$toolsDir = Join-Path (Split-Path -Parent (Resolve-Path -LiteralPath $Editor)) 'Data/MonoBleedingEdge'
$mono = Join-Path $toolsDir 'bin/mono.exe'
$compiler = Join-Path $toolsDir 'lib/mono/4.5/csc.exe'
$root = Split-Path -Parent $PSScriptRoot
$sources = @(Get-ChildItem (Join-Path $root 'apps/unity/Assets/AnimalDigitalTwin/Simulation') -Filter '*.cs' -File | ForEach-Object FullName)
$output = Join-Path ([IO.Path]::GetTempPath()) ("animal-routine-" + [guid]::NewGuid().ToString('N') + '.exe')
try {
    & $mono $compiler /nologo /optimize+ /langversion:latest "/out:$output" @sources (Join-Path $PSScriptRoot 'RoutineTests.cs')
    if ($LASTEXITCODE) { throw "Routine test compilation failed ($LASTEXITCODE)" }
    & $mono $output
    if ($LASTEXITCODE) { throw "Routine validation failed ($LASTEXITCODE)" }
} finally {
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
