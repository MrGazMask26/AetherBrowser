using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

/// <summary>
/// Aether v2.25.0 Power Suite Core:
/// - Clean URL Tracking Parameter Stripper (utm_*, fbclid, gclid, si, igsh, etc.)
/// - Anti-Fingerprinting ("Farbling") per-session noise injection
/// - Omnibox Search Keywords / Bangs (yt, gh, w, tr, r, g, ddg, maps + custom)
/// - Mouse Gestures (Right-click + drag HUD)
/// - Site-Specific Custom CSS ("Arc Boosts")
/// - Universal Video Speed, A-B Loop &amp; 200% Volume Booster overlay
/// - PWA / Desktop Web App Shortcut Installer
/// - Multi-Profile Manager (--profile=name)
/// </summary>
public static class PowerSuiteService
{
    private static readonly int SessionFarbleSeed = RandomNumberGenerator.GetInt32(1, 999999);

    private static readonly HashSet<string> TrackingParamExact = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "dclid", "gbraid", "wbraid", "msclkid", "yclid", "twclid", "ttclid",
        "igshid", "igsh", "si", "mc_cid", "mc_eid", "_hsenc", "_hsmi", "hsCtaTracking",
        "ref_src", "ref_url", "spm", "scm", "scid", "vero_id", "oly_enc_id", "oly_anon_id",
        "mkt_tok", "rb_clickid", "s_cid", "wickedid", "epik", "pp", "feature"
    };

    public static string CleanTrackingParams(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return rawUrl;
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)) return rawUrl;
        if (uri.Scheme is not ("http" or "https")) return rawUrl;
        if (string.IsNullOrEmpty(uri.Query) || uri.Query.Length <= 1) return rawUrl;

        var pairs = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(pairs.Length);
        bool removedAny = false;

        foreach (var pair in pairs)
        {
            int eq = pair.IndexOf('=');
            var key = eq >= 0 ? pair[..eq] : pair;
            bool isTracker = key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
                          || key.StartsWith("hsa_", StringComparison.OrdinalIgnoreCase)
                          || key.StartsWith("mtm_", StringComparison.OrdinalIgnoreCase)
                          || key.StartsWith("pk_", StringComparison.OrdinalIgnoreCase)
                          || TrackingParamExact.Contains(key);
            // Keep YouTube 'si' only if it's not a share tracker — actually YouTube 'si' IS a share tracker; keep 'v', 't', 'list', 'index'.
            if (isTracker) { removedAny = true; continue; }
            kept.Add(pair);
        }

        if (!removedAny) return rawUrl;
        var ub = new UriBuilder(uri)
        {
            Query = kept.Count > 0 ? string.Join("&", kept) : ""
        };
        var result = ub.Uri.AbsoluteUri;
        return result;
    }

    public static bool TryResolveSearchKeyword(string rawInput, out string resolvedUrl)
    {
        resolvedUrl = "";
        if (string.IsNullOrWhiteSpace(rawInput)) return false;
        var trimmed = rawInput.Trim();
        int sp = trimmed.IndexOf(' ');
        if (sp <= 0 || sp >= trimmed.Length - 1) return false;

        var kw = trimmed[..sp].Trim().TrimStart('!');
        var query = trimmed[(sp + 1)..].Trim();
        if (string.IsNullOrEmpty(kw) || string.IsNullOrEmpty(query)) return false;

        var map = App.Settings?.Data?.SearchKeywords;
        if (map == null || !map.TryGetValue(kw, out var tpl) || string.IsNullOrWhiteSpace(tpl))
            return false;

        resolvedUrl = tpl.Contains("%s")
            ? tpl.Replace("%s", Uri.EscapeDataString(query))
            : tpl + Uri.EscapeDataString(query);
        return true;
    }

    public static string BuildFarblingJs()
    {
        var seed = SessionFarbleSeed;
        return $$"""
            (function() {
                if (window.__aetherFarble) return;
                window.__aetherFarble = true;
                try {
                    const seed = {{seed}};
                    const noise = (i) => (((seed * 1664525 + i * 1013904223) >>> 0) % 3) - 1;
                    // 1. Canvas 2D getImageData & toDataURL deterministic session farbling
                    const origGetImageData = CanvasRenderingContext2D.prototype.getImageData;
                    CanvasRenderingContext2D.prototype.getImageData = function(x, y, w, h) {
                        const img = origGetImageData.apply(this, arguments);
                        try {
                            const d = img.data;
                            const step = Math.max(4, Math.floor(d.length / 64));
                            for (let i = 0; i < d.length; i += step) {
                                d[i] = Math.max(0, Math.min(255, d[i] + noise(i)));
                            }
                        } catch {}
                        return img;
                    };
                    const origToDataURL = HTMLCanvasElement.prototype.toDataURL;
                    HTMLCanvasElement.prototype.toDataURL = function() {
                        try {
                            const ctx = this.getContext('2d');
                            if (ctx && this.width > 0 && this.height > 0 && this.width <= 512 && this.height <= 512) {
                                const px = origGetImageData.call(ctx, 0, 0, 1, 1);
                                px.data[0] = Math.max(0, Math.min(255, px.data[0] + noise(7)));
                                ctx.putImageData(px, 0, 0);
                            }
                        } catch {}
                        return origToDataURL.apply(this, arguments);
                    };
                    // 2. AudioBuffer subtle farbling
                    if (window.AudioBuffer && AudioBuffer.prototype.getChannelData) {
                        const origChan = AudioBuffer.prototype.getChannelData;
                        AudioBuffer.prototype.getChannelData = function() {
                            const buf = origChan.apply(this, arguments);
                            try {
                                if (buf && buf.length > 0 && !buf.__af) {
                                    buf.__af = true;
                                    buf[0] = buf[0] + noise(13) * 1e-7;
                                }
                            } catch {}
                            return buf;
                        };
                    }
                } catch {}
            })();
            """;
    }

    public static string BuildMouseGesturesJs()
    {
        var d = App.Settings?.Data;
        static string LabelForAction(string? act) => (act ?? "") switch
        {
            "nav_back" => LocalizationService.T("gest.back"),
            "nav_forward" => LocalizationService.T("gest.forward"),
            "close_tab" => LocalizationService.T("gest.close"),
            "new_tab" => "+ " + LocalizationService.T("menu.new_tab"),
            "scroll_top" => LocalizationService.T("gest.top"),
            "scroll_bottom" => LocalizationService.T("gest.bottom"),
            "reload" => LocalizationService.T("gest.reload"),
            "split_view" => LocalizationService.T("lbl.splitview"),
            _ => ""
        };

        var lblL = JsonSerializer.Serialize(LabelForAction(d?.GestureLeft ?? "nav_back"));
        var lblR = JsonSerializer.Serialize(LabelForAction(d?.GestureRight ?? "nav_forward"));
        var lblU = JsonSerializer.Serialize(LabelForAction(d?.GestureUp ?? "scroll_top"));
        var lblD = JsonSerializer.Serialize(LabelForAction(d?.GestureDown ?? "new_tab"));
        var lblDR = JsonSerializer.Serialize(LocalizationService.T("gest.close"));
        var lblUD = JsonSerializer.Serialize(LocalizationService.T("gest.reload"));

        return $$"""
            (function() {
                window.__aetherGesturesEnabled = true;
                window.__aetherGestureLabels = {
                    L: {{lblL}},
                    R: {{lblR}},
                    U: {{lblU}},
                    D: {{lblD}},
                    DR: {{lblDR}},
                    UD: {{lblUD}}
                };
                if (window.__aetherGestures) return;
                window.__aetherGestures = true;
                const post = (obj) => { try { window.chrome.webview.postMessage(JSON.stringify(obj)); } catch {} };
                let down = false, sx = 0, sy = 0, lx = 0, ly = 0, seq = '', suppressMenu = false, hud = null;

                function showHud(text) {
                    if (!text) { hideHud(); return; }
                    if (!hud) {
                        hud = document.createElement('div');
                        hud.style.cssText = 'position:fixed;left:50%;top:50%;transform:translate(-50%,-50%);z-index:2147483647;background:rgba(15,18,28,0.92);color:#e2e8f0;border:1px solid rgba(56,189,248,0.55);border-radius:12px;padding:10px 18px;font:600 13px/1.2 "Segoe UI",sans-serif;box-shadow:0 12px 32px rgba(0,0,0,0.55);backdrop-filter:blur(10px);pointer-events:none;transition:opacity 120ms;';
                        (document.body || document.documentElement).appendChild(hud);
                    }
                    hud.textContent = text;
                    hud.style.opacity = '1';
                }
                function hideHud() { if (hud) hud.style.opacity = '0'; }
                function resetGesture() { down = false; seq = ''; hideHud(); }

                document.addEventListener('mousedown', e => {
                    if (!window.__aetherGesturesEnabled || e.button !== 2) return;
                    down = true; sx = lx = e.clientX; sy = ly = e.clientY; seq = ''; suppressMenu = false;
                }, true);

                document.addEventListener('mousemove', e => {
                    if (!down || !window.__aetherGesturesEnabled) return;
                    const dx = e.clientX - lx, dy = e.clientY - ly;
                    if (Math.hypot(dx, dy) < 28) return;
                    const dir = Math.abs(dx) > Math.abs(dy) ? (dx > 0 ? 'R' : 'L') : (dy > 0 ? 'D' : 'U');
                    if (seq.length === 0 || seq[seq.length - 1] !== dir) {
                        if (seq.length < 2) seq += dir;
                    }
                    lx = e.clientX; ly = e.clientY;
                    if (Math.hypot(e.clientX - sx, e.clientY - sy) > 36) {
                        const labels = window.__aetherGestureLabels || {};
                        if (labels[seq]) {
                            suppressMenu = true;
                            showHud(labels[seq]);
                        }
                    }
                }, true);

                document.addEventListener('mouseup', e => {
                    if (!down || e.button !== 2) return;
                    const firedSeq = seq;
                    const shouldFire = suppressMenu && window.__aetherGesturesEnabled;
                    resetGesture();
                    const labels = window.__aetherGestureLabels || {};
                    if (shouldFire && labels[firedSeq]) {
                        post({ type: 'mouse_gesture', gesture: firedSeq });
                    }
                }, true);

                window.addEventListener('blur', resetGesture);

                document.addEventListener('contextmenu', e => {
                    if (suppressMenu) { e.preventDefault(); e.stopPropagation(); suppressMenu = false; }
                }, true);
            })();
            """;
    }

    public static string BuildCustomCssInjectionJs(string css)
    {
        var encoded = JsonSerializer.Serialize(css ?? "");
        return $$"""
            (() => {
                let el = document.getElementById('aether-boost-css');
                const css = {{encoded}};
                if (!css) { if (el) el.remove(); return; }
                if (!el) {
                    el = document.createElement('style');
                    el.id = 'aether-boost-css';
                    (document.head || document.documentElement).appendChild(el);
                }
                el.textContent = css;
            })();
            """;
    }

    public static string BuildTabVolumeJs(int percent)
    {
        double gain = Math.Clamp(percent, 0, 200) / 100.0;
        var gStr = gain.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        return $$"""
            (() => {
                const g = {{gStr}};
                const list = document.querySelectorAll('video,audio');
                for (const m of list) {
                    if (g <= 1.0) {
                        m.volume = g;
                        if (m.__aetherGain) m.__aetherGain.gain.value = 1.0;
                    } else {
                        m.volume = 1.0;
                        try {
                            if (!m.__aetherCtx) {
                                const Ctx = window.AudioContext || window.webkitAudioContext;
                                const ctx = new Ctx();
                                const src = ctx.createMediaElementSource(m);
                                const gn = ctx.createGain();
                                src.connect(gn); gn.connect(ctx.destination);
                                m.__aetherCtx = ctx; m.__aetherGain = gn;
                            }
                            if (m.__aetherCtx.state === 'suspended') m.__aetherCtx.resume();
                            m.__aetherGain.gain.value = g;
                        } catch {}
                    }
                }
            })();
            """;
    }

    public static string BuildVideoControlOverlayJs()
    {
        var lblSpeed = JsonSerializer.Serialize(LocalizationService.T("vid.speed"));
        var lblLoop = JsonSerializer.Serialize(LocalizationService.T("vid.loop"));
        var lblPip = JsonSerializer.Serialize(LocalizationService.T("vid.pip"));
        var lblClose = JsonSerializer.Serialize(LocalizationService.T("btn.close"));
        return """
            (() => {
                const existing = document.getElementById('aether-vid-bar');
                if (existing) { existing.remove(); return; }
                const videos = [], seen = new WeakSet();
                function collect(root) {
                    if (!root || seen.has(root)) return;
                    seen.add(root);
                    try {
                        root.querySelectorAll('video').forEach(v => videos.push(v));
                        root.querySelectorAll('*').forEach(el => {
                            if (el.shadowRoot) collect(el.shadowRoot);
                            if (el.tagName === 'IFRAME') { try { collect(el.contentDocument); } catch (_) {} }
                        });
                    } catch (_) {}
                }
                collect(document);
                const visible = v => { const r=v.getBoundingClientRect(); return r.width > 80 && r.height > 45 && r.bottom > 0 && r.right > 0 && r.top < innerHeight && r.left < innerWidth; };
                videos.sort((a,b) => ((Number(!a.paused && !a.ended)*1e12)+(Number(visible(a))*1e9)+a.videoWidth*a.videoHeight) - ((Number(!b.paused && !b.ended)*1e12)+(Number(visible(b))*1e9)+b.videoWidth*b.videoHeight));
                const vid = videos.at(-1);
                if (!vid) { alert('Bu sayfada video bulunamadı.'); return; }
                let loopA = null, loopB = null;
                const bar = document.createElement('div');
                bar.id = 'aether-vid-bar';
                bar.style.cssText = 'position:fixed;bottom:18px;left:50%;transform:translateX(-50%);z-index:2147483647;display:flex;flex-wrap:wrap;justify-content:center;align-items:center;gap:6px;max-width:min(96vw,920px);padding:8px 10px;border-radius:12px;background:rgba(14,17,26,.96);color:#e2e8f0;border:1px solid rgba(56,189,248,.5);box-shadow:0 12px 32px rgba(0,0,0,.58);backdrop-filter:blur(12px);font:500 12px/1 "Segoe UI",sans-serif;';
                const mkBtn = (txt, fn, title=txt) => {
                    const b=document.createElement('button'); b.type='button'; b.textContent=txt; b.title=title; b.setAttribute('aria-label',title);
                    b.style.cssText='background:rgba(255,255,255,.08);color:#e2e8f0;border:1px solid rgba(255,255,255,.14);border-radius:7px;padding:6px 9px;cursor:pointer;font:600 11px/1 "Segoe UI",sans-serif;';
                    b.onclick=fn; return b;
                };
                const status=document.createElement('span'); status.style.cssText='min-width:74px;text-align:center;';
                const updatePlay=()=>{status.textContent=vid.paused?'Durduruldu':'Oynatılıyor'; play.textContent=vid.paused?'▸':'‖';};
                const play=mkBtn('‖',()=>{if(vid.paused)vid.play().catch(()=>status.textContent='Oynatma engellendi');else vid.pause();});
                bar.append(play,mkBtn('−10 sn',()=>vid.currentTime=Math.max(0,(vid.currentTime||0)-10)),mkBtn('+10 sn',()=>{if(Number.isFinite(vid.duration))vid.currentTime=Math.min(vid.duration,vid.currentTime+10);}),status);
                const seek=document.createElement('input'); seek.type='range'; seek.min='0'; seek.max='1000'; seek.value='0'; seek.title='Videoda ilerle'; seek.style.cssText='width:clamp(90px,16vw,190px);accent-color:#38bdf8;';
                seek.oninput=()=>{if(Number.isFinite(vid.duration)&&vid.duration>0)vid.currentTime=Number(seek.value)/1000*vid.duration;};
                bar.appendChild(seek);
                const vol=document.createElement('input'); vol.type='range'; vol.min='0'; vol.max='1'; vol.step='.05'; vol.value=String(vid.muted?0:vid.volume); vol.title='Ses düzeyi'; vol.style.cssText='width:74px;accent-color:#38bdf8;';
                vol.oninput=()=>{vid.volume=Number(vol.value);vid.muted=vid.volume===0;}; bar.appendChild(vol);
                const spdLbl=document.createElement('span'); spdLbl.textContent={{{{{lblSpeed}}}}}+': '+vid.playbackRate.toFixed(2)+'x'; bar.appendChild(spdLbl);
                for(const r of [.5,.75,1,1.25,1.5,2,3])bar.appendChild(mkBtn(r+'x',()=>{vid.playbackRate=r;spdLbl.textContent={{{{{lblSpeed}}}}}+': '+r.toFixed(2)+'x';}));
                const abBtn=mkBtn({{{{{lblLoop}}}}}+' A',()=>{if(loopA===null){loopA=vid.currentTime;loopB=null;abBtn.textContent={{{{{lblLoop}}}}}+' B';}else if(loopB===null){if(vid.currentTime<=loopA){status.textContent='B noktası A’dan sonra olmalı';return;}loopB=vid.currentTime;abBtn.textContent={{{{{lblLoop}}}}}+' ✓';}else{loopA=loopB=null;abBtn.textContent={{{{{lblLoop}}}}}+' A';}});
                bar.append(abBtn);
                bar.appendChild(mkBtn({{{{{lblPip}}}}},async()=>{try{if(!document.pictureInPictureEnabled||!vid.requestPictureInPicture)throw new Error('PiP bu video/tarayıcıda desteklenmiyor');if(document.pictureInPictureElement)await document.exitPictureInPicture();else await vid.requestPictureInPicture();status.textContent='PiP hazır';}catch(e){status.textContent=e?.message||'PiP açılamadı';}}));
                bar.appendChild(mkBtn('Tam ekran',async()=>{try{if(document.fullscreenElement)await document.exitFullscreen();else await vid.requestFullscreen();}catch(_){status.textContent='Tam ekran açılamadı';}}));
                bar.appendChild(mkBtn('×',()=>bar.remove(),'Kontrol çubuğunu kapat'));
                vid.addEventListener('play',updatePlay);vid.addEventListener('pause',updatePlay);
                vid.addEventListener('timeupdate',()=>{if(loopA!==null&&loopB!==null&&vid.currentTime>=loopB)vid.currentTime=loopA;if(!seek.matches(':active')&&Number.isFinite(vid.duration)&&vid.duration>0)seek.value=String(Math.round(vid.currentTime/vid.duration*1000));});
                vid.addEventListener('volumechange',()=>vol.value=String(vid.muted?0:vid.volume));
                updatePlay();document.documentElement.appendChild(bar);
            })();
            """.Replace("__LBL_SPEED__", lblSpeed).Replace("__LBL_LOOP__", lblLoop).Replace("__LBL_PIP__", lblPip).Replace("__LBL_CLOSE__", lblClose);
    }

    public static (bool Ok, string Message) InstallSiteAsDesktopApp(string url, string title)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                return (false, "Aether.exe bulunamadı.");
            var safeTitle = string.Concat((string.IsNullOrWhiteSpace(title) ? "Aether Web App" : title).Trim()
                .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            if (safeTitle.Length > 48) safeTitle = safeTitle[..48].Trim();
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var lnk = Path.Combine(desktop, $"{safeTitle}.lnk");

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return (false, "WScript.Shell başlatılamadı.");
            var shell = Activator.CreateInstance(shellType)!;
            var sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, [lnk])!;
            var scType = sc.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, [exe]);
            scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, [$"--app=\"{url}\" --app-title=\"{safeTitle}\""]);
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, [Path.GetDirectoryName(exe) ?? ""]);
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, [$"{safeTitle} (Aether Web App)"]);
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, [$"{exe},0"]);
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            Marshal.FinalReleaseComObject(sc);
            Marshal.FinalReleaseComObject(shell);
            return (true, lnk);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    // Multi-Profile Support (--profile=<name>)
    public static string ActiveProfileName { get; set; } = "Default";

    public static string GetProfilesRoot()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherV2", "profiles");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static List<string> ListProfiles()
    {
        var list = new List<string> { "Default" };
        try
        {
            foreach (var d in Directory.GetDirectories(GetProfilesRoot()))
            {
                var name = Path.GetFileName(d);
                if (!string.IsNullOrWhiteSpace(name) && !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                    list.Add(name);
            }
        }
        catch { }
        return list;
    }

    public static void LaunchProfile(string profileName)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;
        var clean = string.Concat((profileName ?? "Default").Trim().Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
        if (string.IsNullOrWhiteSpace(clean)) clean = "Default";
        if (!clean.Equals("Default", StringComparison.OrdinalIgnoreCase))
            Directory.CreateDirectory(Path.Combine(GetProfilesRoot(), clean));
        Process.Start(new ProcessStartInfo(exe, $"--profile=\"{clean}\"")
        {
            WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            UseShellExecute = true
        });
    }

    /// <summary>
    /// Google Maps Photo &amp; Street View Helper (100% Trusted Types CSP safe — zero innerHTML):
    /// - Clean 1-click Street View / Satellite / Map PNG capture (temporarily hides Maps UI chrome)
    /// - Automatic Original-HD (=s0) place/gallery photo extractor with 1-click &amp; batch download
    /// </summary>
    public static string BuildGoogleMapsHelperJs() => """
        (function() {
            if (window.__aetherMapsHelper) return;
            if (!/google\.[a-z.]+\/maps/i.test(location.href)) return;
            window.__aetherMapsHelper = true;

            function mount() {
                if (!document.body) { setTimeout(mount, 150); return; }
                if (document.getElementById('__aether_maps_bar')) return;

                const style = document.createElement('style');
                style.id = '__aether_maps_style';
                style.textContent = `
                    html.__aether_maps_clean #omnibox-container,
                    html.__aether_maps_clean #searchbox,
                    html.__aether_maps_clean [role="main"],
                    html.__aether_maps_clean [role="navigation"],
                    html.__aether_maps_clean .app-viewcard-strip,
                    html.__aether_maps_clean #minimap,
                    html.__aether_maps_clean #zoom,
                    html.__aether_maps_clean #titlecard,
                    html.__aether_maps_clean #image-header,
                    html.__aether_maps_clean .scene-footer-container,
                    html.__aether_maps_clean .widget-scene-footer,
                    html.__aether_maps_clean .app-horizontal-widget-holder,
                    html.__aether_maps_clean .app-vertical-widget-holder,
                    html.__aether_maps_clean #__aether_maps_bar,
                    html.__aether_maps_clean #__aether_maps_drawer {
                        opacity: 0 !important;
                        visibility: hidden !important;
                        pointer-events: none !important;
                    }
                    #__aether_maps_bar {
                        position: fixed;
                        bottom: 28px;
                        left: 50%;
                        transform: translateX(-50%);
                        z-index: 2147483640;
                        display: flex;
                        align-items: center;
                        gap: 6px;
                        padding: 6px 8px;
                        border-radius: 999px;
                        background: rgba(18, 19, 26, 0.94);
                        border: 1px solid rgba(255, 255, 255, 0.16);
                        box-shadow: 0 10px 30px rgba(0, 0, 0, 0.58);
                        backdrop-filter: blur(12px);
                        font-family: 'Segoe UI', system-ui, sans-serif;
                        color: #f1f5f9;
                        user-select: none;
                    }
                    #__aether_maps_bar button {
                        border: 1px solid rgba(255,255,255,0.14);
                        background: rgba(255,255,255,0.08);
                        color: #f1f5f9;
                        border-radius: 999px;
                        padding: 6px 12px;
                        font-size: 12px;
                        font-weight: 600;
                        cursor: pointer;
                        display: inline-flex;
                        align-items: center;
                        gap: 5px;
                        white-space: nowrap;
                    }
                    #__aether_maps_bar button:hover {
                        background: rgba(124, 92, 255, 0.40);
                        border-color: rgba(167, 139, 250, 0.7);
                    }
                    #__aether_maps_bar button.primary {
                        background: linear-gradient(135deg, #6366f1, #8b5cf6);
                        border-color: transparent;
                        color: #fff;
                    }
                    #__aether_maps_bar button.mini {
                        padding: 6px 9px;
                        opacity: 0.82;
                    }
                    #__aether_maps_drawer {
                        position: fixed;
                        bottom: 78px;
                        left: 50%;
                        transform: translateX(-50%);
                        z-index: 2147483641;
                        width: min(760px, calc(100vw - 48px));
                        max-height: 58vh;
                        display: none;
                        flex-direction: column;
                        background: rgba(18, 19, 26, 0.97);
                        border: 1px solid rgba(255, 255, 255, 0.16);
                        border-radius: 18px;
                        box-shadow: 0 20px 55px rgba(0, 0, 0, 0.72);
                        backdrop-filter: blur(16px);
                        color: #f1f5f9;
                        font-family: 'Segoe UI', system-ui, sans-serif;
                        overflow: hidden;
                    }
                    #__aether_maps_drawer.open { display: flex; }
                    .__am_hdr {
                        display: flex;
                        align-items: center;
                        justify-content: space-between;
                        padding: 11px 14px;
                        border-bottom: 1px solid rgba(255,255,255,0.09);
                        gap: 10px;
                    }
                    .__am_grid {
                        padding: 12px;
                        overflow-y: auto;
                        display: grid;
                        grid-template-columns: repeat(auto-fill, minmax(156px, 1fr));
                        gap: 10px;
                    }
                    .__am_card {
                        position: relative;
                        border-radius: 12px;
                        overflow: hidden;
                        background: #181a24;
                        border: 1px solid rgba(255,255,255,0.1);
                        display: flex;
                        flex-direction: column;
                    }
                    .__am_card img {
                        width: 100%;
                        height: 116px;
                        object-fit: cover;
                        display: block;
                        background: #11131a;
                    }
                    .__am_card .__am_dl {
                        border: none;
                        background: rgba(99, 102, 241, 0.24);
                        color: #e2e8f0;
                        padding: 7px 8px;
                        font-size: 11.5px;
                        font-weight: 600;
                        cursor: pointer;
                        width: 100%;
                    }
                    .__am_card .__am_dl:hover {
                        background: #6366f1;
                        color: #fff;
                    }
                    .__am_badge {
                        position: absolute;
                        top: 6px;
                        left: 6px;
                        background: rgba(15, 23, 42, 0.85);
                        color: #a5b4fc;
                        font-size: 10px;
                        font-weight: 700;
                        padding: 2px 6px;
                        border-radius: 6px;
                    }
                `;
                (document.head || document.documentElement).appendChild(style);

                function el(tag, props, text) {
                    const node = document.createElement(tag);
                    if (props) {
                        for (const k in props) {
                            if (k === 'style') node.style.cssText = props[k];
                            else if (k === 'className') node.className = props[k];
                            else node.setAttribute(k, props[k]);
                        }
                    }
                    if (text !== undefined) node.textContent = text;
                    return node;
                }

                function upgradeToOriginalHd(rawUrl) {
                    if (!rawUrl || typeof rawUrl !== 'string') return '';
                    let u = rawUrl.trim().replace(/^["']|["']$/g, '');
                    if (u.startsWith('//')) u = 'https:' + u;
                    if (!/^https?:\/\/[^/]*(googleusercontent\.com|ggpht\.com)\//i.test(u)) return '';
                    if (/\/(a\/|a-\/|avatar|profile|maps\/vt|kh\?|cbk)/i.test(u)) return '';
                    if (u.includes('=s0')) return u;
                    if (/=[whscpk0-9\-_,]+$/i.test(u)) return u.replace(/=[whscpk0-9\-_,]+$/i, '=s0');
                    return u;
                }

                function collectHdPhotos() {
                    const seen = new Map();
                    const add = (raw) => {
                        const hd = upgradeToOriginalHd(raw);
                        if (!hd) return;
                        const key = hd.split('=')[0];
                        if (!seen.has(key)) seen.set(key, { thumb: raw.startsWith('//') ? 'https:' + raw : raw, hd });
                    };
                    document.querySelectorAll('img').forEach(img => {
                        const src = img.currentSrc || img.src || '';
                        if (src && (img.naturalWidth === 0 || img.naturalWidth >= 80)) add(src);
                    });
                    document.querySelectorAll('[style*="background-image"]').forEach(node => {
                        const bg = node.style.backgroundImage || '';
                        const m = bg.match(/url\(([^)]+)\)/i);
                        if (m && m[1]) add(m[1]);
                    });
                    return Array.from(seen.values());
                }

                function getPlaceName() {
                    const h1 = document.querySelector('h1');
                    const t = (h1 && h1.textContent ? h1.textContent.trim() : '') || document.title.replace(/\s*-\s*Google.*$/i, '').trim();
                    return t || 'GoogleMaps';
                }

                function sendMsg(obj) {
                    try { window.chrome.webview.postMessage(JSON.stringify(obj)); } catch {}
                }

                const bar = el('div', { id: '__aether_maps_bar' });
                const snapBtn = el('button', { className: 'primary', id: '__am_snap_btn', title: 'Harita / Street View arayüzünü gizleyip temiz PNG çeker ve panoya kopyalar' }, '◎ Temiz Çek');
                const editBtn = el('button', { id: '__am_edit_btn', title: 'Temiz fotoğraf çekip Aether Çizim Stüdyosu içinde açar' }, '✦ Düzenle');
                const galBtn = el('button', { id: '__am_gal_btn', title: 'Mekan fotoğraflarını orijinal tam çözünürlükte (=s0 HD) listeler ve indirir' }, '▭ HD Galeri');
                const hideBtn = el('button', { className: 'mini', id: '__am_hide_btn', title: 'Çubuğu küçült' }, '✕');
                bar.append(snapBtn, editBtn, galBtn, hideBtn);

                const drawer = el('div', { id: '__aether_maps_drawer' });
                const hdr = el('div', { className: '__am_hdr' });
                const titleEl = el('div', { id: '__am_title', style: 'font-size:13px;font-weight:700;' }, '▭ Google Maps Orijinal HD Görseller');
                const hdrBtns = el('div', { style: 'display:flex;gap:6px;' });
                const refreshBtn = el('button', { style: 'border:1px solid rgba(255,255,255,.15);background:rgba(255,255,255,.08);color:#fff;border-radius:8px;padding:5px 10px;font-size:11.5px;cursor:pointer;' }, '↻ Yenile');
                const dlAllBtn = el('button', { style: 'border:none;background:#6366f1;color:#fff;border-radius:8px;padding:5px 11px;font-size:11.5px;font-weight:600;cursor:pointer;' }, '↓ Tümünü İndir (HD)');
                const closeDrawerBtn = el('button', { style: 'border:1px solid rgba(255,255,255,.15);background:transparent;color:#cbd5e1;border-radius:8px;padding:5px 9px;font-size:11.5px;cursor:pointer;' }, '✕');
                hdrBtns.append(refreshBtn, dlAllBtn, closeDrawerBtn);
                hdr.append(titleEl, hdrBtns);

                const grid = el('div', { className: '__am_grid', id: '__am_grid' });
                drawer.append(hdr, grid);

                document.body.appendChild(bar);
                document.body.appendChild(drawer);

                let currentPhotos = [];
                function renderGallery() {
                    currentPhotos = collectHdPhotos();
                    titleEl.textContent = `▭ ${getPlaceName()} — ${currentPhotos.length} Orijinal HD Fotoğraf`;
                    dlAllBtn.textContent = `↓ Tümünü İndir (${currentPhotos.length})`;
                    dlAllBtn.style.display = currentPhotos.length > 0 ? '' : 'none';
                    while (grid.firstChild) grid.removeChild(grid.firstChild);

                    if (currentPhotos.length === 0) {
                        const empty = el('div', { style: 'grid-column:1/-1;padding:24px;text-align:center;color:#94a3b8;font-size:12.5px;' },
                            'Bu görünümde mekan fotoğrafı bulunamadı. Bir mekana veya fotoğraf galerisine tıklayıp Yenile butonuna basabilir ya da Temiz Çek ile harita/Street View görüntüsü alabilirsiniz.');
                        grid.appendChild(empty);
                        return;
                    }
                    currentPhotos.forEach((p, idx) => {
                        const card = el('div', { className: '__am_card' });
                        const badge = el('span', { className: '__am_badge' }, `HD #${idx + 1}`);
                        const img = el('img', { src: p.thumb, loading: 'lazy' });
                        const dlBtn = el('button', { className: '__am_dl' }, '↓ Orijinal HD İndir');
                        dlBtn.onclick = () => sendMsg({ type: 'maps_download_hd', place: getPlaceName(), urls: [p.hd] });
                        card.append(badge, img, dlBtn);
                        grid.appendChild(card);
                    });
                }

                window.__aetherMapsOpenGallery = () => {
                    renderGallery();
                    drawer.classList.add('open');
                };

                let collapsed = false;
                snapBtn.onclick = () => sendMsg({ type: 'maps_clean_snap', edit: false, place: getPlaceName() });
                editBtn.onclick = () => sendMsg({ type: 'maps_clean_snap', edit: true, place: getPlaceName() });
                galBtn.onclick = () => {
                    if (drawer.classList.contains('open')) drawer.classList.remove('open');
                    else window.__aetherMapsOpenGallery();
                };
                refreshBtn.onclick = renderGallery;
                closeDrawerBtn.onclick = () => drawer.classList.remove('open');
                dlAllBtn.onclick = () => {
                    if (currentPhotos.length > 0)
                        sendMsg({ type: 'maps_download_hd', place: getPlaceName(), urls: currentPhotos.map(x => x.hd) });
                };
                hideBtn.onclick = () => {
                    collapsed = !collapsed;
                    drawer.classList.remove('open');
                    snapBtn.style.display = collapsed ? 'none' : '';
                    editBtn.style.display = collapsed ? 'none' : '';
                    galBtn.style.display = collapsed ? 'none' : '';
                    hideBtn.textContent = collapsed ? '◎' : '✕';
                    hideBtn.title = collapsed ? 'Aether Maps Fotoğraf Çubuğunu Aç' : 'Çubuğu küçült';
                };
            }

            mount();
        })();
        """;
}
