using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LLama;
using LLama.Common;

namespace AetherV2.Core;

public record AiChatMessage(string Role, string Content);

public record AiToolAction(string Action, string Target);

/// <summary>
/// Aether v2.15.0 Unified Built-in AI Engine:
/// 1) Embedded LLamaSharp (llama.cpp) + Qwen 2.5 GGUF — 100% built-in, zero Ollama install, unloads on close!
/// 2) Google Gemini 2.5 Flash / Pro native SSE streaming API
/// 3) Groq Cloud (Llama 3.3 70B Versatile) native OpenAI-compatible SSE streaming API
/// 4) Optional Ollama local server (/api/chat)
/// All 4 providers share full multi-turn conversation history + Aether Browser Agent [ACTION:...] tool-calling.
/// </summary>
public static class LocalAiChatService
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMinutes(15) };
    private static readonly SemaphoreSlim EmbeddedLock = new(1, 1);
    private static LLamaWeights? _loadedWeights;
    private static ModelParams? _loadedParams;
    private static string _loadedModelPath = "";

    public static string GetEmbeddedModelsDir()
    {
        var dir = Path.Combine(App.Settings.ProfileDir, "ai_models");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static (string FileName, string DownloadUrl, string DisplayLabel) GetEmbeddedModelInfo(string? key) =>
        (key ?? "qwen2.5-3b").ToLowerInvariant() switch
        {
            "qwen2.5-1.5b" => (
                "qwen2.5-1.5b-instruct-q4_k_m.gguf",
                "https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf",
                "Qwen 2.5 1.5B (1.04 GB • Çok Hızlı)"),
            _ => (
                "qwen2.5-3b-instruct-q4_k_m.gguf",
                "https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf",
                "Qwen 2.5 3B (1.96 GB • Yüksek Türkçe Zeka)")
        };

    public static string GetEmbeddedModelPath(string? key = null) =>
        Path.Combine(GetEmbeddedModelsDir(), GetEmbeddedModelInfo(key ?? App.Settings.Data.AiEmbeddedModel).FileName);

    public static bool IsEmbeddedModelReady(string? key = null)
    {
        var p = GetEmbeddedModelPath(key);
        return File.Exists(p) && new FileInfo(p).Length > 100 * 1024 * 1024;
    }

    public static async Task<(bool Ok, string Message)> DownloadEmbeddedModelAsync(
        string modelKey, Action<int, string>? onProgress = null, CancellationToken ct = default)
    {
        var (fileName, url, _) = GetEmbeddedModelInfo(modelKey);
        var dest = Path.Combine(GetEmbeddedModelsDir(), fileName);
        var tmp = dest + ".part";
        try
        {
            onProgress?.Invoke(0, $"{fileName} indiriliyor...");
            using var resp = await SharedHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using (var fs = File.Create(tmp))
            {
                var buf = new byte[131072];
                long read = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    read += n;
                    int pct = total > 0 ? Math.Clamp((int)(read * 100 / total), 0, 99) : 0;
                    onProgress?.Invoke(pct, $"İndiriliyor %{pct} ({read / (1024.0 * 1024.0):0} / {total / (1024.0 * 1024.0):0} MB)");
                }
            }
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(tmp, dest);
            onProgress?.Invoke(100, "Gömülü Qwen 2.5 modeli hazır!");
            App.ActivityLog.Log("AI", "SUCCESS", $"Gömülü GGUF modeli indirildi: {fileName}");
            return (true, $"{fileName} başarıyla indirildi.");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            return (false, ex.Message);
        }
    }

    public static void UnloadEmbeddedModel()
    {
        if (!EmbeddedLock.Wait(500)) return;
        try
        {
            _loadedWeights?.Dispose();
            _loadedWeights = null;
            _loadedParams = null;
            _loadedModelPath = "";
        }
        catch { }
        finally { EmbeddedLock.Release(); }
    }

    public static string GetOllamaBaseUrl()
    {
        var ep = (App.Settings.Data.AiEndpoint ?? "").Trim();
        if (string.IsNullOrWhiteSpace(ep)) return "http://localhost:11434";
        int idx = ep.IndexOf("/api/", StringComparison.OrdinalIgnoreCase);
        return idx > 0 ? ep[..idx].TrimEnd('/') : ep.TrimEnd('/');
    }

    public static async Task<(bool Online, List<string> Models)> ProbeOllamaModelsAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var resp = await SharedHttp.GetAsync(GetOllamaBaseUrl() + "/api/tags", cts.Token);
            if (!resp.IsSuccessStatusCode) return (false, []);
            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            var list = new List<string>();
            if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in arr.EnumerateArray())
                    if (m.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString()))
                        list.Add(n.GetString()!);
            }
            return (true, list);
        }
        catch { return (false, []); }
    }

    public static async Task<List<string>> ProbeGeminiModelsAsync()
    {
        var apiKey = LockSecurityCrypto.UnprotectSecret(App.Settings.Data.AiGeminiKey);
        if (string.IsNullOrWhiteSpace(apiKey)) return [];
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var resp = await SharedHttp.GetAsync(
                $"https://generativelanguage.googleapis.com/v1beta/models?key={Uri.EscapeDataString(apiKey)}", cts.Token);
            if (!resp.IsSuccessStatusCode) return [];
            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            var list = new List<string>();
            if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in arr.EnumerateArray())
                {
                    var name = m.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    if (name.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) name = name[7..];
                    if (string.IsNullOrWhiteSpace(name) || !name.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("embedding", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("aqa", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("imagen", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("tts", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("image", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool supportsGen = false;
                    if (m.TryGetProperty("supportedGenerationMethods", out var meths) && meths.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var sm in meths.EnumerateArray())
                            if (string.Equals(sm.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
                                supportsGen = true;
                    }
                    if (supportsGen) list.Add(name);
                }
            }
            // Prefer latest flash / pro models first
            return list
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(x => x.Contains("flash", StringComparison.OrdinalIgnoreCase) && !x.Contains("lite", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => x, StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToList();
        }
        catch { return []; }
    }

    public static async Task<List<string>> ProbeGroqModelsAsync()
    {
        var apiKey = LockSecurityCrypto.UnprotectSecret(App.Settings.Data.AiGroqKey);
        if (string.IsNullOrWhiteSpace(apiKey)) return [];
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.groq.com/openai/v1/models");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var resp = await SharedHttp.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return [];
            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            var list = new List<string>();
            if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in arr.EnumerateArray())
                {
                    var id = m.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                    if (string.IsNullOrWhiteSpace(id) || id.Contains("whisper", StringComparison.OrdinalIgnoreCase) || id.Contains("guard", StringComparison.OrdinalIgnoreCase))
                        continue;
                    list.Add(id);
                }
            }
            return list.OrderByDescending(x => x.Contains("70b", StringComparison.OrdinalIgnoreCase)).Take(20).ToList();
        }
        catch { return []; }
    }

    public static string BuildAgentSystemPrompt(string? pageTitle, string? pageUrl, string? pageText)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sen Aether masaüstü web tarayıcısının gömülü yapay zeka asistanısın. Kullanıcıyla doğal, akıcı, bilgili ve net bir Türkçe ile sohbet et (kullanıcı İngilizce yazarsa İngilizce cevap ver).");
        sb.AppendLine("Kullanıcı bir site açmanı, YouTube videosu oynatmanı, arama yapmanı, War Thunder indirim/etkinliklerini kontrol etmeni veya tarayıcıyı kontrol etmeni isterse, cevabının sonuna şu formatta tek satırlık aksiyon etiketi ekleyebilirsin:");
        sb.AppendLine("- Site açmak için: [ACTION:open_url|https://...]");
        sb.AppendLine("- Doğrudan YouTube videosu açmak için: [ACTION:youtube_play|arama kelimesi]");
        sb.AppendLine("- Rastgele YouTube videosu açmak için: [ACTION:youtube_random|arama kelimesi]");
        sb.AppendLine("- Web'de aramak için: [ACTION:search|arama kelimesi]");
        sb.AppendLine("- War Thunder canlı indirimlerini getirmek için: [ACTION:wt_sales|]");
        sb.AppendLine("- War Thunder etkinliklerini getirmek için: [ACTION:wt_events|]");
        sb.AppendLine("- Tarayıcı komutu için: [ACTION:browser_cmd|new_tab|close_tab|translate|pip|frame_capture|split_view|force_dark|task_manager|clipboard_history|settings|book_reader|sleep_bg]");
        sb.AppendLine("Bilinen önemli adresler: Gaijin Market = https://trade.gaijin.net/ , Gaijin Mağaza = https://store.gaijin.net/ , YouTube = https://www.youtube.com , Twitch = https://www.twitch.tv .");
        sb.AppendLine("Normal sohbet ve bilgi sorularında aksiyon etiketi KULLANMA, doğrudan gelişmiş bir yapay zeka gibi kapsamlı cevap ver.");

        if (!string.IsNullOrWhiteSpace(pageText))
        {
            sb.AppendLine($"\nAktif Sekme: {pageTitle} ({pageUrl})");
            sb.AppendLine("Sayfa İçeriği (özet bağlam):");
            sb.AppendLine(pageText.Length > 4000 ? pageText[..4000] : pageText);
        }
        return sb.ToString();
    }

    public static Task<(bool Ok, string FullText, string Error)> StreamUnifiedChatAsync(
        string provider,
        string model,
        List<AiChatMessage> messages,
        Action<string> onToken,
        CancellationToken ct)
    {
        return (provider ?? "embedded").ToLowerInvariant() switch
        {
            "embedded" => StreamEmbeddedLlamaAsync(model, messages, onToken, ct),
            "gemini" => StreamGeminiAsync(model, messages, onToken, ct),
            "groq" => StreamGroqAsync(model, messages, onToken, ct),
            _ => StreamOllamaAsync(model, messages, onToken, ct)
        };
    }

    // 1. Embedded LLamaSharp (Qwen 2.5 GGUF — 100% Offline, Zero Ollama!)
    private static async Task<(bool Ok, string FullText, string Error)> StreamEmbeddedLlamaAsync(
        string modelKey, List<AiChatMessage> messages, Action<string> onToken, CancellationToken ct)
    {
        var path = GetEmbeddedModelPath(modelKey);
        if (!IsEmbeddedModelReady(modelKey))
            return (false, "", "Gömülü Qwen 2.5 modeli henüz indirilmedi. Üst çubuktaki 'Modeli İndir' butonuna tıklayarak tek tıkla kurabilirsin.");

        await EmbeddedLock.WaitAsync(ct);
        try
        {
            if (_loadedWeights == null || !string.Equals(_loadedModelPath, path, StringComparison.OrdinalIgnoreCase))
            {
                _loadedWeights?.Dispose();
                int threads = Math.Clamp(Environment.ProcessorCount - 2, 2, 12);
                _loadedParams = new ModelParams(path)
                {
                    ContextSize = 4096,
                    GpuLayerCount = 0,
                    Threads = threads,
                    BatchThreads = threads
                };
                _loadedWeights = await Task.Run(() => LLamaWeights.LoadFromFile(_loadedParams), ct);
                _loadedModelPath = path;
            }

            // Format conversation using Qwen2.5 ChatML template
            var promptSb = new StringBuilder();
            foreach (var m in messages)
            {
                promptSb.Append("<|im_start|>").Append(m.Role).Append('\n')
                        .Append(m.Content).Append("<|im_end|>\n");
            }
            promptSb.Append("<|im_start|>assistant\n");

            var executor = new StatelessExecutor(_loadedWeights, _loadedParams!);
            var infParams = new InferenceParams
            {
                MaxTokens = 1024,
                AntiPrompts = ["<|im_end|>", "<|endoftext|>", "<|im_start|>"]
            };

            var full = new StringBuilder();
            await foreach (var tok in executor.InferAsync(promptSb.ToString(), infParams, ct))
            {
                if (string.IsNullOrEmpty(tok)) continue;
                full.Append(tok);
                onToken(tok);
            }
            return (true, full.ToString(), "");
        }
        catch (OperationCanceledException) { return (true, "", ""); }
        catch (Exception ex) { return (false, "", $"Gömülü AI hatası: {ex.Message}"); }
        finally { EmbeddedLock.Release(); }
    }

    // 2. Google Gemini Native SSE Streaming (with automatic live model fallback on 404/deprecated model!)
    private static async Task<(bool Ok, string FullText, string Error)> StreamGeminiAsync(
        string model, List<AiChatMessage> messages, Action<string> onToken, CancellationToken ct)
    {
        var apiKey = LockSecurityCrypto.UnprotectSecret(App.Settings.Data.AiGeminiKey);
        if (string.IsNullOrWhiteSpace(apiKey))
            return (false, "", "Gemini API anahtarı girilmedi. Üstteki 'API Anahtarı' butonundan ücretsiz Google AI Studio anahtarını (aistudio.google.com) ekleyebilirsin.");

        var m = string.IsNullOrWhiteSpace(model) ? "gemini-2.5-flash" : model.Trim();
        var res = await StreamGeminiSingleAttemptAsync(apiKey, m, messages, onToken, ct);
        if (!res.Ok && (res.Error.Contains("HTTP 404") || res.Error.Contains("not found", StringComparison.OrdinalIgnoreCase) || res.Error.Contains("no longer available", StringComparison.OrdinalIgnoreCase)))
        {
            var liveModels = await ProbeGeminiModelsAsync();
            var fallback = liveModels.FirstOrDefault(x => !x.Equals(m, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(fallback))
            {
                App.Settings.Data.AiModel = fallback;
                App.Settings.Save();
                return await StreamGeminiSingleAttemptAsync(apiKey, fallback, messages, onToken, ct);
            }
        }
        return res;
    }

    private static async Task<(bool Ok, string FullText, string Error)> StreamGeminiSingleAttemptAsync(
        string apiKey, string m, List<AiChatMessage> messages, Action<string> onToken, CancellationToken ct)
    {
        try
        {
            var sysText = messages.FirstOrDefault(x => x.Role == "system")?.Content ?? "";
            var contents = messages
                .Where(x => x.Role != "system")
                .Select(x => new
                {
                    role = x.Role == "assistant" ? "model" : "user",
                    parts = new[] { new { text = x.Content } }
                })
                .ToArray();

            var bodyObj = new
            {
                systemInstruction = new { parts = new[] { new { text = sysText } } },
                contents
            };

            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(m)}:streamGenerateContent?alt=sse&key={Uri.EscapeDataString(apiKey)}";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(bodyObj), Encoding.UTF8, "application/json")
            };
            using var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                return (false, "", $"Gemini HTTP {(int)resp.StatusCode} ({m}): {err}");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var full = new StringBuilder();
            while (!reader.EndOfStream && !ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:")) continue;
                var json = line[5..].Trim();
                if (json == "[DONE]") break;
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var cands = doc.RootElement.GetProperty("candidates");
                    if (cands.GetArrayLength() > 0)
                    {
                        var parts = cands[0].GetProperty("content").GetProperty("parts");
                        foreach (var p in parts.EnumerateArray())
                        {
                            if (p.TryGetProperty("text", out var tEl))
                            {
                                var tok = tEl.GetString() ?? "";
                                if (!string.IsNullOrEmpty(tok))
                                {
                                    full.Append(tok);
                                    onToken(tok);
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return (true, full.ToString(), "");
        }
        catch (OperationCanceledException) { return (true, "", ""); }
        catch (Exception ex) { return (false, "", ex.Message); }
    }

    // 3. Groq Cloud (Llama 3.3 70B Versatile — 500+ tok/s OpenAI-compatible SSE Streaming)
    private static async Task<(bool Ok, string FullText, string Error)> StreamGroqAsync(
        string model, List<AiChatMessage> messages, Action<string> onToken, CancellationToken ct)
    {
        var apiKey = LockSecurityCrypto.UnprotectSecret(App.Settings.Data.AiGroqKey);
        if (string.IsNullOrWhiteSpace(apiKey))
            return (false, "", "Groq API anahtarı girilmedi. Üstteki 'API Anahtarı' butonundan ücretsiz Groq anahtarını (console.groq.com) ekleyebilirsin.");

        try
        {
            var m = string.IsNullOrWhiteSpace(model) ? "llama-3.3-70b-versatile" : model.Trim();
            var payload = JsonSerializer.Serialize(new
            {
                model = m,
                stream = true,
                messages = messages.Select(x => new { role = x.Role, content = x.Content }).ToArray()
            });

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.groq.com/openai/v1/chat/completions")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                return (false, "", $"Groq HTTP {(int)resp.StatusCode}: {err}");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var full = new StringBuilder();
            while (!reader.EndOfStream && !ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:")) continue;
                var json = line[5..].Trim();
                if (json == "[DONE]") break;
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var choices = doc.RootElement.GetProperty("choices");
                    if (choices.GetArrayLength() > 0 &&
                        choices[0].TryGetProperty("delta", out var delta) &&
                        delta.TryGetProperty("content", out var cEl))
                    {
                        var tok = cEl.GetString() ?? "";
                        if (!string.IsNullOrEmpty(tok))
                        {
                            full.Append(tok);
                            onToken(tok);
                        }
                    }
                }
                catch { }
            }
            return (true, full.ToString(), "");
        }
        catch (OperationCanceledException) { return (true, "", ""); }
        catch (Exception ex) { return (false, "", ex.Message); }
    }

    // 4. Optional Local Ollama (/api/chat)
    private static async Task<(bool Ok, string FullText, string Error)> StreamOllamaAsync(
        string model, List<AiChatMessage> messages, Action<string> onToken, CancellationToken ct)
    {
        try
        {
            var chatUrl = GetOllamaBaseUrl() + "/api/chat";
            var payload = JsonSerializer.Serialize(new
            {
                model = string.IsNullOrWhiteSpace(model) ? "llama3.2" : model.Trim(),
                stream = true,
                messages = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray()
            });

            using var req = new HttpRequestMessage(HttpMethod.Post, chatUrl)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            using var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync(ct);
                return (false, "", $"Ollama HTTP {(int)resp.StatusCode}: {errBody}");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var full = new StringBuilder();

            while (!reader.EndOfStream && !ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (doc.RootElement.TryGetProperty("message", out var msgEl) &&
                        msgEl.TryGetProperty("content", out var contentEl))
                    {
                        var tok = contentEl.GetString() ?? "";
                        if (!string.IsNullOrEmpty(tok))
                        {
                            full.Append(tok);
                            onToken(tok);
                        }
                    }
                    if (doc.RootElement.TryGetProperty("done", out var doneEl) && doneEl.GetBoolean())
                        break;
                }
                catch { }
            }
            return (true, full.ToString(), "");
        }
        catch (OperationCanceledException) { return (true, "", ""); }
        catch (Exception ex) { return (false, "", ex.Message); }
    }

    public static (string CleanReply, List<AiToolAction> Actions) ExtractToolActions(string reply)
    {
        var actions = new List<AiToolAction>();
        var re = new Regex(@"\[ACTION:([a-z_]+)\|([^\]]*)\]", RegexOptions.IgnoreCase);
        var clean = re.Replace(reply, m =>
        {
            actions.Add(new AiToolAction(m.Groups[1].Value.Trim().ToLowerInvariant(), m.Groups[2].Value.Trim()));
            return "";
        }).Trim();
        return (clean, actions);
    }
}
