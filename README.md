# Aether Browser `v2.36.6`

Modern, lightweight, privacy-first **Windows desktop browser** built natively with **.NET 9, WPF, Microsoft Edge WebView2 and SQLite** — shipped as a small ecosystem with two optional companion apps:

| App | Version | What it is |
|---|---|---|
| **Aether Browser** | `2.36.6` | The browser itself (always installed) |
| **Aether Folio** | `2.36.6` | Book / manga / comic reader (EPUB, PDF, CBZ, TXT) — optional |
| **Aether Pulse** | `1.3.15` | Media player for video, music, radio and podcasts (LibVLC) — optional |

---

## What's New in v2.36.6

- **Second-Pass Ecosystem Polish & Bug Audit (45 Verified Fixes):**
  - **Aether Browser (12 fixes):** instant address bar focus on New Tab (`Ctrl+T` / `+`), live video wallpaper no longer freezes when omnibox is focused, 3 remaining `ffmpeg`/`yt-dlp` pipe deadlocks resolved, JumpList `--settings`/`--new-tab`, 5 live settings toggles + `TabAccentLine`, Shift+Click workspace filtering, `import_style_profile` completeness, and Media Center `async void` guards.
  - **Aether Folio (16 fixes):** scrollable long EPUB TOC/highlight menus, standalone EPUB/PDF/TXT shelf visibility, DoublePage 100% completion, Focus Mode from Maximized, Paper/Sepia contrast & custom button hover templates, Panel Lens auto-dismiss, and cached cover shelf decoding.
  - **Aether Pulse 1.3.15 (17 fixes):** global Obsidian `ToolTip` & `Separator` styles, high-DPI/compact WindowShade & Music Stage layout fixes, live dual-subtitle style preview, async `Stop()` race guard, stream snapshot support, and `ThumbnailScrubService` cancellation hardening.

Full history: open the version badge in the browser toolbar, or `aether://whatsnew`.

---

## Key Features

### Aether Browser
- **Visual MRU `Ctrl+Tab` switcher** with live thumbnails, workspace toggle, inline close/mute and `1–9` quick jump.
- **16-language UI** with automatic Windows language detection and full RTL (Arabic).
- **Online AI Hub (`Ctrl+Shift+O`)** — ChatGPT, Gemini, Claude, DeepSeek, Perplexity, Grok and Copilot in a side panel.
- **Power Suite:** full-page screenshot & annotation, per-site custom CSS, clean-URL tracker stripper, video speed & A-B loop bar, per-tab volume, search keywords, mouse gestures, profiles, PWA installer.
- **Downloader:** multi-connection segmented downloads, HLS + `ffmpeg` muxing, `yt-dlp` fallback, scheduler, resume after crash.
- **Workspaces & snapshots, multi-account containers, web panels, encrypted profile sync folder.**
- **Privacy & low resource use:** built-in ad/tracker shields, anti-fingerprinting, cookie-banner dismisser, SponsorBlock, EcoQoS and automatic tab sleeping.
- **Diagnostics Center (`Ctrl+Alt+L` / `aether://logs`):** browser live log, `folio.log`, `pulse.log` and crash logs in one window.

### Aether Folio (optional)
- Cover shelf with favourites, filters (All / Favourites / Reading / Finished) and live search.
- Webtoon, paged and manga (RTL) modes, page-preview scrubber, lens zoom, embedded EPUB illustrations.
- Highlights in 4 colours, reading notes and Markdown export, in-page search (`Ctrl+F`), night dimmer, TTS.

### Aether Pulse (optional)
- Cinematic floating controls, fully customisable shortcuts (each one can be turned off), A-B loop, frame capture.
- Mini player, docked sidebar mode and 4-edge WindowShade strip mode.
- Playlist library with selectable saved playlists; folder / M3U / online playlist import.
- Open streams: direct files, HLS, DASH, Icecast/Shoutcast radio, RTSP/RTMP, podcast/RSS feeds and public `yt-dlp`-supported links.
- 10-band equaliser, colour controls, subtitle style studio, dual subtitles.

> Aether only plays content that is publicly accessible or that you are authorised to access. DRM, paywalls and access controls are not bypassed.

---

## Installation

1. Download **`AetherBrowser-v2.36.6-Setup.exe`** from the [Releases](https://github.com/MrGazMask26/AetherBrowser/releases) page.
2. Run it and tick the optional components you want (**Aether Folio**, **Aether Pulse**). Leaving both unticked installs only the browser.
3. Everything installs per-user into `%LocalAppData%` with Start Menu and Desktop shortcuts. Fresh installs start completely empty — no bookmarks, history or settings are bundled.

> **Requirements:** Windows 10 / 11 (64-bit) and the [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/9.0).

## Updates

You only need the Setup once. After that every app updates itself from GitHub Releases:

- **Browser & Folio** check the latest release in the background (ETag-cached, no traffic when nothing changed), download it, and apply it in place on restart. Your profile, tabs and settings are kept.
- **Aether Pulse** checks the `player-latest` release the same way, keeping volume, shortcuts, EQ and playlists.
- Each app has a version badge that opens its release & patch notes.

## Build from Source

```powershell
git clone https://github.com/MrGazMask26/AetherBrowser.git
cd AetherBrowser
dotnet build -c Release
dotnet run -c Release

# Aether Pulse
cd AetherPlayer
dotnet build -c Release -r win-x64
```

## License

Released under the [MIT License](LICENSE).
