param(
    [Parameter(Mandatory = $true)][string]$AppDir,
    [Parameter(Mandatory = $true)][string]$TempDir,
    [string]$Folio = 'false',
    [string]$Pulse = 'false',
    [string]$YtDlp = 'false',
    [string]$Ffmpeg = 'false',
    [string]$DotNet9 = 'false',
    [string]$CleanReset = 'false',
    [string]$DesktopIcon = 'false'
)

$ErrorActionPreference = 'Continue'
$localApp = $env:LOCALAPPDATA
$v2Dir    = Join-Path $localApp 'AetherV2'
$toolsDir = Join-Path $v2Dir 'tools'
$profDir  = Join-Path $v2Dir 'profile_data'
$pulseDir = Join-Path $localApp 'AetherPlayer'
$logFile  = Join-Path $v2Dir 'setup_install.log'

New-Item -ItemType Directory -Force -Path $v2Dir | Out-Null
function Log([string]$m) {
    $line = "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $m"
    try { Add-Content -Path $logFile -Value $line -Encoding UTF8 } catch {}
}

Log "=== Aether Setup Component Installer Started ==="
Log "Params: AppDir=$AppDir Folio=$Folio Pulse=$Pulse YtDlp=$YtDlp Ffmpeg=$Ffmpeg DotNet9=$DotNet9 CleanReset=$CleanReset DesktopIcon=$DesktopIcon"

# 1. Write components.json accurately
try {
    $fBool = if ($Folio -eq 'true') { 'true' } else { 'false' }
    $pBool = if ($Pulse -eq 'true') { 'true' } else { 'false' }
    $cfgPath = Join-Path $AppDir 'components.json'
    Set-Content -Path $cfgPath -Value "{`r`n  `"bookReader`": $fBool,`r`n  `"mediaPlayer`": $pBool`r`n}" -Encoding UTF8
    Log "Wrote components.json (bookReader=$fBool, mediaPlayer=$pBool)"
} catch { Log "ERROR components.json: $($_.Exception.Message)" }

# 2. Optional clean factory reset
if ($CleanReset -eq 'true') {
    foreach ($fn in @('settings.json', 'newtab.html', 'settings.html', 'session.json')) {
        $fp = Join-Path $profDir $fn
        if (Test-Path $fp) {
            try { Remove-Item -LiteralPath $fp -Force; Log "Reset deleted: $fn" } catch {}
        }
    }
}

# 3. Install .NET 9 Desktop Runtime if downloaded
if ($DotNet9 -eq 'true') {
    $netExe = Join-Path $TempDir 'dotnet9-desktop.exe'
    if (Test-Path $netExe) {
        try {
            Log "Installing .NET 9 Desktop Runtime from $netExe ..."
            $p = Start-Process -FilePath $netExe -ArgumentList '/install', '/quiet', '/norestart' -Wait -PassThru
            Log ".NET 9 installer exited with code $($p.ExitCode)"
        } catch { Log "ERROR .NET 9 install: $($_.Exception.Message)" }
    } else {
        Log ".NET 9 installer not in temp (already installed or skipped)."
    }
}

