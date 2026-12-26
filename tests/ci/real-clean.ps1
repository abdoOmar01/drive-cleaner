# Cleans EVERYTHING the app offers, for real, by pressing its buttons. Only for GitHub's throwaway machines.
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:DRIVECLEANER_REAL_CLEAN -ne 'yes') {
    throw 'This deletes real files, so it only runs on a GitHub-hosted machine.'
}
. "$PSScriptRoot/ui.ps1"
$temp = "$env:LOCALAPPDATA\Temp"; $data = "$env:LOCALAPPDATA\DriveCleaner"

function New-Junk([string]$path, [int]$days = 0, [int]$mb = 5) {
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [IO.File]::WriteAllBytes($path, (New-Object byte[] ($mb * 1MB)))
    if ($days) {
        $time = (Get-Date).AddDays(-$days)
        foreach ($item in (Get-Item $path), (Get-Item (Split-Path $path))) { $item.CreationTime = $time; $item.LastWriteTime = $time }
    }
    $path
}

Write-Host '== Closing the window in the middle of a clean'
$many = "$temp\dc-many"; New-Item -ItemType Directory -Force $many | Out-Null
$old = (Get-Date).AddDays(-3)
for ($i = 0; $i -lt 40000; $i++) { $f = "$many\$i.tmp"; [IO.File]::WriteAllText($f, 'x'); [IO.File]::SetCreationTime($f, $old); [IO.File]::SetLastWriteTime($f, $old) }
[IO.Directory]::SetCreationTime($many, $old); [IO.Directory]::SetLastWriteTime($many, $old)
Start-App $Exe
$null = Wait-Text 'Review the list' 180
Save-Window 'cleanup'
Invoke-Button ('Clean' + [char]0x2026)
Invoke-Button 'Delete'
$null = Wait-Text '^Cleaning.*so far' 60
[void]$App.CloseMainWindow()
Invoke-Button 'Stop and close'
Assert ($App.WaitForExit(60000)) 'the app closed'
$left = [IO.Directory]::GetFiles($many).Count
Assert ($left -gt 0 -and $left -lt 40000) "it stopped part way ($left of 40000 files left)"
$log = Get-ChildItem "$data\logs" -Filter clean-*.log | Sort-Object Name | Select-Object -Last 1
Assert ((Get-Content $log.FullName -Tail 1) -match "`tRESULT`t") 'its log is complete'

Write-Host '== Cleaning everything'
$gone = @(
    (New-Junk "$temp\dc-old\junk.bin" 3)
    (New-Junk "$env:LOCALAPPDATA\CrashDumps\dc.dmp")
    (New-Junk "$env:LOCALAPPDATA\npm-cache\_cacache\dc.bin")
    (New-Junk 'C:\Windows\Temp\dc-old\junk.bin' 3)
    (New-Junk 'C:\Windows\SoftwareDistribution\Download\dc\junk.bin')
    (New-Junk 'C:\dc-web\node_modules\dep\big.bin')
)
$oldLog = 'C:\Windows\Logs\CBS\dc-old.log'; New-Item -ItemType Directory -Force (Split-Path $oldLog) | Out-Null
Set-Content $oldLog 'x'; (Get-Item $oldLog).CreationTime = (Get-Date).AddDays(-10); (Get-Item $oldLog).LastWriteTime = (Get-Date).AddDays(-10)
$gone += $oldLog
$kept = @(
    (New-Junk "$temp\dc-fresh\new.bin")
    (New-Junk "$temp\dc-project\package.json" 3 1)
    (New-Junk 'C:\Windows\Temp\dc-fresh\new.bin')
    (New-Junk 'C:\dc-web\src\main.js' 60 1)
    (New-Junk 'C:\dc-web\package.json' 60 1)
    (New-Junk 'C:\dc-web\package-lock.json' 60 1)
    (New-Junk "$([Environment]::GetFolderPath('MyDocuments'))\dc-letter.docx" 400 1)
)
$services = 'wuauserv', 'bits'
$before = $services | ForEach-Object { (Get-Service $_).Status }

Start-App $Exe
$null = Wait-Text 'Review the list' 180
foreach ($box in Get-Kind CheckBox) {
    $toggle = $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($box.Current.IsEnabled -and $toggle.Current.ToggleState -eq 'Off') { $toggle.Toggle() }
}
Get-Kind CheckBox | ForEach-Object { Write-Host "  $(if ($_.Current.IsEnabled) { 'tick' } else { 'skip' })  $($_.Current.Name)" }
Invoke-Button ('Clean' + [char]0x2026)
Invoke-Button 'Delete'
Start-Sleep 2; Save-Window 'cleaning'
$heading = Wait-Text '^(Stopped\. )?Freed [\d.,]+ (GB|MB|KB|bytes)$' 2400 -Report
$null = Wait-Text '^(Finished|Stopped before)' 180
Save-Window 'results'
Assert (-not (Find-Named $heading).Current.IsOffscreen) 'the results are in view'
$shown = (Get-Texts) -join ' | '
Write-Host $heading; Write-Host $shown
Assert ($shown -notmatch 'Failed|unexpectedly|did not start|declined') 'no step failed'
foreach ($f in $gone) { Assert (-not (Test-Path $f)) "removed $f" }
foreach ($f in $kept) { Assert (Test-Path $f) "kept $f" }
for ($i = 0; $i -lt 2; $i++) {
    if ($before[$i] -eq 'Running') { Start-Sleep 5; Assert ((Get-Service $services[$i]).Status -ne 'Stopped') "$($services[$i]) is running again" }
}
$log = Get-ChildItem "$data\logs" -Filter clean-*.log | Sort-Object Name | Select-Object -Last 1
Select-String -LiteralPath $log.FullName -Pattern "`t(RESULT|REFUSED)`t" | ForEach-Object { Write-Host "  $($_.Line)" }
foreach ($id in 'wintemp', 'winlogs', 'winupdate', 'components') { Assert ([bool](Select-String -LiteralPath $log.FullName -Pattern "`tRESULT`t$id`t")) "$id ran as administrator" }

Write-Host '== A second start uses the same window'
$second = Start-Process $Exe -PassThru; $null = $second.Handle
Assert ($second.WaitForExit(20000) -and -not $App.HasExited) 'the second copy handed over and closed'
[void]$App.CloseMainWindow(); Assert ($App.WaitForExit(20000)) 'the app closed'

Write-Host '== High contrast'
$h = New-Object Native+HighContrast; $h.Size = [Runtime.InteropServices.Marshal]::SizeOf($h); $h.Flags = 1; $h.Scheme = 'High Contrast Black'
Write-Host "  switched on: $([Native]::SystemParametersInfo(0x43, $h.Size, [ref]$h, 3))"
Start-App $Exe
$null = Wait-Text 'Review the list' 180
Save-Window 'contrast-cleanup'
Select-Tab 'About'; Save-Window 'contrast-about'
[void]$App.CloseMainWindow(); [void]$App.WaitForExit(20000)

if ($Failures) { throw "$Failures checks failed" }
