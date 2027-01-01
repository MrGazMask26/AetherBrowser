using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

public record TranslateLanguage(string Code, string Name, string Flag)
{
    public override string ToString() => $"{Flag} {Name}";
}

public record TranslationResult(string TranslatedText, string DetectedLang);
public record BatchTranslationResult(string[] TranslatedTexts, string DetectedLang);

/// <summary>
/// Built-in Native C# Translation Engine for Aether v2.
/// Runs all HTTP requests from native .NET (100% immune to page CORS / CSP restrictions),
/// supports fast batched DOM translation, per-phrase LRU caching, language auto-detection,
/// lossless Revert-to-Original, and dynamic MutationObserver translation for infinite scroll.
/// </summary>
public static class TranslatorService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(14) };
    private static readonly ConcurrentDictionary<string, string> Cache = new();
    private static readonly SemaphoreSlim NetThrottle = new(2, 2);
    private const int MaxCacheEntries = 6000;
    private const string BatchSep = "\n⟨7741⟩\n";

    public static readonly List<TranslateLanguage> Languages =
    [
        new("tr", "Türkçe", "TR"),
        new("en", "İngilizce", "EN"),
        new("de", "Almanca", "DE"),
        new("fr", "Fransızca", "FR"),
        new("es", "İspanyolca", "ES"),
        new("it", "İtalyanca", "IT"),
        new("pt", "Portekizce", "PT"),
        new("ru", "Rusça", "RU"),
        new("ja", "Japonca", "JA"),
        new("ko", "Korece", "KO"),
        new("zh-CN", "Çince", "ZH"),
        new("ar", "Arapça", "AR"),
        new("nl", "Felemenkçe", "NL"),
        new("pl", "Lehçe", "PL"),
        new("uk", "Ukraynaca", "UK"),
        new("sv", "İsveççe", "SV"),
        new("el", "Yunanca", "EL"),
    ];

    static TranslatorService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    }

    public static string GetLanguageDisplay(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "Otomatik";
        var match = Languages.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (match != null) return $"{match.Flag} {match.Name}";
        return code.ToUpperInvariant();
    }

    public static async Task<TranslationResult> TranslateTextAsync(
        string text,
        string targetLang = "tr",
        string sourceLang = "auto",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new TranslationResult(text, sourceLang);

        var cacheKey = $"{sourceLang}>{targetLang}|{text}";
        if (Cache.TryGetValue(cacheKey, out var cached))
            return new TranslationResult(cached, sourceLang == "auto" ? "" : sourceLang);

        await NetThrottle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 1) Primary: Google Translate gtx endpoint (GET for short/medium queries, POST for long batches)
            try
            {
                HttpResponseMessage resp;
                var baseUrl = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={Uri.EscapeDataString(sourceLang)}&tl={Uri.EscapeDataString(targetLang)}&dt=t";
                if (text.Length <= 1400)
                {
                    resp = await Http.GetAsync($"{baseUrl}&q={Uri.EscapeDataString(text)}", ct).ConfigureAwait(false);
                }
                else
                {
                    using var content = new FormUrlEncodedContent([new KeyValuePair<string, string>("q", text)]);
                    resp = await Http.PostAsync(baseUrl, content, ct).ConfigureAwait(false);
                }

                using (resp)
                {
                    if (resp.IsSuccessStatusCode)
                    {
                        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        var sb = new StringBuilder();
                        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 && root[0].ValueKind == JsonValueKind.Array)
                        {
                            foreach (var seg in root[0].EnumerateArray())
                            {
                                if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String)
                                    sb.Append(seg[0].GetString());
                            }
                        }
                        string detected = "";
                        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String)
                            detected = root[2].GetString() ?? "";

                        var translated = sb.ToString();
                        if (!string.IsNullOrEmpty(translated))
                        {
                            if (Cache.Count > MaxCacheEntries) Cache.Clear();
                            Cache[cacheKey] = translated;
                            return new TranslationResult(translated, detected);
                        }
                    }
                }
            }
            catch when (!ct.IsCancellationRequested) { }

            // 2) Fallback: clients5.google.com dict-chrome-ex endpoint
            try
            {
                var fbUrl = $"https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl={Uri.EscapeDataString(sourceLang)}&tl={Uri.EscapeDataString(targetLang)}";
                using var fbContent = new FormUrlEncodedContent([new KeyValuePair<string, string>("q", text)]);
                using var fbResp = await Http.PostAsync(fbUrl, fbContent, ct).ConfigureAwait(false);
                if (fbResp.IsSuccessStatusCode)
                {
                    var fbJson = await fbResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var (fbText, fbDet) = ParseFallbackResponse(fbJson, text);
                    if (!string.IsNullOrEmpty(fbText))
                    {
                        if (Cache.Count > MaxCacheEntries) Cache.Clear();
                        Cache[cacheKey] = fbText;
                        return new TranslationResult(fbText, fbDet);
                    }
                }
            }
            catch when (!ct.IsCancellationRequested) { }

            // 3) Independent fallback: MyMemory public translation API (for <= 480 chars)
            if (text.Length <= 480)
            {
                var srcPair = sourceLang == "auto" ? (targetLang.Equals("en", StringComparison.OrdinalIgnoreCase) ? "tr" : "en") : sourceLang;
                var mmUrl = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={Uri.EscapeDataString(srcPair)}|{Uri.EscapeDataString(targetLang)}";
                using var mmResp = await Http.GetAsync(mmUrl, ct).ConfigureAwait(false);
                mmResp.EnsureSuccessStatusCode();
                var mmJson = await mmResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var mmDoc = JsonDocument.Parse(mmJson);
                if (mmDoc.RootElement.TryGetProperty("responseData", out var rd) &&
                    rd.TryGetProperty("translatedText", out var tt) &&
                    tt.ValueKind == JsonValueKind.String)
                {
                    var mmText = System.Net.WebUtility.HtmlDecode(tt.GetString() ?? text);
                    if (!string.IsNullOrWhiteSpace(mmText))
                    {
                        if (Cache.Count > MaxCacheEntries) Cache.Clear();
                        Cache[cacheKey] = mmText;
                        return new TranslationResult(mmText, srcPair);
                    }
                }
            }

            throw new HttpRequestException("Çeviri sunucularına ulaşılamadı.");
        }
        finally
        {
            NetThrottle.Release();
        }
    }

    private static (string Text, string Detected) ParseFallbackResponse(string json, string original)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                var first = root[0];
                if (first.ValueKind == JsonValueKind.String) return (first.GetString() ?? original, "");
                if (first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 0)
                {
                    var t = first[0].GetString() ?? original;
                    var det = first.GetArrayLength() > 1 && first[1].ValueKind == JsonValueKind.String ? (first[1].GetString() ?? "") : "";
                    return (t, det);
                }
            }
        }
        catch { }
        return (original, "");
    }

    public static async Task<BatchTranslationResult> TranslateBatchAsync(
        IReadOnlyList<string> texts,
        string targetLang = "tr",
        string sourceLang = "auto",
        CancellationToken ct = default)
    {
        var results = new string[texts.Count];
        var uncachedIndices = new List<int>();
        string detectedLang = "";

        for (int i = 0; i < texts.Count; i++)
        {
            var t = texts[i];
            if (string.IsNullOrWhiteSpace(t))
            {
                results[i] = t;
                continue;
            }
            var key = $"{sourceLang}>{targetLang}|{t}";
            if (Cache.TryGetValue(key, out var hit))
                results[i] = hit;
            else
                uncachedIndices.Add(i);
        }

        // Group uncached items into safe ~2600-char chunks
        int cursor = 0;
        while (cursor < uncachedIndices.Count)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = new List<int>();
            int charBudget = 0;
            while (cursor < uncachedIndices.Count)
            {
                int idx = uncachedIndices[cursor];
                int len = texts[idx].Length + BatchSep.Length;
                if (chunk.Count > 0 && charBudget + len > 1800) break;
                chunk.Add(idx);
                charBudget += len;
                cursor++;
                if (chunk.Count >= 22) break;
            }

            if (chunk.Count == 1)
            {
                int onlyIdx = chunk[0];
                try
                {
                    var single = await TranslateTextAsync(texts[onlyIdx], targetLang, sourceLang, ct).ConfigureAwait(false);
                    results[onlyIdx] = single.TranslatedText;
                    if (string.IsNullOrEmpty(detectedLang) && !string.IsNullOrEmpty(single.DetectedLang))
                        detectedLang = single.DetectedLang;
                }
                catch { results[onlyIdx] = texts[onlyIdx]; }
                continue;
            }

            var joined = string.Join(BatchSep, chunk.Select(i => texts[i]));
            try
            {
                var res = await TranslateTextAsync(joined, targetLang, sourceLang, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(detectedLang) && !string.IsNullOrEmpty(res.DetectedLang))
                    detectedLang = res.DetectedLang;

                // Split tolerantly in case Google Translate adds spaces around ⟨7741⟩
                var parts = System.Text.RegularExpressions.Regex.Split(
                    res.TranslatedText,
                    @"\s*[⟨<]\s*7741\s*[⟩>]\s*",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                if (parts.Length == chunk.Count)
                {
                    for (int k = 0; k < chunk.Count; k++)
                    {
                        int idx = chunk[k];
                        var val = parts[k].Trim();
                        results[idx] = string.IsNullOrEmpty(val) ? texts[idx] : val;
                        Cache[$"{sourceLang}>{targetLang}|{texts[idx]}"] = results[idx];
                    }
                    continue;
                }
            }
            catch (Exception ex)
            {
                App.ActivityLog?.Log("NAV", "WARN", $"Toplu çeviri uyarısı (tekli yedeğe geçiliyor): {ex.Message}");
            }

            // Fallback: translate each item individually (throttled to avoid 429)
            foreach (var idx in chunk)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var single = await TranslateTextAsync(texts[idx], targetLang, sourceLang, ct).ConfigureAwait(false);
                    results[idx] = single.TranslatedText;
                    if (string.IsNullOrEmpty(detectedLang) && !string.IsNullOrEmpty(single.DetectedLang))
                        detectedLang = single.DetectedLang;
                }
                catch (Exception ex)
                {
                    App.ActivityLog?.Log("NAV", "WARN", $"Tekli çeviri hatası: {ex.Message}");
                    results[idx] = texts[idx];
                }
            }
        }

        return new BatchTranslationResult(results, detectedLang);
    }

    public static string BuildPageTranslateJs(string targetLang) => $$"""
        (function(){
          const targetLang = {{JsonSerializer.Serialize(targetLang)}};
          if (!window.__aetherTr) {
            window.__aetherTr = {
              active: false,
              targetLang: '',
              reqSeq: 0,
              pending: new Map(),
              translatedNodes: new Set(),
              observer: null,
              mutTimer: null,
              origTitle: null
            };
          }
          const st = window.__aetherTr;

          // If already translated into another language, revert originals first before translating
          if (st.active && st.targetLang !== targetLang) {
            for (const n of st.translatedNodes) {
              if (n && n.__aetherOrig !== undefined) n.nodeValue = n.__aetherOrig;
            }
            st.translatedNodes.clear();
            if (st.origTitle !== null) document.title = st.origTitle;
          }

          st.active = true;
          st.targetLang = targetLang;
          if (st.origTitle === null) st.origTitle = document.title;

          const SKIP_TAGS = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','KBD','SAMP','SVG','TEXTAREA','INPUT','SELECT','OPTION','CANVAS','IFRAME']);

          function isEligibleNode(n) {
            if (!n || n.nodeType !== 3) return false;
            const raw = n.nodeValue;
            if (!raw) return false;
            const trimmed = raw.trim();
            if (trimmed.length < 2 || /^[\d\s\p{P}\p{S}]+$/u.test(trimmed)) return false;
            let p = n.parentElement;
            if (!p) return false;
            while (p) {
              if (SKIP_TAGS.has(p.tagName)) return false;
              if (p.isContentEditable) return false;
              if (p.getAttribute && (p.getAttribute('translate') === 'no' || p.classList.contains('notranslate'))) return false;
              p = p.parentElement;
            }
            return true;
          }

          function collectNodes(rootEl, out) {
            out = out || [];
            if (!rootEl) return out;
            const walker = document.createTreeWalker(rootEl, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT);
            let n;
            while ((n = walker.nextNode())) {
              if (n.nodeType === 1) {
                if (n.shadowRoot && !SKIP_TAGS.has(n.tagName)) {
                  collectNodes(n.shadowRoot, out);
                }
                continue;
              }
              if (st.translatedNodes.has(n) && n.__aetherLang === st.targetLang) continue;
              if (isEligibleNode(n)) out.push(n);
            }
            return out;
          }

          window.__aetherApplyTranslate = function(reqId, translatedArr, detectedLang) {
            const entry = st.pending.get(reqId);
            if (!entry) return;
            st.pending.delete(reqId);
            if (!st.active || entry.targetLang !== st.targetLang) return;
            const { nodes, includeTitle } = entry;
            let offset = 0;
            if (includeTitle && translatedArr.length > 0) {
              if (translatedArr[0]) document.title = translatedArr[0];
              offset = 1;
            }
            for (let i = 0; i < nodes.length && (i + offset) < translatedArr.length; i++) {
              const n = nodes[i];
              const tr = translatedArr[i + offset];
              if (!n || !tr) continue;
              if (n.__aetherOrig === undefined) n.__aetherOrig = n.nodeValue;
              const orig = n.__aetherOrig;
              const lead = orig.match(/^\s*/)?.[0] || '';
              const trail = orig.match(/\s*$/)?.[0] || '';
              n.nodeValue = lead + tr + trail;
              n.__aetherLang = st.targetLang;
              st.translatedNodes.add(n);
            }
          };

          function dispatchNodes(nodes, includeTitle) {
            if ((!nodes || nodes.length === 0) && !includeTitle) return;
            const BATCH = 32;
            let first = true;
            for (let i = 0; i < Math.max(1, nodes.length); i += BATCH) {
              const slice = nodes.slice(i, i + BATCH);
              if (slice.length === 0 && !(first && includeTitle)) break;
              const reqId = ++st.reqSeq;
              const texts = [];
              const withTitle = first && includeTitle && st.origTitle && st.origTitle.trim().length > 1;
              if (withTitle) texts.push(st.origTitle.trim());
              for (const n of slice) {
                if (n.__aetherOrig === undefined) n.__aetherOrig = n.nodeValue;
                texts.push(n.__aetherOrig.trim());
              }
              st.pending.set(reqId, { nodes: slice, includeTitle: withTitle, targetLang: st.targetLang });
              if (window.chrome && window.chrome.webview) {
                window.chrome.webview.postMessage(JSON.stringify({
                  type: 'aether_translate_batch',
                  reqId: reqId,
                  targetLang: st.targetLang,
                  texts: texts
                }));
              }
              first = false;
            }
          }

          if (document.body) {
            const initial = collectNodes(document.body);
            dispatchNodes(initial, true);

            if (st.observer) st.observer.disconnect();
            st.observer = new MutationObserver(() => {
              if (!st.active) return;
              clearTimeout(st.mutTimer);
              st.mutTimer = setTimeout(() => {
                if (!st.active || !document.body) return;
                const fresh = collectNodes(document.body);
                if (fresh.length > 0) dispatchNodes(fresh, false);
              }, 450);
            });
            st.observer.observe(document.body, { childList: true, subtree: true });
            return JSON.stringify({ ok: true, nodes: initial.length, hasBridge: !!(window.chrome && window.chrome.webview) });
          }
          return JSON.stringify({ ok: false, nodes: 0, hasBridge: !!(window.chrome && window.chrome.webview) });
        })();
        """;

    public const string RevertPageTranslateJs = """
        (function(){
          const st = window.__aetherTr;
          if (!st) return;
          st.active = false;
          if (st.observer) { st.observer.disconnect(); st.observer = null; }
          clearTimeout(st.mutTimer);
          st.pending.clear();
          for (const n of st.translatedNodes) {
            if (n && n.__aetherOrig !== undefined) {
              n.nodeValue = n.__aetherOrig;
              delete n.__aetherLang;
            }
          }
          st.translatedNodes.clear();
          if (st.origTitle !== null) {
            document.title = st.origTitle;
            st.origTitle = null;
          }
        })();
        """;
}
