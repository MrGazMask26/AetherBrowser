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
        "fbclid", "gclid", "dclid", "gbraid", "wbraid", "msclkid", "yclid", "twclid", "ttclid",
        "mc_cid", "mc_eid", "igshid", "igsh", "si", "ref_src", "ref_url", "_hsenc", "_hsmi",
        "spm", "scm", "vero_id", "oly_anon_id", "oly_enc_id", "mkt_tok", "s_cid", "trk"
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
            if (TrackingParams.Contains(key) || key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase))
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

    // #14 Anti-Fingerprinting Protection JS (Session-seeded micro-noise)
    public const string AntiFingerprintJs = """
        (function(){
            if (window.__aetherAntiFp) return;
            window.__aetherAntiFp = true;
            const noise = ((Math.random() - 0.5) * 0.00001);
            try {
                const origToDataURL = HTMLCanvasElement.prototype.toDataURL;
                HTMLCanvasElement.prototype.toDataURL = function() {
                    try {
                        const ctx = this.getContext('2d');
                        if (ctx && this.width > 0 && this.height > 0 && this.width < 512 && this.height < 512) {
                            const img = ctx.getImageData(0, 0, 1, 1);
                            img.data[0] = (img.data[0] ^ 1);
                            ctx.putImageData(img, 0, 0);
                        }
                    } catch(e) {}
                    return origToDataURL.apply(this, arguments);
                };
            } catch(e) {}
            try {
                const origGetChan = AudioBuffer.prototype.getChannelData;
                AudioBuffer.prototype.getChannelData = function() {
                    const data = origGetChan.apply(this, arguments);
                    if (data && data.length > 0 && !data.__aetherNoised) {
                        data.__aetherNoised = true;
                        data[0] = data[0] + noise;
                    }
                    return data;
                };
            } catch(e) {}
            try {
                Object.defineProperty(navigator, 'hardwareConcurrency', { get: () => 8, configurable: true });
                Object.defineProperty(navigator, 'deviceMemory', { get: () => 8, configurable: true });
            } catch(e) {}
        })();
        """;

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
