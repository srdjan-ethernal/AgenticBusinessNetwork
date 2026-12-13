using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Agentic.Api.Domain;

namespace Agentic.Api.Services;

/// <summary>Google's Gemini over REST. <c>GEMINI_MODEL</c> may list several models; each has its own free quota, so the next
/// one is asked when a model is at its limit. <c>GEMINI_PAID=true</c> says billing is on for the key's project.
///
/// On the free plan Google may use what it is sent to improve its products, and people may read it. So there emails and
/// phone numbers are masked first, and job applications are never sent.</summary>
public sealed partial class GeminiAgentModel(IConfiguration config, IServiceScopeFactory scopes, Catalog catalog, IHttpClientFactory http, ILogger<GeminiAgentModel> log)
    : StructuredAgentModel(config, scopes, catalog, log)
{
    public const string HttpName = "gemini";
    private const string Url = "https://generativelanguage.googleapis.com/v1beta/models/";

    private readonly string _key = config["GEMINI_API_KEY"] ?? "";
    private readonly bool _paid = config.GetValue("GEMINI_PAID", false);
    private readonly string[] _models = (config["GEMINI_MODEL"] is { Length: > 0 } m ? m : "gemini-3.8-flash,gemini-3.5-flash-lite")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public override string Name => _models[0];
    public override bool SharesData => !_paid;

    // USD per million tokens (input, output), paid plan, from 1 January 2027.
    private static readonly Dictionary<string, (decimal In, decimal Out)> Prices = new()
    {
        ["gemini-3.8-flash"] = (1.5m, 7.5m),
        ["gemini-3.6-flash"] = (1.5m, 7.5m),
        ["gemini-3.5-flash-lite"] = (0.3m, 2.5m),
    };

    public override Task<ApplicationBrief?> Application(ApplicationInput i, string companyId, CancellationToken ct) =>
        _paid ? base.Application(i, companyId, ct) : Task.FromResult<ApplicationBrief?>(null);

    protected override async Task<Answer?> Send(string source, string system, string user, Dictionary<string, JsonElement> schema, string effort, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            systemInstruction = new { parts = new[] { new { text = system } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = _paid ? user : Mask(user) } } } },
            generationConfig = new
            {
                maxOutputTokens = 16000,
                responseMimeType = "application/json",
                responseJsonSchema = schema,
                thinkingConfig = new { thinkingLevel = effort.ToUpperInvariant() },
            },
        });
        foreach (var model in _models)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, Url + Uri.EscapeDataString(model) + ":generateContent")
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("x-goog-api-key", _key);
            using var res = await http.CreateClient(HttpName).SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (res.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                log.LogWarning("{Model} is at its limit or busy ({Status}) for {Source}", model, (int)res.StatusCode, source);
                continue;
            }
            if (!res.IsSuccessStatusCode)
            {
                // The error text names the field or the key problem; it never repeats the key or the message.
                log.LogError("{Model} answered {Status} for {Source}: {Error}", model, (int)res.StatusCode, source, ErrorOf(text));
                return null;
            }
            return Read(model, source, text);
        }
        return null;
    }

    private Answer Read(string model, string source, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        int Count(string k) => root.TryGetProperty("usageMetadata", out var u) && u.TryGetProperty(k, out var v) ? v.GetInt32() : 0;
        int input = Count("promptTokenCount"), output = Count("candidatesTokenCount") + Count("thoughtsTokenCount");
        var cost = _paid ? Price(Prices.GetValueOrDefault(model, (1.5m, 7.5m)), input, output) : 0m;

        // A blocked prompt has no candidates; a blocked or cut-off answer stops with something other than STOP.
        var first = root.TryGetProperty("candidates", out var c) && c.GetArrayLength() > 0 ? c[0] : default;
        var stop = first.ValueKind == JsonValueKind.Object && first.TryGetProperty("finishReason", out var f) ? f.GetString() : "no answer";
        if (stop != "STOP" || !first.TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts))
        {
            log.LogWarning("{Model} stopped with {Stop} for {Source}", model, stop, source);
            return new Answer(model, null, input, output, cost);
        }
        var answer = string.Concat(parts.EnumerateArray()
            .Where(p => !(p.TryGetProperty("thought", out var t) && t.ValueKind == JsonValueKind.True))
            .Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : ""));
        return new Answer(model, answer, input, output, cost);
    }

    private static string ErrorOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement.GetProperty("error").GetProperty("message").GetString() ?? "";
            return m.Length > 300 ? m[..300] : m;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return "no details"; }
    }

    /// <summary>Hides emails and phone numbers. Amounts, dates and quantities stay: the decision needs them.</summary>
    public static string Mask(string s) => Phone().Replace(Email().Replace(s, "[email]"), "[phone]");

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex Email();
    // International (+381 64 123 4567, 00381…) or local with a leading zero (064/123-4567, 064 12 34 567, 0641234567).
    [GeneratedRegex(@"(?<![\w.,])(?:(?:\+|00)\d(?:[ ()./-]{0,2}\d){7,13}|0\d{1,2}[ /-]\d{3}[ -]?\d{2,4}(?:[ -]?\d{2,4})?|0\d{2}[ /-]\d(?:[ -]?\d){5,7}|0\d{8,10})(?!\w)")]
    private static partial Regex Phone();
}
