# Aether Browser `v2.16.5`

Modern, lightweight, privacy-first **Windows desktop browser** built natively with **.NET 9, WPF, Microsoft Edge WebView2, and SQLite** — designed with a refined dark-fantasy aesthetic, built-in IDM-style multi-connection video downloader, Multi-Account Containers, Workspaces, 6-Language UI, Gamer Mode, and low GPU/RAM footprint.

---

## Key Features

- **Low GPU & RAM Architecture & Workspace Sleep (v2.16.5):** Windows 11 EcoQoS background efficiency mode, 1-click & automatic Workspace/Container sleep (`Sleep Other Workspaces / Containers`), instant background tab & Web Panel low-memory trimming, and 30 FPS capped New Tab animations that drop to 0% GPU when hidden.
- **Full 6-Language UI + Auto Windows Detection:** Instant live switching between Turkish, English, German, Spanish, French, and Russian (including all Settings sub-bars, menus, and Workspaces — no restart needed).
- **IDM-Style Video & File Downloader:** Dynamic multi-connection segmented downloads, AES-128 HLS + lossless `ffmpeg` audio/video muxing, WebView2 session fetch bridge for Cloudflare/403 streams + automatic `yt-dlp` fallback, live speed limiter (`Unlimited / 2 / 5 / 10 MB/s`), and `.aetherdl` crash/restart resume.
- **Privacy & Shields:** Lock-free EasyList/EasyPrivacy/uBlock ad & tracker blocker with live sync status indicator, automatic GDPR cookie banner dismisser, YouTube SponsorBlock (Trusted Types safe, SHA-256 hash-prefix privacy API), and per-site persistent permissions.
- **Workspaces, Persistent Tab History & Containers:** Move tabs seamlessly across Workspaces without reloading, in-place Multi-Account Containers with per-container themes (18 built-in themes), persistent per-tab Back/Forward history (20 entries) & closed tabs (`Ctrl+Shift+T`, 25 entries) across restarts, workspace-isolated tab cycling (`Ctrl+Tab`, `Ctrl+1..9`), contiguous Tab Groups, Split View, Quick Tab Search (`Ctrl+Shift+A`), and 1-click Reader Mode (`F9`).
- **Web Panels with Media Resume & Browser Modes:** Side-panel launcher (WhatsApp, Discord, Spotify, YouTube, YT Music, custom sites) that automatically resumes your last page & playback timestamp (plus `⌂` Home button, Desktop/Mobile toggle, and `0%–200%` volume mixer), and Normal / Work / Gaming (auto-detects 45+ games) / Custom modes.
- **Backup, Migration & Automatic Updates:** 1-click Chrome/Edge/Brave Bookmarks Importer, `.aetherbackup` Profile Backup & Restore, Chrome Extension support, and built-in **GitHub Releases Auto-Updater** (`MrGazMask26/AetherBrowser`).

---

## Installation

1. Download **`AetherBrowser-v2.16.5-Setup.exe`** from the [Releases](https://github.com/MrGazMask26/AetherBrowser/releases) page.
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
