# Aether Browser `v2.16.1`

Modern, lightweight, privacy-first **Windows desktop browser** built natively with **.NET 9, WPF, Microsoft Edge WebView2, and SQLite** — designed with a refined dark-fantasy aesthetic, built-in IDM-style multi-connection video downloader, Multi-Account Containers, Gamer Mode, and zero bloat.

---

## Key Features

### Performance & Architecture
- **Native WPF + WebView2 Engine:** Fast startup, low memory footprint, GPU-accelerated rendering, and automatic tab sleeping.
- **Persistent Window State:** Remembers exact window size, position, and maximized state across restarts with multi-monitor safety.
- **Zero-Split Lock-Free Shields:** Built-in EasyList / EasyPrivacy ad & tracker blocker, automatic GDPR cookie banner dismisser, and YouTube SponsorBlock (SHA-256 hash-prefix privacy API).

### IDM-Style Download & Media Center
- **True Multi-Connection Segmented Downloader:** Dynamic in-half work-stealing segments, `RandomAccess` disk writes, ETag-validated `.aetherdl` resume support, and automatic crash/restart recovery.
- **Live HLS / Stream Sniffer & Muxer:** Detects `.m3u8` / `.mp4` / separate audio+video streams on any site, decrypts AES-128 HLS, and losslessly muxes audio + video into a single MP4 via `ffmpeg -c copy`.
- **403 Bypass & `yt-dlp` Fallback:** Preserves real browser `User-Agent`, per-host cookies, and `Referer`, automatically retrying and falling back to `yt-dlp` when protected streams reject direct requests.
- **Speed Limiter:** Live bandwidth cap selector (`Unlimited / 2 / 5 / 10 MB/s`) directly inside the Download Drawer.

### Workspace, Tabs & Containers
- **Multi-Account Containers:** Isolated cookie/storage profiles with per-container themes (18 built-in themes), right-click *Open in Container*, and color-coded Omnibox indicator.
- **Tab Groups & Split View:** Contiguous auto-packing horizontal & vertical tab groups plus side-by-side Split View.
- **Quick Tab & Closed-Tab Search (`Ctrl+Shift+A`):** Instantly search and jump to any open tab or reopen recently closed tabs.
- **Reader Mode (`F9`):** Distraction-free typography view with clean article extraction for any web page.

### Web Panels & Browser Modes
- **Customizable Web Panels:** Side-panel launcher with WhatsApp, Discord, Spotify, YouTube, YouTube Music, and custom sites — featuring Desktop/Mobile toggle, `0%–200%` per-panel volume slider, live status indicators, and site favicons.
- **One-Click Browser Modes:** Switch instantly between **Normal**, **Work / Focus** (with site blocker), **Gaming / Entertainment** (auto-detects 45+ games), and **Custom** modes.
- **Epic Games Weekly Free Games Widget** & curated philosophical quotes on the New Tab page.

### Backup, Extensions & Updates
- **Chrome Extension Support:** Load unpacked/CRX extensions with a modern Extensions Center.
- **1-Click Profile Backup & Restore (`.aetherbackup`):** Export and restore all settings, bookmarks, containers, and modes in one file.
- **GitHub Releases Auto-Updater:** Built-in update checker supporting one-click installer downloads from GitHub Releases.

---

## Installation

### Option 1: Ready-to-Use Installer (Recommended)
1. Download **`AetherBrowser-v2.16.1-Setup.exe`** from the [Releases](../../releases) page.
2. Run the installer — it installs Aether Browser cleanly into `%LocalAppData%\AetherBrowser` and creates Start Menu & Desktop shortcuts.

> **Requirements:** Windows 10 / 11 (64-bit) and [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/9.0) (the installer checks automatically).

### Option 2: Build from Source
```powershell
git clone https://github.com/<your-username>/AetherBrowser.git
cd AetherBrowser
dotnet build -c Release
dotnet run -c Release
```

---

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+T` / `Ctrl+W` | New tab / Close tab |
| `Ctrl+Shift+T` | Reopen last closed tab |
| `Ctrl+Shift+A` | Search open & recently closed tabs |
| `Ctrl+K` / `Ctrl+L` | Focus address bar / Command Palette |
| `F9` | Toggle Reader Mode |
| `Ctrl+J` | Open Download & Media Center |
| `Ctrl+,` | Open Settings (`aether://settings`) |

---

## License

Released under the [MIT License](LICENSE).
