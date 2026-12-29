$ErrorActionPreference = 'Stop'
$setupDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$browserDir = Split-Path -Parent $setupDir
$scratchDir = Split-Path -Parent $browserDir
$pulseDir = Join-Path $scratchDir 'aether_player'

$workDir = Join-Path $setupDir 'work'
$browserPub = Join-Path $workDir 'browser-publish'
$pulsePub = Join-Path $workDir 'pulse-publish'
$pkgDir = Join-Path $workDir 'packages'
$outDir = Join-Path $workDir 'dist'

$browserZip = Join-Path $pkgDir 'AetherApp.zip'
$pulseZip = Join-Path $pkgDir 'AetherPulse.zip'

Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $browserPub, $pulsePub, $pkgDir, $outDir | Out-Null

Write-Host '[1/4] Publishing Aether Browser (clean Release, zero personal data)...'
dotnet publish (Join-Path $browserDir 'AetherV2.csproj') -c Release -r win-x64 --self-contained false -o $browserPub
if ($LASTEXITCODE -ne 0) { throw 'Aether Browser publish failed.' }

# Guarantee zero personal data / profile leaks in the package
Get-ChildItem -Path $browserPub -Include 'settings.json','history.db','session.json','components.json' -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $browserPub '*') -DestinationPath $browserZip -CompressionLevel Optimal

Write-Host '[2/4] Publishing Aether Pulse (win-x64 Release + LibVLC)...'
dotnet publish (Join-Path $pulseDir 'AetherPlayer.csproj') -c Release -r win-x64 --self-contained false -o $pulsePub
if ($LASTEXITCODE -ne 0) { throw 'Aether Pulse publish failed.' }
Compress-Archive -Path (Join-Path $pulsePub '*') -DestinationPath $pulseZip -CompressionLevel Optimal

Write-Host '[3/4] Building unified self-contained Setup executable (runs even without .NET 9 installed)...'
dotnet publish (Join-Path $setupDir 'AetherSetup.csproj') -c Release -r win-x64 --self-contained true `
    -p:AetherAppZip=$browserZip `
    -p:AetherPulseZip=$pulseZip `
    -o $outDir
if ($LASTEXITCODE -ne 0) { throw 'Unified Setup publish failed.' }

$finalExe = Join-Path $outDir 'AetherBrowserSetup.exe'
Copy-Item -LiteralPath $browserZip -Destination (Join-Path $outDir 'AetherApp.zip') -Force
Copy-Item -LiteralPath $pulseZip -Destination (Join-Path $outDir 'AetherPulse.zip') -Force

$sizeMb = [Math]::Round((Get-Item $finalExe).Length / 1MB, 1)
$appMb = [Math]::Round((Get-Item (Join-Path $outDir 'AetherApp.zip')).Length / 1MB, 1)
$pulseMb = [Math]::Round((Get-Item (Join-Path $outDir 'AetherPulse.zip')).Length / 1MB, 1)
Write-Host "[4/4] Done! GitHub Release assets ready in $outDir :"
Write-Host "  - AetherBrowserSetup.exe ($sizeMb MB) [Full Unified Installer]"
Write-Host "  - AetherApp.zip ($appMb MB) [Browser In-Place Auto-Updater]"
Write-Host "  - AetherPulse.zip ($pulseMb MB) [Pulse Auto-Updater & Component Center]"
