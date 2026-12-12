using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Agentic.Tests;

/// <summary>The mail-capturing server with moderators. One server per test class, so each email is sent once.</summary>
public sealed class ModeratedFactory : IDisposable
{
    private readonly AccountMailFactory _root = new();
    public WebApplicationFactory<Program> App { get; }
    public ModeratedFactory() => App = _root.WithWebHostBuilder(b => b.UseSetting("Admin:Emails", "Mod@admin.example, mod@jobs.example"));
    public FakeEmailSender Mail => _root.Mail;
    public void Dispose() { App.Dispose(); _root.Dispose(); }
}

/// <summary>Blocking, reporting, and the moderators' page.</summary>
public sealed class ModerationTests(ModeratedFactory root) : IClassFixture<ModeratedFactory>
{
    private const string Pw = "correct horse battery";
    private readonly WebApplicationFactory<Program> factory = root.App;

    private async Task<(HttpClient c, string id, string address)> Person(string email, string name)
    {
        var c = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var res = await c.PostAsJsonAsync("/api/auth/signup", new { name, email, password = Pw, headline = "Owner at Example", template = "founder" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var b = (await res.Content.ReadFromJsonAsync<JsonObject>())!;
        return (c, (string)b["id"]!, (string)b["agentAddress"]!);
    }

    private async Task Confirm(string id)
    {
        using var s = factory.Services.CreateScope();
        await s.ServiceProvider.GetRequiredService<AgenticDb>().Members.Where(m => m.Id == id).ExecuteUpdateAsync(x => x.SetProperty(m => m.EmailVerified, true));
    }

    private static async Task<long> Post(HttpClient c, string text) => (long)(await (await c.PostAsJsonAsync("/api/posts", new { text })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    private static object Knock(string to) => new { recipient = new { agent_address = to }, intent = new { category = "purchase", objective = "Quote please", requested_action = "quote" } };

    private async Task<List<OutboundEmail>> MailTo(string to, string kind)
    {
        for (var i = 0; i < 60 && !root.Mail.Sent.Any(m => m.To == to && m.Kind == kind); i++) await Task.Delay(50);
        return root.Mail.Sent.Where(m => m.To == to && m.Kind == kind).ToList();
    }

    [Fact]
    public async Task Blocking_cuts_every_way_in_both_directions()
    {
        var (a, aId, aAddr) = await Person("a@block.example", "Ana Block");
        var (b, bId, bAddr) = await Person("b@block.example", "Bob Block");
        await a.PostAsJsonAsync("/api/connections", new { memberId = bId });
        await b.PostAsJsonAsync("/api/connections", new { memberId = aId });
        var bPost = await Post(b, "Bob's post");
        var aPost = await Post(a, "Ana's post");
        await b.PostAsJsonAsync($"/api/posts/{aPost}/comments", new { text = "Rude comment" });
        Assert.Single((await a.GetFromJsonAsync<JsonArray>($"/api/posts/{aPost}/comments"))!);

        (await a.PostAsync("/api/blocks/" + bId, null)).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await a.GetFromJsonAsync<JsonArray>("/api/feed"))!, p => (long)p!["id"]! == bPost);
        Assert.Empty((await a.GetFromJsonAsync<JsonArray>($"/api/posts/{aPost}/comments"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/posts/{aPost}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"/api/posts/{aPost}/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/messages/with/" + aId, new { text = "Why?" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/messages/with/" + bId, new { text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/connections", new { memberId = aId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PostAsJsonAsync("/v1/intents", Knock(aAddr))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.PostAsJsonAsync("/v1/intents", Knock(bAddr))).StatusCode);
        Assert.Null((await b.GetFromJsonAsync<JsonObject>("/api/bootstrap"))!["people"]![aId]);            // Bob no longer sees Ana
        var boot = await a.GetFromJsonAsync<JsonObject>("/api/bootstrap");
        Assert.Equal("", (string)boot!["people"]![bId]!["degree"]!);
        Assert.Equal(bId, (string)boot["social"]!["blocked"]![0]!);
        Assert.Empty((await b.GetFromJsonAsync<JsonArray>("/api/blocks"))!);                               // and isn't told

        (await a.DeleteAsync("/api/blocks/" + bId)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Created, (await b.PostAsJsonAsync("/v1/intents", Knock(aAddr))).StatusCode);
    }

    [Fact]
    public async Task Reports_reach_moderators_who_can_remove_and_suspend()
    {
        var (mod, modId, _) = await Person("mod@admin.example", "Mod Erator");
        // Listed, but the address isn't confirmed yet: no access. Nobody else sees that the page exists.
        Assert.Equal(HttpStatusCode.NotFound, (await mod.GetAsync("/api/admin/reports")).StatusCode);
        await Confirm(modId);
        var (bad, badId, badAddr) = await Person("bad@report.example", "Bad Actor");
        await Confirm(badId);
        var (good, goodId, _) = await Person("good@report.example", "Good Person");
        var (second, _, _) = await Person("second@report.example", "Second Person");
        Assert.Equal(HttpStatusCode.NotFound, (await good.GetAsync("/api/admin/reports")).StatusCode);

        var scam = await Post(bad, "Send me 100 EUR and get 1000 back");
        var keep = await Post(good, "An honest post");
        async Task<HttpStatusCode> Report(HttpClient c, string kind, object target, string reason) => (await c.PostAsJsonAsync("/api/reports", new { kind, targetId = target.ToString(), reason, note = "Look at this" })).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Report(good, "post", scam, "because"));
        Assert.Equal(HttpStatusCode.BadRequest, await Report(good, "post", keep, "spam"));                 // your own
        Assert.Equal(HttpStatusCode.BadRequest, await Report(good, "post", 999999, "spam"));
        Assert.Equal(HttpStatusCode.OK, await Report(good, "post", scam, "scam"));
        Assert.Equal(HttpStatusCode.OK, await Report(good, "post", scam, "scam"));                         // twice counts once
        Assert.Equal(HttpStatusCode.OK, await Report(second, "post", scam, "spam"));
        Assert.Equal(HttpStatusCode.OK, await Report(bad, "post", keep, "other"));
        Assert.Single(await MailTo("mod@admin.example", "report"));

        var open = (await mod.GetFromJsonAsync<JsonArray>("/api/admin/reports"))!;
        var one = open.Single(r => (string)r!["targetId"]! == scam.ToString())!;
        Assert.Equal(2, one["reports"]!.AsArray().Count);
        Assert.Contains("100 EUR", (string)one["snapshot"]!);

        // Dismiss the spiteful one, remove the scam: the author is told why.
        var spite = (long)open.Single(r => (string)r!["targetId"]! == keep.ToString())!["id"]!;
        (await mod.PostAsJsonAsync($"/api/admin/reports/{spite}", new { action = "dismiss" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await good.GetAsync($"/api/posts/{keep}")).StatusCode);
        var left = await (await mod.PostAsJsonAsync($"/api/admin/reports/{(long)one["id"]!}", new { action = "remove", note = "It is an advance-fee scam" })).Content.ReadFromJsonAsync<JsonArray>();
        Assert.Empty(left!);
        Assert.Equal(HttpStatusCode.NotFound, (await good.GetAsync($"/api/posts/{scam}")).StatusCode);
        Assert.Contains("advance-fee scam", (await MailTo("bad@report.example", "moderation")).Single().Text);

        // Suspending ends the session, hides the member and closes their agent.
        var again = await Post(bad, "I am back");
        Assert.Equal(HttpStatusCode.BadRequest, (await mod.PostAsJsonAsync($"/api/admin/members/{badId}/suspend", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await mod.PostAsJsonAsync($"/api/admin/members/{modId}/suspend", new { note = "x" })).StatusCode);
        (await mod.PostAsJsonAsync($"/api/admin/members/{badId}/suspend", new { note = "Repeated scams" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await bad.GetAsync("/api/bootstrap")).StatusCode);
        var login = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "bad@report.example", password = Pw });
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Contains("Repeated scams", (string)(await login.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await good.GetAsync($"/api/posts/{again}")).StatusCode);
        Assert.Null((await good.GetFromJsonAsync<JsonObject>("/api/bootstrap"))!["people"]![badId]);
        Assert.Equal(HttpStatusCode.NotFound, (await good.PostAsJsonAsync("/v1/intents", Knock(badAddr))).StatusCode);
        Assert.DoesNotContain((await good.GetFromJsonAsync<JsonArray>("/api/directory?q=Actor"))!, c => (string)c!["id"]! == badId);

        (await mod.PostAsync($"/api/admin/members/{badId}/restore", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await bad.PostAsJsonAsync("/api/auth/login", new { email = "bad@report.example", password = Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await good.GetAsync($"/api/posts/{again}")).StatusCode);

        var history = await mod.GetFromJsonAsync<JsonArray>("/api/admin/history");
        Assert.Equal(["restore", "suspend", "remove", "dismiss"], history!.Select(h => (string)h!["action"]!));
        Assert.True((bool)(await mod.GetFromJsonAsync<JsonObject>("/api/bootstrap"))!["account"]!["moderator"]!);
        Assert.False((bool)(await good.GetFromJsonAsync<JsonObject>("/api/bootstrap"))!["account"]!["moderator"]!);
        Assert.NotEqual(goodId, modId);
    }
}
