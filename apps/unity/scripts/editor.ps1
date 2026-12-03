param(
    [ValidateSet('prepare','test','build','smoke','review')][string]$Task = 'test',
    [string]$Editor = $env:TUANJIE_EDITOR
)
$ErrorActionPreference = 'Stop'
if (!$Editor) { $Editor = 'D:\Tuanjie\Editor\Tuanjie.exe' }
if (!(Test-Path -LiteralPath $Editor -PathType Leaf)) { throw "Set TUANJIE_EDITOR to the editor executable." }
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$logDir = Join-Path $project 'Logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir ("habitat-" + $Task + ".log")
$method = @{prepare='HabitatBuild.Prepare';build='HabitatBuild.Windows';review='HabitatBuild.Review';test='HabitatTests.Run';smoke='HabitatSmoke.Run'}[$Task]
$arguments = @('-batchmode','-projectPath',('"' + $project + '"'),'-logFile',('"' + $log + '"'),'-executeMethod',('AnimalTwin.Editor.' + $method))
if ($Task -eq 'smoke' -and $env:TWIN_TEST_RENDER -eq '1') { $arguments += '-force-d3d11' }
else { $arguments += '-nographics' }
if ($Task -ne 'smoke') { $arguments += '-quit' }
$process = Start-Process -WindowStyle Hidden -FilePath $Editor -ArgumentList $arguments -Wait -PassThru
if ($process.ExitCode -ne 0) {
    Get-Content -LiteralPath $log -Tail 36
    throw "Editor $Task failed with exit code $($process.ExitCode). See $log"
}
Write-Output "Editor $Task passed. Log: $log"

