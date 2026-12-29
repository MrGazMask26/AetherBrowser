$ErrorActionPreference = 'Stop'
$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$publishDir = Join-Path $projectDir 'work\player-publish'
$packageDir = Join-Path $projectDir 'work\setup-package'
$zipPath = Join-Path $packageDir 'AetherPlayer.zip'
$setupOut = Join-Path $projectDir 'work\setup-publish'

Remove-Item -LiteralPath $publishDir, $packageDir, $setupOut -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $publishDir, $packageDir, $setupOut | Out-Null

dotnet publish (Join-Path $projectDir 'AetherPlayer.csproj') -c Release -r win-x64 --self-contained false -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'AetherPlayer yayımlama adımı başarısız oldu.' }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

dotnet publish (Join-Path $projectDir 'AetherPlayerSetup.csproj') -c Release -r win-x64 --self-contained false -p:AetherPlayerZip=$zipPath -o $setupOut
if ($LASTEXITCODE -ne 0) { throw 'Kurulum uygulaması yayımlama adımı başarısız oldu.' }
Write-Host "Kurulum çıktısı: $setupOut\AetherPlayerSetup.exe"
