# Aether Browser `v2.30.2`

Modern, lightweight, privacy-first **Windows desktop browser** built natively with **.NET 9, WPF, Microsoft Edge WebView2, and SQLite** — featuring a Visual MRU `Ctrl+Tab` HUD, 16-Language UI with RTL support, Brave-style matte Settings Studio, Online AI Hub, IDM-style multi-connection video downloader, Multi-Account Containers, Workspaces, Power Suite, and low GPU/RAM footprint.

---

## Key Features

- **Visual MRU `Ctrl+Tab` Tab Switcher HUD (v2.29.x):** Floating translucent HUD over WebView2 with live thumbnail & background `<video>` frame previews, MRU / Tab-Strip ordering, Current vs. All Workspaces toggle (`A`), inline close (`W`/`Del`), inline mute (`M`), `1–9` quick jump, mouse wheel & click support, multi-monitor DPI centering, and instant `Ctrl`-release commit.
- **Full 16-Language UI + Auto Windows Detection & RTL:** Instant live switching across Turkish, English, German, Spanish, French, Russian, Portuguese, Italian, Chinese (Simplified), Japanese, Korean, Arabic (full RTL), Hindi, Dutch, Polish, and Ukrainian across chrome, menus, Settings, New Tab, Selection Mini-Toolbar, and 3D What's New slides.
- **Online AI Hub (`Ctrl+Shift+O`):** API-free side panel for ChatGPT, Gemini, Claude, DeepSeek, Perplexity, Grok, and Copilot sharing your WebView2 session, with 1-click Active Page Context Bridge and optional API Chat mode.
- **Power Suite:** Full-Page Screenshot & Annotation Studio (`Ctrl+Shift+S`), Site Custom CSS / Arc Boosts (`Ctrl+Alt+B`), Clean URL Tracker Stripper (`Ctrl+Shift+C`), Universal Video Speed & A-B Loop Bar (`Ctrl+Shift+G`), Per-Tab Volume (`25%–300%`) & Mute Others, Search Keywords (`yt`, `gh`, `w`, `tr`), Mouse Gestures, Multi-Profile Switcher, and PWA Desktop App Installer.
- **IDM-Style Video & File Downloader:** Dynamic multi-connection segmented downloads, AES-128 HLS + lossless `ffmpeg` audio/video muxing, WebView2 session fetch bridge + `yt-dlp` fallback, audio-only extraction, live speed limiter, and `.aetherdl` crash/restart resume.
- **Privacy, Shields & Low GPU/RAM Architecture:** Lock-free uBlock Origin / EasyList / EasyPrivacy shields, Anti-Fingerprinting (Farbling), GDPR cookie dismisser, YouTube SponsorBlock, Windows 11 EcoQoS background efficiency, and automatic Workspace/Container sleep.
- **Workspaces, Containers, Web Panels & Auto-Updater:** Workspaces with persistent tab history, Multi-Account Containers, Web Panels with media timestamp resume, Brave-style matte Settings Studio (`Ctrl+,`), full Windows Taskbar integration, and built-in **GitHub Releases Auto-Updater** (`MrGazMask26/AetherBrowser`).

---

## Installation

1. Download **`AetherBrowser-v2.30.2-Setup.exe`** from the [Releases](https://github.com/MrGazMask26/AetherBrowser/releases) page.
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
