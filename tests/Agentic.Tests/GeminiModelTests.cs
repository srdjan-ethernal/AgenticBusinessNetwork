using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Agentic.Api.Domain;
using Agentic.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Agentic.Tests;

/// <summary>Google's side of the call: records requests and answers with what a test sets.</summary>
public sealed class FakeGemini : HttpMessageHandler
{
    public ConcurrentQueue<(string Url, string Key, JsonNode Body)> Calls { get; } = new();
    public Func<string, HttpResponseMessage> Reply { get; set; } = _ => Answer("{}");

    public static HttpResponseMessage Answer(string text, string stop = "STOP") => Json(200, new
    {
        candidates = new[] { new { finishReason = stop, content = new { parts = new object[] { new { text = "thinking…", thought = true }, new { text } } } } },
        usageMetadata = new { promptTokenCount = 1000, candidatesTokenCount = 100, thoughtsTokenCount = 100 },
    });
    public static HttpResponseMessage Json(int status, object body) => new((HttpStatusCode)status) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Calls.Enqueue((req.RequestUri!.ToString(), req.Headers.GetValues("x-goog-api-key").Single(), JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!));
        return Reply(req.RequestUri.ToString());
    }
}

public sealed class GeminiModelTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), "agentic-gemini-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly FakeGemini _google = new();
    private WebApplicationFactory<Program>? _factory;

    private WebApplicationFactory<Program> Start(bool paid = false) => _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Development");
        b.UseSetting("ConnectionStrings:Default", "Data Source=" + _dbPath);
        b.UseSetting("Seed:Demo", "true");
        b.UseSetting("GEMINI_API_KEY", "test-key");
        b.UseSetting("GEMINI_PAID", paid ? "true" : "false");
        b.UseSetting("Ai:PollMs", "3600000");
        b.ConfigureTestServices(s => s.AddHttpClient(GeminiAgentModel.HttpName).ConfigurePrimaryHttpMessageHandler(() => _google));
    });

    public void Dispose()
    {
        _factory?.Dispose();
        ApiFactory.Release(_dbPath);
        foreach (var f in new[] { _dbPath, _dbPath + "-shm", _dbPath + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }

    private static BriefInput Input(string text) => new("Maya Okafor", "Investor", "investor", ["Inference"], "medium", 50, "", [], [],
        "Ana Petrović", null, true, 0, "sales", text, "", "reply", null, null, null, [], [], text);

    private const string Verdict = """{"decision":"ask","why":"No price.","question":"What does it cost?","reason":"unclear"}""";

    [Fact]
    public async Task Free_plan_decides_masks_contacts_and_costs_nothing()
    {
        var f = Start();
        _google.Reply = _ => FakeGemini.Answer(Verdict);
        var model = f.Services.GetRequiredService<IAgentModel>();
        Assert.True(model.SharesData);

        var v = await model.Decide(Input("400 sets for €12,000 by 01-05-2027. Call +381 64 123 4567 or ana@linen.example."), "Ask for the price", "maya-okafor", default);
        Assert.Equal(new AgentVerdict("ask", "No price.", "What does it cost?", "unclear"), v);

        var (url, key, body) = Assert.Single(_google.Calls);
        Assert.EndsWith("/v1beta/models/gemini-3.8-flash:generateContent", url);
        Assert.DoesNotContain("test-key", url);
        Assert.Equal("test-key", key);
        Assert.Equal("application/json", (string?)body["generationConfig"]!["responseMimeType"]);
        Assert.Equal("LOW", (string?)body["generationConfig"]!["thinkingConfig"]!["thinkingLevel"]);
        Assert.Equal("object", (string?)body["generationConfig"]!["responseJsonSchema"]!["type"]);
        var sent = (string)body["contents"]![0]!["parts"]![0]!["text"]!;
        Assert.Contains("400 sets for €12,000 by 01-05-2027. Call [phone] or [email].", sent);
        Assert.Contains("Ask for the price", sent);

        using var scope = f.Services.CreateScope();
        var use = Assert.Single(scope.ServiceProvider.GetRequiredService<AgenticDb>().AiUsage);
        Assert.Equal(("gemini-3.8-flash", 1000, 200, 0m), (use.Model, use.InputTokens, use.OutputTokens, use.CostUsd));
    }

    [Fact]
    public async Task At_the_limit_the_next_model_is_asked_and_then_the_rules_decide()
    {
        var model = Start().Services.GetRequiredService<IAgentModel>();
        _google.Reply = url => url.Contains("3.8") ? FakeGemini.Json(429, new { error = new { message = "quota" } }) : FakeGemini.Answer(Verdict);
        Assert.Equal("ask", (await model.Decide(Input("Hello"), "", "maya-okafor", default))!.Decision);
        Assert.Contains("gemini-3.5-flash-lite", _google.Calls.Last().Url);

        _google.Reply = _ => FakeGemini.Json(429, new { error = new { message = "quota" } });
        Assert.Null(await model.Decide(Input("Hello"), "", "maya-okafor", default));
    }

    [Fact]
    public async Task Blocked_cut_off_broken_and_refused_answers_leave_it_to_the_rules()
    {
        var model = Start().Services.GetRequiredService<IAgentModel>();
        foreach (var reply in new Func<HttpResponseMessage>[]
        {
            () => FakeGemini.Json(200, new { promptFeedback = new { blockReason = "SAFETY" } }),
            () => FakeGemini.Answer("{\"decision\":", "MAX_TOKENS"),
            () => FakeGemini.Answer("not json"),
            () => FakeGemini.Json(400, new { error = new { message = "API key not valid." } }),
            () => throw new HttpRequestException("no network"),
            () => throw new TaskCanceledException("timeout"),
        })
        {
            _google.Reply = _ => reply();
            Assert.Null(await model.Decide(Input("Hello"), "", "maya-okafor", default));
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Applications_leave_only_on_the_paid_plan_and_the_policy_says_which_it_is(bool paid)
    {
        var f = Start(paid);
        _google.Reply = _ => FakeGemini.Answer("""{"bullets":["Five years of sales."],"questions":["Why us?"]}""");
        var model = f.Services.GetRequiredService<IAgentModel>();
        var brief = await model.Application(new ApplicationInput("Sales", "Sell", "ana@linen.example", "", []), "acme", default);
        Assert.Equal(paid, brief is not null);
        Assert.Equal(paid ? 1 : 0, _google.Calls.Count);
        if (paid) Assert.Contains("ana@linen.example", _google.Calls.Single().Body.ToJsonString());

        var c = f.CreateClient();
        var page = await c.GetStringAsync("/privacy");
        Assert.Contains("Google’s Gemini", page);
        Assert.DoesNotContain("Anthropic", page);
        Assert.DoesNotContain("{{", page);
        Assert.Equal(!paid, page.Contains("people at Google may read them"));
        Assert.Equal(!paid, (bool)(await c.GetFromJsonAsync<JsonNode>("/api/health"))!["aiShares"]!);
    }

    [Theory]
    [InlineData("064/123-4567", "[phone]")]
    [InlineData("064 12 34 567", "[phone]")]
    [InlineData("0641234567", "[phone]")]
    [InlineData("0038164 1234567", "[phone]")]
    [InlineData("€12,000 for 400 sets, 2027-05-01, 01.05.2027, 10:30", "€12,000 for 400 sets, 2027-05-01, 01.05.2027, 10:30")]
    [InlineData("order 2026-000123, 1 200 000 000 RSD", "order 2026-000123, 1 200 000 000 RSD")]
    public void Masks_phones_but_not_amounts_and_dates(string text, string expected) => Assert.Equal(expected, GeminiAgentModel.Mask(text));
}
