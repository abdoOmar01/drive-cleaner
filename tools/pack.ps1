# Builds everything a release contains into <Out>: installer, update packages and two zips.
# Used by the release workflow and by CI's installer test.
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Out, [string]$Packages = "$Out-packages", [switch]$InstallerOnly)
$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot/.."

# The installer's ID names the install folder, %LOCALAPPDATA%\<ID>, which is DELETED on uninstall. It must never be
# "DriveCleaner", which holds settings and logs. Installed copies also find updates by it, so don't change it.
$packId = 'DriveCleanerApp'
$project = 'src/Cleaner.App'
$work = "$Out-build"
New-Item -ItemType Directory -Force $Out, $Packages, $work | Out-Null

function Publish([string]$folder, [bool]$selfContained, [bool]$singleFile) {
    # Start clean: precompiled code from an earlier kind of build makes the next one crash at start.
    Remove-Item "$project/obj/Release/net10.0-windows/win-x64/R2R" -Recurse -Force -ErrorAction Ignore
    dotnet publish $project -c Release -r win-x64 "-p:SelfContained=$selfContained" "-p:PublishSingleFile=$singleFile" "-p:Version=$Version" -o $folder -nologo -v q | Out-Host
    if ($LASTEXITCODE) { throw "publish failed: $folder" }
    Copy-Item LICENSE, THIRD-PARTY-NOTICES.md $folder
    if (-not (Test-Path "$folder/DriveCleaner.exe")) { throw "$folder has no DriveCleaner.exe" }
}

if (-not $InstallerOnly) {
    foreach ($b in @{ Name = "DriveCleaner-$Version-win-x64"; Full = $true }, @{ Name = "DriveCleaner-$Version-win-x64-small"; Full = $false }) {
        Publish "$work/$($b.Name)" $b.Full $true
        Compress-Archive -Path "$work/$($b.Name)" -DestinationPath "$Out/$($b.Name).zip" -Force
    }
}

# Not a single file, so updates only carry the files that changed.
Publish "$work/installer" $true $false
vpk pack --packId $packId --packVersion $Version --packDir "$work/installer" --mainExe DriveCleaner.exe `
    --packTitle 'Drive Cleaner' --packAuthors abdoOmar01 --icon "$project/Assets/app.ico" --shortcuts StartMenuRoot --noPortable --outputDir $Packages | Out-Host
if ($LASTEXITCODE) { throw 'packing failed' }

Copy-Item "$Packages/$packId-win-Setup.exe" "$Out/DriveCleaner-$Version-Setup.exe" -Force
Copy-Item "$Packages/$packId-$Version-*.nupkg" $Out -Force
# List only this version's packages. The updater looks for each file in the release that lists it, so an older one
# listed here would break updating for anyone who skipped a version.
$index = Get-Content "$Packages/releases.win.json" -Raw | ConvertFrom-Json
$index.Assets = @($index.Assets | Where-Object Version -eq $Version)
if (-not ($index.Assets | Where-Object Type -eq 'Full')) { throw 'the update index has no full package' }
foreach ($a in $index.Assets) { if (-not (Test-Path "$Out/$($a.FileName)")) { throw "missing $($a.FileName)" } }
$index | ConvertTo-Json -Depth 5 -Compress | Set-Content "$Out/releases.win.json"
Get-ChildItem $Out | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } | Out-Host
