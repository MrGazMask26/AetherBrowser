# Aether Browser

A native Windows desktop web browser built with **C# (.NET 9)**, **WPF**, and **Microsoft Edge WebView2** — designed with a dark, distraction-free aesthetic and built-in power tools for gamers, readers, and developers.

## Highlights

- **Aether IDM Engine** — Dynamic in-half multi-connection HTTP/1.1 segmented downloader with `.aetherdl` ETag-validated resume, browser cookie hand-off, native HLS (`.m3u8`) parallel segment downloader with AES-128 decryption, and lossless FFmpeg audio/video muxing into MP4.
- **Tab Groups & Multi-Account Containers** — Contiguous collapsible tab groups (horizontal & vertical) and isolated Chromium container profiles with per-container themes, cookie clearing, and full Chrome extension support.
- **Browser Modes & Auto Game Mode** — One-click switching between *Normal*, *Work / Office* (distraction blocker + minimal chrome), *Gaming / Entertainment* (Eco RAM/GPU mode), and custom modes, plus automatic background game detection.
- **Built-in Shields & Content Filtering** — EasyList / uBlock filter lists, Brave-style content filtering (`##+js(...)`), GDPR cookie banner auto-dismiss, privacy-preserving SHA-256 YouTube SponsorBlock, and HTTPS-only option.
- **Chrome / Edge Extensions Center** — Install unpacked folders, `.crx` / `.zip` packages, 1-click Chrome Web Store / Edge Add-ons installs, or import from local Chromium browsers.
- **Sidebar Web Panels** — Resizable persistent web panels with real site favicons, app launcher home screen, desktop/mobile User-Agent toggle, zoom, and per-panel `%0–%200` volume control.
- **Book Reader V2 & Media Center** — Built-in `.cbz` / `.epub` / `.txt` / `.pdf` reader, Split View, encrypted AES-256-GCM Password Vault, Wallpaper Studio, and optional local/cloud AI chat.

## Requirements

- Windows 10 / 11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- Microsoft Edge WebView2 Runtime (pre-installed on Windows 11)
- Optional (for video/HLS muxing): `ffmpeg` and `yt-dlp` on `PATH`

## Build & Run

```powershell
dotnet restore AetherV2.csproj
dotnet build AetherV2.csproj -c Release
dotnet run --project AetherV2.csproj -c Release
```

## License

MIT License — see [LICENSE](LICENSE) for details.
