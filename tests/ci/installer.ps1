# Installs, updates and uninstalls the app, and starts the zip builds. Only for GitHub's throwaway machines.
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'This installs and uninstalls the app, so it only runs on a GitHub-hosted machine.' }
. "$PSScriptRoot/ui.ps1"
$installed = "$env:LOCALAPPDATA\DriveCleanerApp"; $data = "$env:LOCALAPPDATA\DriveCleaner"
function Get-Installed { (Get-Item "$installed\current\DriveCleaner.exe").VersionInfo.ProductVersion -replace '\+.*' }

function Show-UpdaterLog {
    foreach ($f in "$installed\velopack.log", "$env:TEMP\velopack.log", "$env:LOCALAPPDATA\velopack\velopack.log", "$data\crash.log") {
        if (Test-Path $f) { Write-Host "-- $f"; Get-Content $f -Tail 45 | ForEach-Object { Write-Host "  $_" } }
    }
}
trap { Show-UpdaterLog; break }

Write-Host '== Install 0.9.9'
$setup = Start-Process "$Root\old\DriveCleaner-0.9.9-Setup.exe" -ArgumentList '--silent' -PassThru -Wait
Assert ($setup.ExitCode -eq 0) 'setup finished'
Get-Process DriveCleaner -ErrorAction Ignore | Stop-Process -Force; Start-Sleep 2
Assert ((Get-Installed) -eq '0.9.9') 'version 0.9.9 is installed'
Assert ([bool](Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Filter 'Drive Cleaner.lnk' -Recurse)) 'it is in the Start menu'
New-Item -ItemType Directory -Force "$data\logs" | Out-Null; Set-Content "$data\logs\clean-2020.log" 'mine'

Write-Host '== Update to the new version when closed'
$env:DRIVECLEANER_UPDATE_SOURCE = "$Root\packages"
Start-App "$installed\current\DriveCleaner.exe"
Select-Tab 'About'
Write-Host "  $(Wait-Text 'is ready' 180)"
Save-Window 'update-ready'
Assert ((Get-Installed) -eq '0.9.9') 'nothing changed while the app was open'
[void]$App.CloseMainWindow(); [void]$App.WaitForExit(60000)
for ($i = 0; $i -lt 60; $i++) { try { if ((Get-Installed) -ne '0.9.9') { break } } catch { }; Start-Sleep 1 }
# The version changes a moment before the updater is done.
$watch = [Diagnostics.Stopwatch]::StartNew()
while ((Get-CimInstance Win32_Process -Filter "Name like 'Update%' or Name like 'DriveCleaner%'" | Where-Object ExecutablePath -like "$installed*") -and $watch.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 500 }
Write-Host ("  the updater finished {0:N1} s later" -f $watch.Elapsed.TotalSeconds)
Show-UpdaterLog
Assert ((Get-Installed) -eq '1.0.0') "updated to 1.0.0 (now $(Get-Installed))"
Start-App "$installed\current\DriveCleaner.exe"
Select-Tab 'About'
Assert ([bool](Find-Named 'Version 1.0.0')) 'the updated app starts'
[void]$App.CloseMainWindow(); [void]$App.WaitForExit(60000)
Remove-Item Env:DRIVECLEANER_UPDATE_SOURCE

Write-Host '== Uninstall'
$p = Start-Process "$installed\Update.exe" -ArgumentList '--uninstall', '--silent' -PassThru -Wait
Start-Sleep 5
Assert (-not (Test-Path "$installed\current\DriveCleaner.exe")) 'the app is gone'
Assert (Test-Path "$data\logs\clean-2020.log") 'settings and logs are still there'

Write-Host '== Zip builds start'
foreach ($zip in Get-ChildItem "$Root\new\*.zip") {
    Expand-Archive $zip.FullName "$Root\unzipped" -Force
    $env:DRIVECLEANER_DATA_DIR = "$Root\data-$($zip.BaseName)"
    Start-App "$Root\unzipped\$($zip.BaseName)\DriveCleaner.exe"
    $null = Wait-Text 'Review the list' 180
    Assert $true "$($zip.Name) starts and scans"
    [void]$App.CloseMainWindow(); [void]$App.WaitForExit(20000)
}
if ($Failures) { throw "$Failures checks failed" }
