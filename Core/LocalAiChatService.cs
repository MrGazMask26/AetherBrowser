using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public record AiChatMessage(string Role, string Content);

public record AiToolAction(string Action, string Target);

public class AiChatSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = "Yeni Sohbet";
    public string UpdatedAt { get; set; } = DateTime.Now.ToString("dd.MM HH:mm");
    public string Provider { get; set; } = "gemini";
    public string Model { get; set; } = "";
    public List<AiChatMessage> Messages { get; set; } = [];
}

/// <summary>
/// Aether v2.24.0 Online AI Chat &amp; Encrypted Session Engine:
/// - Google Gemini 2.5 Flash / Pro native SSE streaming
/// - Groq Cloud (Llama 3.3 70B) native SSE streaming
/// - OpenAI / OpenRouter / DeepSeek / LM Studio compatible SSE streaming
/// - Optional Ollama local server (/api/chat)
/// </summary>
public static class LocalAiChatService
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMinutes(10) };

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

    public static async Task<List<string>> ProbeOpenAiCompatModelsAsync()
    {
        var baseUrl = (App.Settings.Data.AiCustomBaseUrl ?? "https://openrouter.ai/api/v1").Trim().TrimEnd('/');
        var apiKey = LockSecurityCrypto.UnprotectSecret(App.Settings.Data.AiCustomKey);
        if (string.IsNullOrWhiteSpace(baseUrl)) return [];
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models");
            if (!string.IsNullOrWhiteSpace(apiKey))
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
                    if (!string.IsNullOrWhiteSpace(id)) list.Add(id);
                }
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToList();
        }
        catch { return []; }
    }

    // Encrypted Persistent Chat Sessions (AES-256-GCM + Windows DPAPI via LocalDataCrypto)
    private static string GetSessionsPath() => Path.Combine(App.Settings.ProfileDir, "ai_chats.json");

    public static List<AiChatSession> LoadSessions()
    {
        try
        {
            var p = GetSessionsPath();
            if (!File.Exists(p)) return [];
            var json = LocalDataCrypto.ReadDecryptedText(p, out bool wasPlain);
            var list = JsonSerializer.Deserialize<List<AiChatSession>>(json) ?? [];
            if (wasPlain && list.Count > 0) SaveSessions(list);
            return list;
        }
        catch (Exception ex)
        {
            try
            {
                var path = GetSessionsPath();
                if (File.Exists(path) && LocalDataCrypto.IsEncryptedText(File.ReadAllText(path, Encoding.UTF8)))
                    throw new InvalidOperationException("Şifreli Aether AI sohbetleri açılamadı; dosyanın korunması için sohbet yükleme durduruldu.", ex);
            }
            catch (InvalidOperationException) { throw; }
            catch { }
            return [];
        }
    }

    public static void SaveSessions(List<AiChatSession> sessions)
    {
        try
        {
            var trimmed = sessions.Take(40).ToList();
            LocalDataCrypto.WriteEncryptedTextAtomic(
                GetSessionsPath(),
                JsonSerializer.Serialize(trimmed, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public static string BuildAgentSystemPrompt(string? pageTitle, string? pageUrl, string? pageText, string? persona = null, string? customSystemPrompt = null, string? attachedContext = null, bool compactForLocalCpu = false)
    {
        var sb = new StringBuilder();
        if (compactForLocalCpu)
        {
            sb.AppendLine("Sen Aether tarayıcısının hızlı ve bilgili Türkçe yapay zeka asistanısın. Net, doğru ve doğal cevap ver.");
        }
        else
        {
            sb.AppendLine("Sen Aether masaüstü web tarayıcısının gömülü yapay zeka asistanısın. Kullanıcıyla doğal, akıcı, bilgili ve net bir Türkçe ile sohbet et (kullanıcı İngilizce veya başka bir dilde yazarsa o dilde cevap ver).");
        }

        var personaInstr = (persona ?? App.Settings.Data.AiPersona ?? "default").ToLowerInvariant() switch
        {
            "coder" => "Rol: Yazılım Mühendisi. Temiz ve çalışır kod örneklerini ```dil kod bloklarında ver.",
            "researcher" => "Rol: Araştırmacı. Bilgileri maddeler ve net çıkarımlarla sun.",
            "translator" => "Rol: Çevirmen. Doğal ve akıcı çeviri yap.",
            "concise" => "Rol: Kısa & Net Asistan. En fazla 3-5 maddede özet cevap ver.",
            _ => ""
        };
        if (!string.IsNullOrEmpty(personaInstr)) sb.AppendLine(personaInstr);

        var extraSys = !string.IsNullOrWhiteSpace(customSystemPrompt) ? customSystemPrompt : App.Settings.Data.AiSystemPrompt;
        if (!string.IsNullOrWhiteSpace(extraSys))
            sb.AppendLine("Talimat: " + extraSys.Trim());

        if (!compactForLocalCpu)
        {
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
        }

        int maxPageChars = compactForLocalCpu ? 1800 : 5500;
        int maxAttachChars = compactForLocalCpu ? 2800 : 8000;
        if (!string.IsNullOrWhiteSpace(pageText))
        {
            sb.AppendLine($"\nAktif Sekme: {pageTitle} ({pageUrl})");
            sb.AppendLine("Sayfa İçeriği:");
            sb.AppendLine(pageText.Length > maxPageChars ? pageText[..maxPageChars] : pageText);
        }
        if (!string.IsNullOrWhiteSpace(attachedContext))
        {
            sb.AppendLine("\nEkli Dosya:");
            sb.AppendLine(attachedContext.Length > maxAttachChars ? attachedContext[..maxAttachChars] : attachedContext);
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
        return (provider ?? "gemini").ToLowerInvariant() switch
        {
            "gemini" => StreamGeminiAsync(model, messages, onToken, ct),
            "groq" => StreamGroqAsync(model, messages, onToken, ct),
            "openai_compat" => StreamOpenAiCompatAsync(model, messages, onToken, ct),
            _ => StreamOllamaAsync(model, messages, onToken, ct)
        };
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
                generationConfig = new { temperature = Math.Clamp(App.Settings.Data.AiTemperature, 0.0, 1.5) },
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
            try
            {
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
            }
            catch (OperationCanceledException) { }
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
                temperature = Math.Clamp(App.Settings.Data.AiTemperature, 0.0, 1.5),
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
            try
            {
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
            }
            catch (OperationCanceledException) { }
            return (true, full.ToString(), "");
        }
        catch (OperationCanceledException) { return (true, "", ""); }
        catch (Exception ex) { return (false, "", ex.Message); }
    }

    // 3b. OpenAI / OpenRouter / DeepSeek / LM Studio (Universal OpenAI-compatible SSE Streaming)
    private static async Task<(bool Ok, string FullText, string Error)> StreamOpenAiCompatAsync(
        string model, List<AiChatMessage> messages, Action<string> onToken, CancellationToken ct)
    {
        var baseUrl = (App.Settings.Data.AiCustomBaseUrl ?? "https://openrouter.ai/api/v1").Trim().TrimEnd('/');
        var apiKey = LockSecurityCrypto.UnprotectSecret(App.Settings.Data.AiCustomKey);
        bool isLocal = baseUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) || baseUrl.Contains("127.0.0.1");
        if (!isLocal && string.IsNullOrWhiteSpace(apiKey))
            return (false, "", $"API anahtarı girilmedi ({baseUrl}). Üstteki 'API / Endpoint' butonundan OpenAI, OpenRouter, DeepSeek veya yerel LM Studio (http://localhost:1234/v1) ayarını yapabilirsin.");

        try
        {
            var m = string.IsNullOrWhiteSpace(model) ? "openai/gpt-4o-mini" : model.Trim();
            var payload = JsonSerializer.Serialize(new
            {
                model = m,
                stream = true,
                temperature = Math.Clamp(App.Settings.Data.AiTemperature, 0.0, 1.5),
                messages = messages.Select(x => new { role = x.Role, content = x.Content }).ToArray()
            });

            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/chat/completions")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            if (baseUrl.Contains("openrouter.ai", StringComparison.OrdinalIgnoreCase))
                req.Headers.TryAddWithoutValidation("X-Title", "Aether Browser AI Studio");

            using var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                return (false, "", $"OpenAI/Custom HTTP {(int)resp.StatusCode} ({m}): {err}");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var full = new StringBuilder();
            try
            {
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
            }
            catch (OperationCanceledException) { }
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
