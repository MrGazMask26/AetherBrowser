# Aether Browser `v2.16.4`

Modern, lightweight, privacy-first **Windows desktop browser** built natively with **.NET 9, WPF, Microsoft Edge WebView2, and SQLite** — designed with a refined dark-fantasy aesthetic, built-in IDM-style multi-connection video downloader, Multi-Account Containers, Workspaces, 6-Language UI, Gamer Mode, and low GPU/RAM footprint.

---

## Key Features

- **Low GPU & RAM Architecture (v2.16.4):** Windows 11 EcoQoS background efficiency mode, instant background tab & Web Panel low-memory/suspend trimming, 30 FPS capped New Tab animations that drop to 0% GPU when hidden, and balanced Chromium renderer/V8 limits.
- **Multi-Language UI (6 Languages + Auto Windows Detection):** Instant live switching between Turkish, English, German, Spanish, French, and Russian (no restart needed).
- **IDM-Style Video & File Downloader:** Dynamic multi-connection segmented downloads, AES-128 HLS + lossless `ffmpeg` audio/video muxing, 403 bypass with automatic `yt-dlp` fallback, live speed limiter (`Unlimited / 2 / 5 / 10 MB/s`), and `.aetherdl` crash/restart resume.
- **Privacy & Shields:** Lock-free EasyList/EasyPrivacy ad & tracker blocker, automatic GDPR cookie banner dismisser, YouTube SponsorBlock (SHA-256 hash-prefix privacy API), and per-site persistent permissions (Zoom, Volume, Dark Mode, Camera, Mic, Notifications).
- **Workspaces, Tabs & Containers:** Move tabs seamlessly across Workspaces without reloading, in-place Multi-Account Containers with per-container themes (18 built-in themes), workspace-isolated tab cycling (`Ctrl+Tab`, `Ctrl+1..9`), full closed-tab state restore (`Ctrl+Shift+T`), contiguous Tab Groups, Split View, Quick Tab Search (`Ctrl+Shift+A`), and 1-click Reader Mode (`F9`).
- **Web Panels & Browser Modes:** Side-panel launcher (WhatsApp, Discord, Spotify, YouTube, YT Music, custom sites) with Desktop/Mobile toggle and `0%–200%` volume mixer, plus Normal / Work / Gaming (auto-detects 45+ games) / Custom modes.
- **Backup, Migration & Automatic Updates:** 1-click Chrome/Edge/Brave Bookmarks Importer, `.aetherbackup` Profile Backup & Restore, Chrome Extension support, and built-in **GitHub Releases Auto-Updater** (`MrGazMask26/AetherBrowser`).

---

## Installation

1. Download **`AetherBrowser-v2.16.4-Setup.exe`** from the [Releases](https://github.com/MrGazMask26/AetherBrowser/releases) page.
2. Run the installer — installs cleanly into `%LocalAppData%\AetherBrowser` and creates Start Menu & Desktop shortcuts.

> **Requirements:** Windows 10 / 11 (64-bit) and [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/9.0).

## Build from Source
```powershell
git clone https://github.com/MrGazMask26/AetherBrowser.git
cd AetherBrowser
dotnet build -c Release
dotnet run -c Release
```

## License
Released under the [MIT License](LICENSE).