# 4. Install Aether Pulse from downloaded zip
if ($Pulse -eq 'true') {
    $pulseZip = Join-Path $TempDir 'AetherPlayer.zip'
    if ((Test-Path $pulseZip) -and ((Get-Item $pulseZip).Length -gt 1000000)) {
        try {
            Log "Extracting Aether Pulse ($((Get-Item $pulseZip).Length) bytes) -> $pulseDir"
            Get-Process AetherPlayer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 400
            New-Item -ItemType Directory -Force -Path $pulseDir | Out-Null
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $za = [System.IO.Compression.ZipFile]::OpenRead($pulseZip)
            try {
                foreach ($entry in $za.Entries) {
                    if ([string]::IsNullOrEmpty($entry.Name)) { continue }
                    $destPath = Join-Path $pulseDir $entry.FullName
                    $destDir = Split-Path -Parent $destPath
                    if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Force -Path $destDir | Out-Null }
                    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destPath, $true)
                }
            } finally { $za.Dispose() }

            $pulseExe = Join-Path $pulseDir 'AetherPlayer.exe'
            $pulseIco = Join-Path $pulseDir 'Assets\app_icon.ico'
            if (Test-Path $pulseExe) {
                $ws = New-Object -ComObject WScript.Shell
                $startLnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Aether Browser\Aether Pulse.lnk'
                $shortcuts = @($startLnk)
                if ($DesktopIcon -eq 'true') {
                    $shortcuts += (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Aether Pulse.lnk')
                }
                foreach ($scPath in $shortcuts) {
                    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $scPath) | Out-Null
                    $lnk = $ws.CreateShortcut($scPath)
                    $lnk.TargetPath = $pulseExe
                    $lnk.WorkingDirectory = $pulseDir
                    $lnk.IconLocation = if (Test-Path $pulseIco) { $pulseIco } else { "$pulseExe,0" }
                    $lnk.Save()
                }
                # Register OpenWith file associations
                $exts = @('.mkv','.mp4','.webm','.avi','.mov','.ts','.m2ts','.flv','.mp3','.flac','.wav','.ogg','.opus','.m4a')
                New-Item -Path 'HKCU:\Software\Classes\Applications\AetherPlayer.exe\shell\open\command' -Force | Out-Null
                Set-ItemProperty -Path 'HKCU:\Software\Classes\Applications\AetherPlayer.exe\shell\open\command' -Name '(Default)' -Value "`"$pulseExe`" `"%1`""
                foreach ($ext in $exts) {
                    New-Item -Path "HKCU:\Software\Classes\$ext\OpenWithList\AetherPlayer.exe" -Force | Out-Null
                }
                Log "Aether Pulse installed successfully at $pulseExe"
            } else {
                Log "ERROR: AetherPlayer.exe missing after extraction!"
            }
        } catch { Log "ERROR Pulse extract: $($_.Exception.Message)" }
    } else {
        Log "ERROR: AetherPlayer.zip missing or too small in $TempDir"
    }
}

# 5. Install yt-dlp
if ($YtDlp -eq 'true') {
    $srcYt = Join-Path $TempDir 'yt-dlp.exe'
    if ((Test-Path $srcYt) -and ((Get-Item $srcYt).Length -gt 1000000)) {
        try {
            New-Item -ItemType Directory -Force -Path $toolsDir | Out-Null
            Copy-Item -LiteralPath $srcYt -Destination (Join-Path $toolsDir 'yt-dlp.exe') -Force
            Log "yt-dlp.exe installed to $toolsDir"
        } catch { Log "ERROR yt-dlp copy: $($_.Exception.Message)" }
    } else {
        Log "ERROR: yt-dlp.exe missing or invalid in $TempDir"
    }
}

# 6. Install FFmpeg & FFprobe
if ($Ffmpeg -eq 'true') {
    $ffZip = Join-Path $TempDir 'aether_ffmpeg.zip'
    if ((Test-Path $ffZip) -and ((Get-Item $ffZip).Length -gt 5000000)) {
        try {
            New-Item -ItemType Directory -Force -Path $toolsDir | Out-Null
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $za = [System.IO.Compression.ZipFile]::OpenRead($ffZip)
            try {
                foreach ($e in $za.Entries) {
                    if ($e.Name -ieq 'ffmpeg.exe' -or $e.Name -ieq 'ffprobe.exe') {
                        $dest = Join-Path $toolsDir $e.Name.ToLowerInvariant()
                        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dest, $true)
                        Log "Extracted $($e.Name) -> $dest"
                    }
                }
            } finally { $za.Dispose() }
        } catch { Log "ERROR FFmpeg extract: $($_.Exception.Message)" }
    } else {
        Log "ERROR: aether_ffmpeg.zip missing or invalid in $TempDir"
    }
}

Log "=== Aether Setup Component Installer Finished ==="
