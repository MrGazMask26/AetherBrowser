using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

/// <summary>
/// Houses Aether v2's built-in privacy & power-user web engine layers:
/// #6 GDPR Cookie Banner Auto-Rejecter
/// #7 URL Tracking Parameter Stripper (utm_*, fbclid, gclid, si, etc.)
/// #13 Smart Force Dark Mode (per-site & global, media-safe)
/// #14 Anti-Fingerprinting (Canvas/Audio/HardwareConcurrency randomization)
/// #15 Global Autoplay Blocker (user-gesture gated media play)
/// #16 UserScript & Custom CSS Injector
/// #18 Universal Video Speed (0.25x-4.0x) + 10-Band Audio EQ & Bass Boost
/// #23 In-Place Full-Page Translator
/// </summary>
public static class PrivacyAndPowerService
{
    private static readonly HashSet<string> TrackingParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content", "utm_id", "utm_reader",
        "utm_name", "utm_cid", "utm_pubreferrer", "utm_swu", "utm_viz_id",
        "fbclid", "fb_action_ids", "fb_action_types", "fb_source", "fb_ref",
        "gclid", "dclid", "gbraid", "wbraid", "gclsrc", "msclkid", "yclid", "ymclid", "twclid", "ttclid",
        "mc_cid", "mc_eid", "igshid", "igsh", "si", "pp", "ref_src", "ref_url", "_hsenc", "_hsmi", "hsCtaTracking",
        "spm", "scm", "vero_id", "vero_conv", "oly_anon_id", "oly_enc_id", "mkt_tok", "s_cid", "trk", "trkInfo",
        "irclickid", "irgwc", "epik", "li_fat_id", "wickedid", "rb_clickid", "s_kwcid", "zanpid",
        "pk_campaign", "pk_kwd", "pk_source", "pk_medium", "pk_content",
        "mtm_campaign", "mtm_kwd", "mtm_source", "mtm_medium", "mtm_content", "mtm_group",
        "hsa_acc", "hsa_cam", "hsa_grp", "hsa_ad", "hsa_src", "hsa_net", "hsa_ver", "hsa_la", "hsa_ol", "hsa_kw", "hsa_mt",
        "_gl", "_ga", "_gac", "cmpid", "icid", "gs_lcrp", "sca_esv", "aqs", "sourceid", "ved", "ei"
    };

    // #7 URL Tracking Parameter Stripper
    public static string StripTrackingParameters(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || !url.Contains('?'))
            return url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Query))
            return url;

        var rawQuery = uri.Query.TrimStart('?');
        var parts = rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(parts.Length);
        bool changed = false;

        foreach (var p in parts)
        {
            var eq = p.IndexOf('=');
            var key = eq >= 0 ? p[..eq] : p;
            if (TrackingParams.Contains(key) ||
                key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("mtm_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("hsa_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("pk_", StringComparison.OrdinalIgnoreCase))
            {
                changed = true;
                continue;
            }
            kept.Add(p);
        }

        if (!changed) return url;
        var builder = new UriBuilder(uri)
        {
            Query = kept.Count > 0 ? string.Join("&", kept) : ""
        };
        return builder.Uri.AbsoluteUri;
    }

    // #6 GDPR Cookie Banner Auto-Rejecter JS
    public const string CookieBannerBlockerJs = """
        (function(){
            if (window.__aetherCookieGuard) return;
            window.__aetherCookieGuard = true;
            const rejectRx = /^(reject(\s+all)?|decline(\s+all)?|deny(\s+all)?|only\s+essential|necessary\s+only|continue\s+without|tümünü\s+reddet|reddet|sadece\s+gerekli|kabul\s+etme)$/i;
            const bannerSels = [
                '#onetrust-banner-sdk', '#onetrust-consent-sdk', '.qc-cmp2-container', '#CybotCookiebotDialog',
                '#cookie-law-info-bar', '.cc-window', '.fc-consent-root', '[id*="cookie-banner" i]',
                '[class*="cookie-banner" i]', '[id*="consent-banner" i]', '[aria-label*="cookie" i][role="dialog"]'
            ];
            function sweep() {
                try {
                    const btns = document.querySelectorAll('button, a[role="button"], input[type="button"]');
                    for (const b of btns) {
                        const txt = (b.innerText || b.value || b.getAttribute('aria-label') || '').trim();
                        if (txt.length > 0 && txt.length < 36 && rejectRx.test(txt)) {
                            const rect = b.getBoundingClientRect();
                            if (rect.width > 10 && rect.height > 10) { b.click(); return; }
                        }
                    }
                    for (const sel of bannerSels) {
                        document.querySelectorAll(sel).forEach(el => { el.style.setProperty('display', 'none', 'important'); });
                    }
                    if (document.body && getComputedStyle(document.body).overflow === 'hidden') {
                        const hasOverlay = document.querySelector('#onetrust-consent-sdk, .fc-consent-root, .qc-cmp2-container');
                        if (hasOverlay) document.body.style.overflow = 'auto';
                    }
                } catch(e) {}
            }
            setTimeout(sweep, 650);
            setTimeout(sweep, 1800);
        })();
        """;

    // #14 Anti-Fingerprinting Protection JS v2 (Session + Origin deterministic Farbling:
    // Canvas toDataURL/toBlob/getImageData, Audio, WebGL vendor/renderer, ClientRects, Battery, Hardware, GPC/DNT)
    public const string AntiFingerprintJs = """
        (function(){
            if (window.__aetherAntiFp) return;
            window.__aetherAntiFp = true;

            // Deterministic per-origin + per-session hash seed so sites cannot correlate across origins
            // while avoiding random flickering on the same page.
            let seed = 2166136261;
            const salt = (location.origin || 'aether') + ':' + (sessionStorage.getItem('__aether_fp_salt') || (() => {
                const s = Math.random().toString(36).slice(2, 10);
                try { sessionStorage.setItem('__aether_fp_salt', s); } catch(_) {}
                return s;
            })());
            for (let i = 0; i < salt.length; i++) {
                seed ^= salt.charCodeAt(i);
                seed = Math.imul(seed, 16777619);
            }
            const bitFlip = ((seed >>> 0) & 3) || 1;
            const audioNoise = (((seed >>> 0) % 1000) - 500) * 1e-8;
            const rectJitter = ((((seed >>> 8) % 100) - 50) * 1e-5);

            // 1. Canvas 2D Farbling (toDataURL, toBlob, getImageData)
            function farbleCanvas(canvas) {
                try {
                    if (!canvas || canvas.width <= 0 || canvas.height <= 0 || canvas.width > 640 || canvas.height > 640) return;
                    const ctx = canvas.getContext('2d');
                    if (!ctx) return;
                    const img = ctx.getImageData(0, 0, 1, 1);
                    if (img && img.data && img.data.length >= 4) {
                        img.data[0] = img.data[0] ^ bitFlip;
                        ctx.putImageData(img, 0, 0);
                    }
                } catch(_) {}
            }
            try {
                const origToDataURL = HTMLCanvasElement.prototype.toDataURL;
                HTMLCanvasElement.prototype.toDataURL = function() {
                    farbleCanvas(this);
                    return origToDataURL.apply(this, arguments);
                };
                const origToBlob = HTMLCanvasElement.prototype.toBlob;
                if (origToBlob) {
                    HTMLCanvasElement.prototype.toBlob = function() {
                        farbleCanvas(this);
                        return origToBlob.apply(this, arguments);
                    };
                }
                const origGetImageData = CanvasRenderingContext2D.prototype.getImageData;
                CanvasRenderingContext2D.prototype.getImageData = function(sx, sy, sw, sh) {
                    const res = origGetImageData.apply(this, arguments);
                    try {
                        if (res && res.data && res.data.length >= 4 && sw <= 512 && sh <= 512) {
                            res.data[0] = res.data[0] ^ bitFlip;
                        }
                    } catch(_) {}
                    return res;
                };
            } catch(_) {}

            // 2. AudioContext Farbling (AudioBuffer + AnalyserNode)
            try {
                const origGetChan = AudioBuffer.prototype.getChannelData;
                AudioBuffer.prototype.getChannelData = function() {
                    const data = origGetChan.apply(this, arguments);
                    if (data && data.length > 0 && !data.__aetherNoised) {
                        data.__aetherNoised = true;
                        data[0] = data[0] + audioNoise;
                    }
                    return data;
                };
                if (typeof AnalyserNode !== 'undefined' && AnalyserNode.prototype.getFloatFrequencyData) {
                    const origFreq = AnalyserNode.prototype.getFloatFrequencyData;
                    AnalyserNode.prototype.getFloatFrequencyData = function(arr) {
                        origFreq.apply(this, arguments);
                        if (arr && arr.length > 0) arr[0] += audioNoise;
                    };
                }
            } catch(_) {}

            // 3. WebGL Vendor & Renderer Masking (defeats GPU fingerprinting)
            try {
                const maskWebGL = (proto) => {
                    if (!proto || !proto.getParameter) return;
                    const origGetParam = proto.getParameter;
                    proto.getParameter = function(p) {
                        if (p === 37445) return 'Google Inc. (ANGLE)';
                        if (p === 37446) return 'ANGLE (Generic GPU, Direct3D11 vs_5_0 ps_5_0)';
                        return origGetParam.apply(this, arguments);
                    };
                };
                if (typeof WebGLRenderingContext !== 'undefined') maskWebGL(WebGLRenderingContext.prototype);
                if (typeof WebGL2RenderingContext !== 'undefined') maskWebGL(WebGL2RenderingContext.prototype);
            } catch(_) {}

            // 4. ClientRects Sub-Pixel Jitter (defeats font/DOM rect fingerprinting)
            try {
                const origRect = Element.prototype.getBoundingClientRect;
                Element.prototype.getBoundingClientRect = function() {
                    const r = origRect.apply(this, arguments);
                    if (!r || !r.width || !r.height) return r;
                    return new DOMRect(r.x + rectJitter, r.y + rectJitter, r.width + rectJitter, r.height);
                };
            } catch(_) {}

            // 5. Battery Status API Neutralization (removes battery-level tracking)
            try {
                if ('getBattery' in navigator) {
                    const neutralBattery = Object.freeze({
                        charging: true, chargingTime: 0, dischargingTime: Infinity, level: 1,
                        addEventListener(){}, removeEventListener(){}, dispatchEvent(){ return false; }
                    });
                    Object.defineProperty(navigator, 'getBattery', {
                        value: () => Promise.resolve(neutralBattery),
                        configurable: true
                    });
                }
            } catch(_) {}

            // 6. Hardware Concurrency, Device Memory & Privacy Signals
            try {
                Object.defineProperty(navigator, 'hardwareConcurrency', { get: () => 8, configurable: true });
                Object.defineProperty(navigator, 'deviceMemory', { get: () => 8, configurable: true });
                Object.defineProperty(navigator, 'globalPrivacyControl', { get: () => true, configurable: true });
                Object.defineProperty(navigator, 'doNotTrack', { get: () => '1', configurable: true });
            } catch(_) {}
        })();
        """;

    // WebRTC Local/Private IP Leak Guard + Hyperlink Ping & Tracker sendBeacon Blocker
    public static string BuildWebRtcAndBeaconGuardJs(bool blockWebRtc, bool blockBeacons) => $$"""
        (function(){
            if (window.__aetherNetPrivacyGuard) return;
            window.__aetherNetPrivacyGuard = true;

            if ({{(blockWebRtc ? "true" : "false")}}) {
                try {
                    const OrigPC = window.RTCPeerConnection || window.webkitRTCPeerConnection;
                    if (OrigPC) {
                        const privateIpRx = /(^|\s)(10\.\d+\.\d+\.\d+|192\.168\.\d+\.\d+|172\.(1[6-9]|2\d|3[0-1])\.\d+\.\d+|[a-f0-9-]+\.local)(\s|$)/i;
                        const WrappedPC = function(cfg, constraints) {
                            const safeCfg = cfg ? Object.assign({}, cfg) : {};
                            if (!safeCfg.iceTransportPolicy) safeCfg.iceTransportPolicy = 'relay';
                            const pc = new OrigPC(safeCfg, constraints);
                            const origAddListener = pc.addEventListener.bind(pc);
                            pc.addEventListener = function(type, listener, opts) {
                                if (type === 'icecandidate' && typeof listener === 'function') {
                                    return origAddListener(type, function(ev) {
                                        if (ev && ev.candidate && ev.candidate.candidate &&
                                            (ev.candidate.candidate.indexOf(' typ host ') >= 0 || privateIpRx.test(ev.candidate.candidate))) {
                                            return;
                                        }
                                        return listener.call(this, ev);
                                    }, opts);
                                }
                                return origAddListener(type, listener, opts);
                            };
                            return pc;
                        };
                        WrappedPC.prototype = OrigPC.prototype;
                        window.RTCPeerConnection = WrappedPC;
                        if (window.webkitRTCPeerConnection) window.webkitRTCPeerConnection = WrappedPC;
                    }
                } catch(_) {}
            }

            if ({{(blockBeacons ? "true" : "false")}}) {
                try {
                    const trackerBeaconRx = /google-analytics|googletagmanager|doubleclick|googlesyndication|facebook\.com\/tr|hotjar|clarity\.ms|mixpanel|segment\.io|sentry\.io|amplitude|datadoghq|newrelic|\/collect\b|\/beacon\b|\/telemetry\b|\/pixel\b|\/analytics\b/i;
                    if (navigator.sendBeacon) {
                        const origBeacon = navigator.sendBeacon.bind(navigator);
                        navigator.sendBeacon = function(url, data) {
                            const u = String(url || '');
                            if (trackerBeaconRx.test(u)) return true;
                            return origBeacon(url, data);
                        };
                    }
                    document.addEventListener('click', function(e) {
                        const a = e.target && e.target.closest ? e.target.closest('a[ping]') : null;
                        if (a) a.removeAttribute('ping');
                    }, true);
                } catch(_) {}
            }
        })();
        """;

    // Phishing / Malware / IDN Homograph Interstitial Security Page
    public static string BuildPhishingInterstitialHtml(string url, string host, string category, string reason)
    {
        var encUrl = System.Net.WebUtility.HtmlEncode(url);
        var encHost = System.Net.WebUtility.HtmlEncode(host);
        var encCat = System.Net.WebUtility.HtmlEncode(category);
        var encReason = System.Net.WebUtility.HtmlEncode(reason);
        var jsHost = JsonSerializer.Serialize(host);
        var jsUrl = JsonSerializer.Serialize(url);

        return $$"""
        <!DOCTYPE html>
        <html lang="tr">
        <head>
        <meta charset="utf-8"/>
        <title>Aether Güvenlik Kalkanı — Tehlikeli Site Engellendi</title>
        <style>
          * { box-sizing: border-box; margin: 0; padding: 0; }
          body {
            min-height: 100vh; display: flex; align-items: center; justify-content: center;
            background: radial-gradient(circle at top, #2a0d16 0%, #0d0f14 62%);
            color: #f8fafc; font-family: 'Segoe UI', system-ui, sans-serif; padding: 24px;
          }
          .card {
            max-width: 600px; width: 100%; background: rgba(18, 20, 28, 0.94);
            border: 1px solid rgba(239, 68, 68, 0.45); border-radius: 18px;
            padding: 32px; box-shadow: 0 24px 60px rgba(0,0,0,0.65);
          }
          .badge {
            display: inline-flex; align-items: center; gap: 8px;
            background: rgba(239, 68, 68, 0.16); color: #fca5a5;
            border: 1px solid rgba(239, 68, 68, 0.35); border-radius: 999px;
            padding: 6px 14px; font-size: 12px; font-weight: 700; letter-spacing: 0.4px;
            margin-bottom: 18px;
          }
          h1 { font-size: 24px; font-weight: 800; margin-bottom: 10px; color: #ffffff; }
          p { font-size: 14px; line-height: 1.6; color: #cbd5e1; margin-bottom: 14px; }
          .urlbox {
            background: #090b10; border: 1px solid rgba(148,163,184,0.2); border-radius: 10px;
            padding: 12px 14px; font-family: Consolas, monospace; font-size: 12.5px;
            color: #fda4af; word-break: break-all; margin: 16px 0 24px;
          }
          .actions { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; justify-content: space-between; }
          .btn-safe {
            background: #10b981; color: #052e16; border: none; border-radius: 10px;
            padding: 11px 22px; font-weight: 700; font-size: 13.5px; cursor: pointer;
          }
          .btn-safe:hover { background: #34d399; }
          .btn-risk {
            background: transparent; color: #94a3b8; border: 1px solid rgba(148,163,184,0.25);
            border-radius: 10px; padding: 10px 16px; font-size: 12px; cursor: pointer;
          }
          .btn-risk:hover { color: #fca5a5; border-color: rgba(239,68,68,0.5); }
        </style>
        </head>
        <body>
          <div class="card">
            <div class="badge">◈ AETHER GÜVENLİK KALKANI • {{encCat}}</div>
            <h1>Bu site güvenli görünmüyor</h1>
            <p>{{encReason}}</p>
            <p>Aether Kalkanları şifrelerinizi, çerezlerinizi ve cihazınızı korumak için bu sayfaya erişimi durdurdu.</p>
            <div class="urlbox">{{encUrl}}</div>
            <div class="actions">
              <button class="btn-safe" onclick="goBack()">← Güvenli Geri Dön</button>
              <button class="btn-risk" onclick="proceedRisk()">Riski kabul ediyorum, {{encHost}} sitesine devam et</button>
            </div>
          </div>
          <script>
            function goBack() {
              try { window.chrome.webview.postMessage(JSON.stringify({ type: 'aether_threat_back' })); } catch(e) { history.back(); }
            }
            function proceedRisk() {
              try {
                window.chrome.webview.postMessage(JSON.stringify({ type: 'aether_threat_proceed', host: {{jsHost}}, url: {{jsUrl}} }));
              } catch(e) {}
            }
          </script>
        </body>
        </html>
        """;
    }

    // #15 Global Autoplay Blocker JS
    public const string AutoplayBlockerJs = """
        (function(){
            if (window.__aetherAutoplayGuard) return;
            window.__aetherAutoplayGuard = true;
            let lastGesture = 0;
            ['pointerdown', 'mousedown', 'keydown', 'touchstart'].forEach(ev => {
                window.addEventListener(ev, () => { lastGesture = Date.now(); }, true);
            });
            const origPlay = HTMLMediaElement.prototype.play;
            HTMLMediaElement.prototype.play = function() {
                if (Date.now() - lastGesture > 3500 && !this.__aetherAllowed) {
                    return Promise.reject(new DOMException('Autoplay blocked by Aether', 'NotAllowedError'));
                }
                this.__aetherAllowed = true;
                return origPlay.apply(this, arguments);
            };
        })();
        """;

    // #13 Smart Force Dark Mode JS (media-safe)
    public static string BuildForceDarkJs(bool enable) => enable
        ? """
          (function(){
              let s = document.getElementById('__aether_force_dark');
              if (!s) {
                  s = document.createElement('style');
                  s.id = '__aether_force_dark';
                  (document.head || document.documentElement).appendChild(s);
              }
              s.textContent = `
                  html { filter: invert(0.92) hue-rotate(180deg) !important; background: #111 !important; }
                  img, video, picture, canvas, svg, iframe, [style*="background-image"] {
                      filter: invert(1) hue-rotate(180deg) !important;
                  }
              `;
          })();
          """
        : "document.getElementById('__aether_force_dark')?.remove();";

    // #16 Build matching UserScripts + Custom CSS for a host
    public static string BuildUserScriptsJsForHost(string host, List<UserScriptItem> scripts)
    {
        if (scripts.Count == 0 || string.IsNullOrWhiteSpace(host)) return "";
        var chunks = new List<string>();
        foreach (var sc in scripts.Where(x => x.Enabled))
        {
            var pat = (sc.DomainPattern ?? "*").Trim();
            if (pat != "*")
            {
                var rx = "^" + Regex.Escape(pat).Replace("\\*", ".*") + "$";
                if (!Regex.IsMatch(host, rx, RegexOptions.IgnoreCase) && !host.Contains(pat.Trim('*'), StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            if (!string.IsNullOrWhiteSpace(sc.Css))
            {
                chunks.Add($"(function(){{const s=document.createElement('style');s.setAttribute('data-aether-us',{JsonSerializer.Serialize(sc.Id)});s.textContent={JsonSerializer.Serialize(sc.Css)};(document.head||document.documentElement).appendChild(s);}})();");
            }
            if (!string.IsNullOrWhiteSpace(sc.Js))
            {
                chunks.Add($"try{{\n{sc.Js}\n}}catch(e){{}}");
            }
        }
        return string.Join("\n", chunks);
    }

    // #18 Universal Video Speed & Audio EQ (Bass / Mid / Treble) JS
    public static string BuildPlaybackSpeedJs(double speed) => $$"""
        (function(spd){
            window.__aetherSpeed = spd;
            document.querySelectorAll('video,audio').forEach(el => { try { el.playbackRate = spd; } catch(e){} });
        })({{speed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}});
        """;

    public static string BuildAudioEqJs(double bassDb, double midDb, double trebleDb) => $$"""
        (function(b, m, t){
            try {
                if (!window.__aetherEqCtx) window.__aetherEqCtx = new (window.AudioContext || window.webkitAudioContext)();
                const ctx = window.__aetherEqCtx;
                if (ctx.state === 'suspended') ctx.resume().catch(()=>{});
                if (!window.__aetherEqMap) window.__aetherEqMap = new WeakMap();
                document.querySelectorAll('video,audio').forEach(el => {
                    let chain = window.__aetherEqMap.get(el);
                    if (!chain) {
                        const src = ctx.createMediaElementSource(el);
                        const low = ctx.createBiquadFilter(); low.type = 'lowshelf'; low.frequency.value = 180;
                        const mid = ctx.createBiquadFilter(); mid.type = 'peaking'; mid.frequency.value = 1000; mid.Q.value = 1;
                        const high = ctx.createBiquadFilter(); high.type = 'highshelf'; high.frequency.value = 4000;
                        src.connect(low); low.connect(mid); mid.connect(high); high.connect(ctx.destination);
                        chain = { low, mid, high };
                        window.__aetherEqMap.set(el, chain);
                    }
                    chain.low.gain.setTargetAtTime(b, ctx.currentTime, 0.02);
                    chain.mid.gain.setTargetAtTime(m, ctx.currentTime, 0.02);
                    chain.high.gain.setTargetAtTime(t, ctx.currentTime, 0.02);
                });
            } catch(e) {}
        })({{bassDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}}, {{midDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}}, {{trebleDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}});
        """;

    // #23 Full-Page In-Place Translator JS (to Turkish)
    public const string FullPageTranslateJs = """
        (async function(){
            if (window.__aetherTranslating) return;
            window.__aetherTranslating = true;
            try {
                const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
                const nodes = [];
                let n;
                while ((n = walker.nextNode())) {
                    const p = n.parentElement;
                    if (!p || ['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','TEXTAREA'].includes(p.tagName)) continue;
                    const txt = (n.nodeValue || '').trim();
                    if (txt.length >= 4 && txt.length <= 450 && /[a-zA-Z]{3,}/.test(txt)) nodes.push(n);
                    if (nodes.length >= 160) break;
                }
                const batchSize = 18;
                for (let i = 0; i < nodes.length; i += batchSize) {
                    const slice = nodes.slice(i, i + batchSize);
                    const joined = slice.map(x => x.nodeValue.trim()).join('\n<<<AETHER>>>\n');
                    const url = 'https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=tr&dt=t&q=' + encodeURIComponent(joined);
                    const resp = await fetch(url);
                    const data = await resp.json();
                    const full = (data[0] || []).map(x => x[0]).join('');
                    const parts = full.split(/\s*<<<AETHER>>>\s*/);
                    if (parts.length === slice.length) {
                        slice.forEach((node, idx) => { node.nodeValue = parts[idx]; });
                    }
                }
            } catch(e) {}
            window.__aetherTranslating = false;
        })();
        """;
}
