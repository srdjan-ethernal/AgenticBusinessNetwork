using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Agentic.Tests;

/// <summary>Privacy policy and terms, downloading your data, deleting your account.</summary>
public sealed class MyDataTests(AccountMailFactory factory) : IClassFixture<AccountMailFactory>
{
    private const string Pw = "correct horse battery";

    private async Task<(HttpClient c, string id, string address)> Person(string email, string name)
    {
        var c = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var res = await c.PostAsJsonAsync("/api/auth/signup", new { name, email, password = Pw, headline = "Owner at Example", template = "founder" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var b = (await res.Content.ReadFromJsonAsync<JsonObject>())!;
        return (c, (string)b["id"]!, (string)b["agentAddress"]!);
    }

    [Fact]
    public async Task Privacy_policy_and_terms_are_public_pages()
    {
        var c = factory.CreateClient();
        foreach (var url in new[] { "/privacy", "/terms" })
        {
            var html = await c.GetStringAsync(url);
            Assert.Contains("<h1>", html);
            Assert.DoesNotContain("{{", html);
        }
    }

    [Fact]
    public async Task Export_has_your_data_and_no_secrets()
    {
        var (a, aId, _) = await Person("a@export.example", "Ana Export");
        var (b, bId, _) = await Person("b@export.example", "Bob Export");
        await a.PostAsJsonAsync("/api/connections", new { memberId = bId });
        await b.PostAsJsonAsync("/api/connections", new { memberId = aId });
        await a.PostAsJsonAsync("/api/messages/with/" + bId, new { text = "Zdravo Bobe" });
        var post = (long)(await (await a.PostAsJsonAsync("/api/posts", new { text = "My first post" })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        var png = new ByteArrayContent([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
        png.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        (await a.PostAsync($"/api/posts/{post}/image", png)).EnsureSuccessStatusCode();

        var res = await a.GetAsync("/api/account/export");
        Assert.Equal("application/zip", res.Content.Headers.ContentType!.MediaType);
        using var zip = new ZipArchive(new MemoryStream(await res.Content.ReadAsByteArrayAsync()));
        Assert.NotNull(zip.GetEntry($"images/post-{post}.png"));
        using var reader = new StreamReader(zip.GetEntry("data.json")!.Open());
        var json = await reader.ReadToEndAsync();
        Assert.Contains("a@export.example", json);
        Assert.Contains("My first post", json);
        Assert.Contains("Zdravo Bobe", json);
        Assert.DoesNotContain("pbkdf2", json);
        Assert.DoesNotContain("b@export.example", json);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/account/export")).StatusCode);
    }

    [Fact]
    public async Task Deleting_an_account_removes_every_trace_of_it()
    {
        var (a, aId, aAddr) = await Person("a@gone.example", "Ana Gone");
        var (b, bId, bAddr) = await Person("b@gone.example", "Bob Stays");
        await a.PostAsJsonAsync("/api/connections", new { memberId = bId });
        await b.PostAsJsonAsync("/api/connections", new { memberId = aId });
        await a.PostAsJsonAsync("/api/messages/with/" + bId, new { text = "Hello" });
        var aPost = (long)(await (await a.PostAsJsonAsync("/api/posts", new { text = "Ana's post" })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        var bPost = (long)(await (await b.PostAsJsonAsync("/api/posts", new { text = "Bob's post" })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        await a.PostAsJsonAsync($"/api/posts/{bPost}/comments", new { text = "Nice" });
        await b.PostAsync($"/api/posts/{aPost}/like", null);
        foreach (var (c, to) in new[] { (a, bAddr), (b, aAddr) })
            (await c.PostAsJsonAsync("/v1/intents", new { recipient = new { agent_address = to }, intent = new { category = "purchase", objective = "Quote please", requested_action = "quote" } })).EnsureSuccessStatusCode();
        var co = (string)(await (await a.PostAsJsonAsync("/api/companies", new { name = "Gone Ltd", tagline = "Closing soon", worksHere = true })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        await b.PostAsync($"/api/companies/{co}/follow", null);

        // A job at Ana's company that Bob applied for, and one at Bob's that Ana applied for.
        var bobCo = (string)(await (await b.PostAsJsonAsync("/api/companies", new { name = "Bob Ltd", tagline = "Still here", worksHere = false })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        foreach (var (boss, company, applicant) in new[] { (a, co, b), (b, bobCo, a) })
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/jobs") { Content = JsonContent.Create(new { title = "Baker", mode = "remote", type = "contract", description = "Bakes bread every morning for the whole neighbourhood." }) };
            req.Headers.Add("X-Act-As", company);
            var job = (long)(await (await boss.SendAsync(req)).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
            (await applicant.PostAsJsonAsync($"/api/jobs/{job}/apply", new { letter = "I bake bread every single day." })).EnsureSuccessStatusCode();
        }

        // Wrong password, then the company page has to be confirmed too.
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/account/delete", new { password = "nope", companies = true })).StatusCode);
        Assert.Equal(co, (string)(await a.GetFromJsonAsync<JsonObject>("/api/account/delete"))!["companies"]![0]!["id"]!);
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/account/delete", new { password = Pw, companies = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.PostAsJsonAsync("/api/account/delete", new { password = Pw, companies = true })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync("/api/bootstrap")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "a@gone.example", password = Pw })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/companies/{co}/page")).StatusCode);
        var boot = await b.GetFromJsonAsync<JsonObject>("/api/bootstrap");
        Assert.Null(boot!["people"]![aId]);
        Assert.Empty(boot["intents"]!.AsArray());
        Assert.Empty((await b.GetFromJsonAsync<JsonArray>("/api/messages"))!);
        Assert.Empty((await b.GetFromJsonAsync<JsonArray>($"/api/posts/{bPost}/comments"))!);
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync($"/api/posts/{bPost}")).StatusCode);

        // Nothing in any table still mentions the account or its company page.
        using var s = factory.Services.CreateScope();
        var db = s.ServiceProvider.GetRequiredService<AgenticDb>();
        await db.Database.OpenConnectionAsync();
        var tables = new List<string>();
        using (var cmd = db.Database.GetDbConnection().CreateCommand())
        {
            cmd.CommandText = "select name from sqlite_master where type='table' and name not like 'sqlite_%'";
            using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) tables.Add(r.GetString(0));
        }
        foreach (var table in tables)
        {
            using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = $"select * from \"{table}\"";
            using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                for (var i = 0; i < r.FieldCount; i++)
                    if (r.GetValue(i) is string v)
                        Assert.False(v == aId || v == co || v.Contains("a@gone.example"), $"{table}.{r.GetName(i)} still has {v}");
        }
    }
}
