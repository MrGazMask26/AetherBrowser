using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace AetherV2.Core.Idm;

public sealed record DownloadedSubtitle(string FilePath, string IsoLang, string Title, string ShortLang, bool IsAss);

/// <summary>
/// Downloads HLS SUBTITLES renditions (including segmented .m3u8 WebVTT) and page/iframe external subtitles
/// (.vtt / .srt / .ass), decodes UTF-8 / UTF-16 / Turkish Windows-1254 cleanly, normalizes WebVTT to UTF-8 SRT
/// (with zero-drop raw fallback), and embeds + saves sidecar subtitles reliably.
/// </summary>
public static class IdmSubtitleHelper
{
    static IdmSubtitleHelper()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
    }

    private static readonly Regex TimeLineRe = new(
        @"(?:(?<h1>\d{1,2}):)?(?<m1>\d{1,2}):(?<s1>\d{1,2})(?:[\.,](?<ms1>\d{1,3}))?\s*-->\s*(?:(?<h2>\d{1,2}):)?(?<m2>\d{1,2}):(?<s2>\d{1,2})(?:[\.,](?<ms2>\d{1,3}))?",
        RegexOptions.Compiled);
    private static readonly Regex TagRe = new(@"<[^>]+>", RegexOptions.Compiled);

    public static string DecodeSubtitleBytes(byte[]? raw)
    {
        if (raw == null || raw.Length == 0) return "";
        byte[] data = raw;
        // Decompress GZip if server sent raw gzip bytes
        if (data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B)
        {
            try
            {
                using var ms = new MemoryStream(data);
                using var gz = new GZipStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                gz.CopyTo(outMs);
                data = outMs.ToArray();
            }
            catch { }
        }
        // Check BOMs (UTF-8, UTF-16LE, UTF-16BE)
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return Encoding.UTF8.GetString(data, 3, data.Length - 3);
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);

        // Try strict UTF-8 first; if invalid byte sequences exist (Turkish Windows-1254 / ISO-8859-9 .srt), decode as 1254!
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(data);
        }
        catch
        {
            try { return Encoding.GetEncoding(1254).GetString(data); }
            catch { return Encoding.UTF8.GetString(data); }
        }
    }

    public static async Task<List<DownloadedSubtitle>> DownloadSubtitlesAsync(
        IdmRequestContext ctx, HlsMaster? master, string tmpDir, CancellationToken ct)
    {
        var results = new List<DownloadedSubtitle>();
        if (!ctx.IncludeSubtitles) return results;

        var candidates = new List<IdmSubtitleCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. HLS Master SUBTITLES renditions
        if (master != null)
        {
            foreach (var r in master.Renditions)
            {
                if (!r.Type.Equals("SUBTITLES", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(r.Uri))
                    continue;
                if (seen.Add(r.Uri))
                {
                    ctx.CachedSubtitles.TryGetValue(r.Uri, out var cachedB);
                    candidates.Add(new IdmSubtitleCandidate(
                        r.Uri,
                        string.IsNullOrWhiteSpace(r.Name) ? r.Language : r.Name,
                        r.Language,
                        ctx.Referer,
                        ctx.ExtraHeaders.TryGetValue("Origin", out var orig) ? orig : "",
                        ctx.Cookie,
                        cachedB));
                }
            }
        }

        // 2. External page/iframe captured subtitles (.vtt / .srt / .ass)
        foreach (var s in ctx.SubtitleCandidates)
        {
            if (string.IsNullOrWhiteSpace(s.Url)) continue;
            if (seen.Add(s.Url))
            {
                var inferredLang = !string.IsNullOrWhiteSpace(s.Language) ? s.Language : InferLangFromText(s.Label + " " + s.Url);
                var label = string.IsNullOrWhiteSpace(s.Label) ? LangDisplayName(inferredLang) : s.Label;
                var cachedB = s.CachedBytes;
                if ((cachedB == null || cachedB.Length == 0) && ctx.CachedSubtitles.TryGetValue(s.Url, out var cb2))
                    cachedB = cb2;
                candidates.Add(new IdmSubtitleCandidate(
                    s.Url,
                    label,
                    inferredLang,
                    string.IsNullOrWhiteSpace(s.Referer) ? ctx.Referer : s.Referer,
                    s.Origin,
                    s.Cookie,
                    cachedB));
            }
        }

        if (candidates.Count == 0) return results;

        // Prioritize preferred languages (e.g. "tr,en")
        var prefs = (ctx.PreferredSubLangs ?? "tr,en")
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => NormalizeShortLang(x))
            .Where(x => x.Length > 0)
            .ToList();

        int Score(string lang, string label, string url)
        {
            var norm = NormalizeShortLang(lang);
            if (string.IsNullOrEmpty(norm)) norm = InferLangFromText(label + " " + url);
            int idx = prefs.FindIndex(p => p.Equals(norm, StringComparison.OrdinalIgnoreCase));
            return idx >= 0 ? idx : 100;
        }

        var ordered = candidates
            .OrderBy(c => Score(c.Language, c.Label, c.Url))
            .Take(24)
            .ToList();

        Directory.CreateDirectory(tmpDir);
        int subIdx = 0;

        foreach (var cand in ordered)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // Build exact per-subtitle request context (own CookieHost, own Cookie, own Origin, own Referer — NEVER pollute with video CDN Origin!)
                var subCtx = ctx.Clone(cand.Url);
                subCtx.CookieHost = IdmRequestContext.HostOf(cand.Url);
                if (!string.IsNullOrWhiteSpace(cand.Cookie))
                    subCtx.Cookie = cand.Cookie;
                if (!string.IsNullOrWhiteSpace(cand.Referer))
                    subCtx.Referer = cand.Referer;
                subCtx.ExtraHeaders.Remove("Origin");
                if (!string.IsNullOrWhiteSpace(cand.Origin))
                    subCtx.ExtraHeaders["Origin"] = cand.Origin;

                string rawText = "";
                // 0. Instant hit from WebView2 / iframe pre-cache!
                if (cand.CachedBytes != null && cand.CachedBytes.Length >= 12)
                {
                    rawText = DecodeSubtitleBytes(cand.CachedBytes);
                }

                if (string.IsNullOrWhiteSpace(rawText) || rawText.Length < 12)
                {
                    if (cand.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
                    {
                        rawText = await DownloadHlsSubtitlePlaylistAsync(subCtx, cand.Url, ct);
                    }
                    else
                    {
                        rawText = await FetchSubtitleTextAsync(subCtx, cand.Url, ct);
                    }
                }

                // If cached or fetched body is actually an HLS subtitle playlist (#EXTM3U, e.g. sub.txt), expand all its segments!
                if (!string.IsNullOrWhiteSpace(rawText) &&
                    rawText.TrimStart('\uFEFF', ' ', '\t', '\r', '\n').StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase))
                {
                    subCtx.CachedPlaylists[cand.Url] = rawText;
                    rawText = await DownloadHlsSubtitlePlaylistAsync(subCtx, cand.Url, ct);
                }

                if (string.IsNullOrWhiteSpace(rawText) || rawText.Length < 12)
                {
                    App.ActivityLog?.Log("SUB", "WARN", $"Altyazı boş/indirilemedi: {cand.Url}");
                    continue;
                }

                var shortLang = NormalizeShortLang(cand.Language);
                if (string.IsNullOrEmpty(shortLang)) shortLang = InferLangFromText(cand.Label + " " + cand.Url);
                if (string.IsNullOrEmpty(shortLang)) shortLang = "und";

                var isoLang = ToIso639_2(shortLang);
                var title = string.IsNullOrWhiteSpace(cand.Label) ? LangDisplayName(shortLang) : CleanMeta(cand.Label);

                var trimmed = rawText.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                if (LooksLikeHtmlOrJson(trimmed)) continue;

                bool hasAssBody = trimmed.StartsWith("[Script Info]", StringComparison.OrdinalIgnoreCase) ||
                                  (trimmed.Contains("[Events]", StringComparison.OrdinalIgnoreCase) &&
                                   trimmed.Contains("Dialogue:", StringComparison.OrdinalIgnoreCase));
                if (hasAssBody)
                {
                    var path = Path.Combine(tmpDir, $"sub_{subIdx++}_{shortLang}.ass");
                    await File.WriteAllTextAsync(path, trimmed, new UTF8Encoding(false), ct);
                    results.Add(new DownloadedSubtitle(path, isoLang, title, shortLang, true));
                    App.ActivityLog?.Log("SUB", "SUCCESS", $"Altyazı hazır [ASS/{shortLang}]: {title}");
                }
                else
                {
                    bool isVtt = trimmed.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.Contains("WEBVTT", StringComparison.OrdinalIgnoreCase);
                    var srt = isVtt ? ConvertVttToSrt(trimmed) : NormalizeSrt(trimmed);

                    if (!string.IsNullOrWhiteSpace(srt) && HasValidTimestampCue(srt))
                    {
                        var path = Path.Combine(tmpDir, $"sub_{subIdx++}_{shortLang}.srt");
                        await File.WriteAllTextAsync(path, srt, new UTF8Encoding(false), ct);
                        results.Add(new DownloadedSubtitle(path, isoLang, title, shortLang, false));
                        App.ActivityLog?.Log("SUB", "SUCCESS", $"Altyazı hazır [SRT/{shortLang}]: {title}");
                    }
                    else if (trimmed.Contains("-->", StringComparison.Ordinal))
                    {
                        // Zero-drop fallback: never discard a real subtitle file with '-->' cues even if timestamp format is non-standard!
                        var ext = isVtt ? ".vtt" : ".srt";
                        var path = Path.Combine(tmpDir, $"sub_{subIdx++}_{shortLang}{ext}");
                        await File.WriteAllTextAsync(path, trimmed, new UTF8Encoding(false), ct);
                        results.Add(new DownloadedSubtitle(path, isoLang, title, shortLang, false));
                        App.ActivityLog?.Log("SUB", "SUCCESS", $"Altyazı hazır [HAM {ext.ToUpperInvariant()}/{shortLang}]: {title}");
                    }
                }
            }
            catch (Exception ex)
            {
                App.ActivityLog?.Log("SUB", "WARN", $"Altyazı işleme hatası ({cand.Url}): {ex.Message}");
            }
        }

        return results;
    }

    private static async Task<string> DownloadHlsSubtitlePlaylistAsync(IdmRequestContext ctx, string playlistUrl, CancellationToken ct)
    {
        var (_, media, _) = await IdmHlsDownloader.LoadPlaylistAsync(ctx, playlistUrl, ct, allowDecryptedFallback: false);
        if (media == null || media.Segments.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine("WEBVTT");
        sb.AppendLine();

        foreach (var seg in media.Segments)
        {
            ct.ThrowIfCancellationRequested();
            var segText = await FetchSubtitleTextAsync(ctx, seg.Url, ct);
            if (string.IsNullOrWhiteSpace(segText)) continue;

            // Strip repeated WEBVTT / X-TIMESTAMP-MAP headers between segments
            var lines = segText.Replace("\r", "").Split('\n');
            bool pastHeader = false;
            foreach (var raw in lines)
            {
                var line = raw.TrimEnd();
                if (!pastHeader)
                {
                    if (string.IsNullOrWhiteSpace(line) ||
                        line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("X-TIMESTAMP-MAP", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("Kind:", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("Language:", StringComparison.OrdinalIgnoreCase))
                        continue;
                    pastHeader = true;
                }
                sb.AppendLine(line);
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static async Task<byte[]?> FetchRawBytesWithDecompressAsync(IdmRequestContext ctx, string url, CancellationToken ct)
    {
        var (resp, _) = await IdmHttp.SendAsync(ctx, url, null, null, ct, HttpCompletionOption.ResponseContentRead);
        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
            var raw = await resp.Content.ReadAsByteArrayAsync(ct);
            if (raw.Length == 0) return raw;
            var enc = string.Join(",", resp.Content.Headers.ContentEncoding).ToLowerInvariant();
            if (enc.Contains("gzip") || (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B))
            {
                using var ms = new MemoryStream(raw);
                using var gz = new GZipStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                await gz.CopyToAsync(outMs, ct);
                return outMs.ToArray();
            }
            if (enc.Contains("br"))
            {
                using var ms = new MemoryStream(raw);
                using var br = new BrotliStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                await br.CopyToAsync(outMs, ct);
                return outMs.ToArray();
            }
            if (enc.Contains("deflate"))
            {
                using var ms = new MemoryStream(raw);
                using var df = new DeflateStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                await df.CopyToAsync(outMs, ct);
                return outMs.ToArray();
            }
            return raw;
        }
    }

    private static async Task<string> FetchSubtitleTextAsync(IdmRequestContext ctx, string url, CancellationToken ct)
    {
        if (ctx.CachedSubtitles.TryGetValue(url, out var cached) && cached != null && cached.Length >= 12)
            return DecodeSubtitleBytes(cached);

        // 1. Try with exact subtitle Referer + Origin + Cookie
        try
        {
            var bytes = await FetchRawBytesWithDecompressAsync(ctx, url, ct);
            if (bytes != null && bytes.Length >= 12)
                return DecodeSubtitleBytes(bytes);
        }
        catch { }

        // 2. Retry with Referer only (no Origin — some subtitle CDNs 403 on cross-origin Origin header)
        if (!string.IsNullOrWhiteSpace(ctx.Referer))
        {
            try
            {
                var refOnly = ctx.Clone(url);
                refOnly.ExtraHeaders.Remove("Origin");
                var bytes = await FetchRawBytesWithDecompressAsync(refOnly, url, ct);
                if (bytes != null && bytes.Length >= 12)
                    return DecodeSubtitleBytes(bytes);
            }
            catch { }
        }

        // 3. Retry with clean headers (no Origin, no Referer)
        try
        {
            var clean = ctx.Clone(url);
            clean.Referer = "";
            clean.ExtraHeaders.Remove("Origin");
            var bytes = await FetchRawBytesWithDecompressAsync(clean, url, ct);
            if (bytes != null && bytes.Length >= 12)
                return DecodeSubtitleBytes(bytes);
        }
        catch { }

        // 4. Fallback to Chromium live fetch
        if (ctx.BrowserFetchAsync != null)
        {
            try
            {
                var bytes = await ctx.BrowserFetchAsync(url, ct);
                if (bytes != null && bytes.Length >= 12)
                    return DecodeSubtitleBytes(bytes);
            }
            catch { }
        }
        return "";
    }

    public static (string Inputs, string MapsAndMeta) BuildFfmpegSubArgs(List<DownloadedSubtitle> subs, int firstInputIdx, bool isMkv)
    {
        if (subs.Count == 0) return ("", "");
        var inputs = new StringBuilder();
        var maps = new StringBuilder();

        for (int i = 0; i < subs.Count; i++)
        {
            var s = subs[i];
            inputs.Append($" -i \"{s.FilePath}\"");
            maps.Append($" -map {firstInputIdx + i}:s:0?");
        }

        maps.Append(isMkv ? " -c:s copy" : " -c:s mov_text");
        for (int i = 0; i < subs.Count; i++)
        {
            var s = subs[i];
            maps.Append($" -metadata:s:s:{i} language={s.IsoLang}");
            if (!string.IsNullOrWhiteSpace(s.Title))
                maps.Append($" -metadata:s:s:{i} title=\"{CleanMeta(s.Title)}\"");
            if (i == 0)
                maps.Append(" -disposition:s:0 default");
        }
        return (inputs.ToString(), maps.ToString());
    }

    public static void SaveSidecarSubtitles(List<DownloadedSubtitle> subs, string finalVideoPath)
    {
        if (subs.Count == 0 || string.IsNullOrWhiteSpace(finalVideoPath)) return;
        try
        {
            var dir = Path.GetDirectoryName(finalVideoPath) ?? "";
            var stem = Path.GetFileNameWithoutExtension(finalVideoPath);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var s in subs)
            {
                if (!File.Exists(s.FilePath)) continue;
                var ext = Path.GetExtension(s.FilePath);
                if (string.IsNullOrWhiteSpace(ext)) ext = s.IsAss ? ".ass" : ".srt";
                var suffix = string.IsNullOrEmpty(s.ShortLang) || s.ShortLang == "und" ? "" : "." + s.ShortLang;
                var outPath = Path.Combine(dir, stem + suffix + ext);
                int k = 2;
                while (!usedNames.Add(outPath))
                    outPath = Path.Combine(dir, $"{stem}{suffix}_{k++}{ext}");
                File.Copy(s.FilePath, outPath, overwrite: true);
            }
        }
        catch { }
    }

    /// <summary>
    /// Embeds subtitles into a single self-contained video file.
    /// Automatically upgrades to .mkv (lossless -c:v copy -c:a copy -c:s copy) when .ass/.ssa fansub tracks exist
    /// or when MP4 mov_text muxing rejects a subtitle track, deleting the original un-muxed file.
    /// Returns the final single-file path on success, or null on failure.
    /// </summary>
    public static async Task<string?> EmbedSubtitlesIntoVideoAsync(
        string ffmpeg, string videoPath, List<DownloadedSubtitle> subs, CancellationToken ct)
    {
        if (subs.Count == 0 || string.IsNullOrWhiteSpace(ffmpeg) || !File.Exists(ffmpeg) || !File.Exists(videoPath))
            return null;

        bool hasAss = subs.Any(s => s.IsAss);
        bool srcIsMkv = Path.GetExtension(videoPath).Equals(".mkv", StringComparison.OrdinalIgnoreCase);
        long srcBytes = new FileInfo(videoPath).Length;
        long minOutBytes = srcBytes > 256 * 1024 ? Math.Max(128 * 1024, (long)(srcBytes * 0.45)) : 1;

        async Task<(bool Ok, string Err)> RunWithSubs(List<DownloadedSubtitle> list, string outFile, bool isMkv)
        {
            var (subIn, subMap) = BuildFfmpegSubArgs(list, firstInputIdx: 1, isMkv: isMkv);
            var movFlags = isMkv ? "" : " -movflags +faststart";
            var args = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{videoPath}\"{subIn} -map 0:v? -map 0:a? -c:v copy -c:a copy{subMap}{movFlags} \"{outFile}\"";
            var psi = new ProcessStartInfo(ffmpeg, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true
            };
            using var p = Process.Start(psi);
            if (p == null) return (false, "ffmpeg başlatılamadı");
            var errTask = p.StandardError.ReadToEndAsync();
            var outTask = p.StandardOutput.ReadToEndAsync();
            using var reg = ct.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch { } });
            await p.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(errTask, outTask);
            var ok = p.ExitCode == 0 && File.Exists(outFile) && new FileInfo(outFile).Length >= minOutBytes;
            return (ok, errTask.Result ?? "");
        }

        // 1. If no .ass tracks and source is .mp4, try in-place MP4 mov_text first
        if (!hasAss && !srcIsMkv)
        {
            var tmpMp4 = videoPath + ".submux.mp4";
            try
            {
                var (ok, _) = await RunWithSubs(subs, tmpMp4, isMkv: false);
                if (ok)
                {
                    File.Move(tmpMp4, videoPath, overwrite: true);
                    return videoPath;
                }
            }
            catch { }
            finally { try { if (File.Exists(tmpMp4)) File.Delete(tmpMp4); } catch { } }
        }

        // 2. MKV container (supports .ass, .ssa, .srt, any video/audio codec losslessly in ONE file!)
        var targetMkv = srcIsMkv ? videoPath : Path.ChangeExtension(videoPath, ".mkv");
        var tmpMkv = targetMkv + ".submux.mkv";
        string lastErr = "";
        try
        {
            var (ok, err) = await RunWithSubs(subs, tmpMkv, isMkv: true);
            lastErr = err;
            if (ok)
            {
                File.Move(tmpMkv, targetMkv, overwrite: true);
                if (!string.Equals(targetMkv, videoPath, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(videoPath); } catch { }
                return targetMkv;
            }
        }
        catch { }
        finally { try { if (File.Exists(tmpMkv)) File.Delete(tmpMkv); } catch { } }

        // 3. Resilient per-subtitle fallback: if one corrupt subtitle broke the multi-track mux, embed the valid one(s)
        if (subs.Count > 1)
        {
            foreach (var single in subs)
            {
                try
                {
                    var (ok, err) = await RunWithSubs([single], tmpMkv, isMkv: true);
                    lastErr = err;
                    if (ok)
                    {
                        File.Move(tmpMkv, targetMkv, overwrite: true);
                        if (!string.Equals(targetMkv, videoPath, StringComparison.OrdinalIgnoreCase))
                            try { File.Delete(videoPath); } catch { }
                        return targetMkv;
                    }
                }
                catch { }
                finally { try { if (File.Exists(tmpMkv)) File.Delete(tmpMkv); } catch { } }
            }
        }

        if (!string.IsNullOrWhiteSpace(lastErr))
        {
            var snippet = lastErr.Replace("\r", " ").Replace("\n", " ").Trim();
            if (snippet.Length > 220) snippet = snippet[..220];
            App.ActivityLog?.Log("DL", $"Altyazı gömme uyarısı: {snippet}", "WARN");
        }
        return null;
    }

    public static string ConvertVttToSrt(string vtt)
    {
        var lines = vtt.Replace("\r", "").Split('\n');
        var sb = new StringBuilder();
        int cueNum = 1;
        int i = 0;

        while (i < lines.Length)
        {
            var line = lines[i].Trim();
            var m = TimeLineRe.Match(line);
            if (!m.Success) { i++; continue; }

            var h1 = m.Groups["h1"].Success ? m.Groups["h1"].Value.PadLeft(2, '0') : "00";
            var h2 = m.Groups["h2"].Success ? m.Groups["h2"].Value.PadLeft(2, '0') : "00";
            var m1 = m.Groups["m1"].Value.PadLeft(2, '0');
            var s1 = m.Groups["s1"].Value.PadLeft(2, '0');
            var ms1 = m.Groups["ms1"].Success ? m.Groups["ms1"].Value.PadRight(3, '0') : "000";
            var m2 = m.Groups["m2"].Value.PadLeft(2, '0');
            var s2 = m.Groups["s2"].Value.PadLeft(2, '0');
            var ms2 = m.Groups["ms2"].Success ? m.Groups["ms2"].Value.PadRight(3, '0') : "000";
            var ts = $"{h1}:{m1}:{s1},{ms1} --> {h2}:{m2}:{s2},{ms2}";

            i++;
            var body = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
            {
                var cleaned = TagRe.Replace(lines[i], "").Trim();
                if (!string.IsNullOrEmpty(cleaned)) body.Add(cleaned);
                i++;
            }
            if (body.Count > 0)
            {
                sb.AppendLine(cueNum.ToString());
                sb.AppendLine(ts);
                foreach (var b in body) sb.AppendLine(b);
                sb.AppendLine();
                cueNum++;
            }
        }
        return sb.ToString();
    }

    private static bool LooksLikeHtmlOrJson(string trimmed)
    {
        if (string.IsNullOrWhiteSpace(trimmed)) return true;
        var head = trimmed.Length > 256 ? trimmed[..256] : trimmed;
        var lower = head.ToLowerInvariant();
        if (lower.StartsWith("<!doctype") || lower.StartsWith("<html") || lower.StartsWith("<head") ||
            lower.StartsWith("<body") || lower.StartsWith("<script") || lower.StartsWith("<svg") ||
            lower.StartsWith("{"))
            return true;
        if (lower.Contains("<html") || lower.Contains("<head>") || lower.Contains("<!doctype html"))
            return true;
        return false;
    }

    private static bool HasValidTimestampCue(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            if (TimeLineRe.IsMatch(line.Trim())) return true;
        }
        return false;
    }

    private static string NormalizeSrt(string raw)
    {
        if (LooksLikeHtmlOrJson(raw) || !HasValidTimestampCue(raw)) return "";
        // Fix dot milliseconds in malformed SRTs
        var lines = raw.Replace("\r", "").Split('\n');
        var sb = new StringBuilder();
        foreach (var l in lines)
        {
            var m = TimeLineRe.Match(l.Trim());
            if (m.Success)
            {
                var h1 = m.Groups["h1"].Success ? m.Groups["h1"].Value.PadLeft(2, '0') : "00";
                var h2 = m.Groups["h2"].Success ? m.Groups["h2"].Value.PadLeft(2, '0') : "00";
                var m1 = m.Groups["m1"].Value.PadLeft(2, '0');
                var s1 = m.Groups["s1"].Value.PadLeft(2, '0');
                var ms1 = m.Groups["ms1"].Success ? m.Groups["ms1"].Value.PadRight(3, '0') : "000";
                var m2 = m.Groups["m2"].Value.PadLeft(2, '0');
                var s2 = m.Groups["s2"].Value.PadLeft(2, '0');
                var ms2 = m.Groups["ms2"].Success ? m.Groups["ms2"].Value.PadRight(3, '0') : "000";
                sb.AppendLine($"{h1}:{m1}:{s1},{ms1} --> {h2}:{m2}:{s2},{ms2}");
            }
            else sb.AppendLine(l);
        }
        return sb.ToString();
    }

    internal static string NormalizeShortLang(string raw)
    {
        var s = (raw ?? "").Trim().ToLowerInvariant();
        if (s.Length == 0) return "";
        int dash = s.IndexOfAny(['-', '_']);
        if (dash > 0) s = s[..dash];
        return s switch
        {
            "tur" or "turkish" or "türkçe" or "turkce" => "tr",
            "eng" or "english" or "ingilizce" => "en",
            "deu" or "ger" or "german" or "deutsch" => "de",
            "fra" or "fre" or "french" or "français" => "fr",
            "spa" or "spanish" or "español" => "es",
            "rus" or "russian" => "ru",
            "jpn" or "japanese" or "japonca" => "ja",
            "kor" or "korean" or "korece" => "ko",
            "ara" or "arabic" or "arapça" => "ar",
            "ita" or "italian" or "italyanca" => "it",
            "por" or "portuguese" => "pt",
            "chi" or "zho" or "chinese" => "zh",
            _ => s.Length <= 3 ? s : ""
        };
    }

    internal static string InferLangFromText(string text)
    {
        var s = (text ?? "").ToLowerInvariant();
        if (s.Contains("turkish") || s.Contains("türkçe") || s.Contains("turkce") || Regex.IsMatch(s, @"(^|[._/\-\s])(tr|tur)([._/\-\s]|$)")) return "tr";
        if (s.Contains("english") || s.Contains("ingilizce") || Regex.IsMatch(s, @"(^|[._/\-\s])(en|eng)([._/\-\s]|$)")) return "en";
        if (s.Contains("japanese") || s.Contains("japonca") || Regex.IsMatch(s, @"(^|[._/\-\s])(ja|jp|jpn)([._/\-\s]|$)")) return "ja";
        if (s.Contains("korean") || s.Contains("korece") || Regex.IsMatch(s, @"(^|[._/\-\s])(ko|kor)([._/\-\s]|$)")) return "ko";
        if (s.Contains("german") || s.Contains("deutsch") || Regex.IsMatch(s, @"(^|[._/\-\s])(de|deu|ger)([._/\-\s]|$)")) return "de";
        if (s.Contains("french") || s.Contains("français") || Regex.IsMatch(s, @"(^|[._/\-\s])(fr|fra|fre)([._/\-\s]|$)")) return "fr";
        if (s.Contains("spanish") || s.Contains("español") || Regex.IsMatch(s, @"(^|[._/\-\s])(es|spa)([._/\-\s]|$)")) return "es";
        if (s.Contains("russian") || Regex.IsMatch(s, @"(^|[._/\-\s])(ru|rus)([._/\-\s]|$)")) return "ru";
        if (s.Contains("arabic") || s.Contains("arapça") || Regex.IsMatch(s, @"(^|[._/\-\s])(ar|ara)([._/\-\s]|$)")) return "ar";
        if (s.Contains("italian") || Regex.IsMatch(s, @"(^|[._/\-\s])(it|ita)([._/\-\s]|$)")) return "it";
        if (s.Contains("portuguese") || Regex.IsMatch(s, @"(^|[._/\-\s])(pt|por)([._/\-\s]|$)")) return "pt";
        return "";
    }

    internal static string ToIso639_2(string shortLang) => shortLang switch
    {
        "tr" => "tur",
        "en" => "eng",
        "de" => "ger",
        "fr" => "fre",
        "es" => "spa",
        "ru" => "rus",
        "ja" => "jpn",
        "ar" => "ara",
        "it" => "ita",
        "pt" => "por",
        "ko" => "kor",
        "zh" => "chi",
        _ => "und"
    };

    internal static string LangDisplayName(string shortLang) => shortLang switch
    {
        "tr" => "Türkçe",
        "en" => "English",
        "de" => "Deutsch",
        "fr" => "Français",
        "es" => "Español",
        "ru" => "Русский",
        "ja" => "日本語",
        "ko" => "한국어",
        "ar" => "العربية",
        "it" => "Italiano",
        "pt" => "Português",
        _ => "Altyazı"
    };

    internal static string CleanMeta(string s) => s.Replace("\"", "").Replace("\r", "").Replace("\n", "").Trim();
}
