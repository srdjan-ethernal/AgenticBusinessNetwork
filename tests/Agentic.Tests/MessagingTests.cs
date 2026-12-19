using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Agentic.Api.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Agentic.Tests;

/// <summary>Direct messages: who may write to whom, unread counts, Knocks that carry on as messages, and emails.</summary>
public sealed class MessagingTests(AccountMailFactory factory) : IClassFixture<AccountMailFactory>
{
    private async Task<(HttpClient c, string id, string address)> Person(string email, string name)
    {
        var c = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var res = await c.PostAsJsonAsync("/api/auth/signup", new { name, email, password = "correct horse battery", headline = "Owner at Example", template = "founder" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var b = (await res.Content.ReadFromJsonAsync<JsonObject>())!;
        return (c, (string)b["id"]!, (string)b["agentAddress"]!);
    }

    private static async Task Connect(HttpClient a, string aId, HttpClient b, string bId)
    {
        await a.PostAsJsonAsync("/api/connections", new { memberId = bId });
        (await b.PostAsJsonAsync("/api/connections", new { memberId = aId })).EnsureSuccessStatusCode();
    }

    private static Task<HttpResponseMessage> Write(HttpClient c, string to, string text) => c.PostAsJsonAsync("/api/messages/with/" + to, new { text });
    private static async Task<JsonObject> Thread(HttpClient c, string with) => (await c.GetFromJsonAsync<JsonObject>("/api/messages/with/" + with))!;
    private static async Task<int> Unread(HttpClient c) => (int)(await c.GetFromJsonAsync<JsonObject>("/api/social/summary"))!["messages"]!;

    private static HttpRequestMessage As(string company, HttpMethod method, string url, object? body = null)
    {
        var r = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        r.Headers.Add("X-Act-As", company);
        return r;
    }

    [Fact]
    public async Task Connections_talk_and_messages_from_strangers_arrive_too()
    {
        var (ana, anaId, _) = await Person("ana@dm.example", "Ana Dm");
        var (bob, bobId, _) = await Person("bob@dm.example", "Bob Dm");
        var (eve, eveId, _) = await Person("eve@dm.example", "Eve Dm");

        Assert.Equal(HttpStatusCode.Created, (await Write(eve, bobId, "Hi, buy my leads")).StatusCode);
        Assert.Equal(1, await Unread(bob));                      // it arrived; Bob's assistant only sorted it
        Assert.True((bool)(await Thread(eve, bobId))["viaAgent"]!);
        (await bob.PostAsync($"/api/messages/with/{eveId}/read", null)).EnsureSuccessStatusCode();

        await Connect(ana, anaId, bob, bobId);
        Assert.Equal(HttpStatusCode.Created, (await Write(ana, bobId, "Lunch on Friday?")).StatusCode);
        Assert.Equal(1, await Unread(bob));
        Assert.Equal(0, await Unread(ana));

        var got = await Thread(bob, anaId);
        var m = got["messages"]!.AsArray().Single()!;
        Assert.Equal("Lunch on Friday?", (string)m["text"]!);
        Assert.False((bool)m["mine"]!);
        Assert.Equal(1, await Unread(bob));                      // fetching alone does not mark it read
        (await bob.PostAsync($"/api/messages/with/{anaId}/read", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, await Unread(bob));

        (await Write(bob, anaId, "Sure, 13h")).EnsureSuccessStatusCode();
        var list = await ana.GetFromJsonAsync<JsonArray>("/api/messages");
        Assert.Equal("Sure, 13h", (string)list!.Single()!["last"]!);
        Assert.True((bool)list![0]!["unread"]!);

        // Nobody else can see it, and blank or huge messages are refused.
        Assert.Equal(bobId, (string)(await eve.GetFromJsonAsync<JsonArray>("/api/messages"))!.Single()!["with"]!["id"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(ana, bobId, "   ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(ana, bobId, new string('x', 4001))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/messages")).StatusCode);
    }

    [Fact]
    public async Task An_answered_knock_continues_as_a_conversation()
    {
        var (sender, _, _) = await Person("sender@knockdm.example", "Sen Der");
        var (owner, ownerId, address) = await Person("owner@knockdm.example", "Own Er");
        async Task<string> Knock(HttpClient c, string objective)
        {
            var res = await c.PostAsync("/v1/intents", JsonContent.Create(new { recipient = new { agent_address = address }, intent = new { category = "purchase", objective, value_proposition = "We run three hotels", requested_action = "quote" } }));
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            return (string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["intent_id"]!;
        }
        var intent = await Knock(sender, "Quote for 400 sets of bed linen");


        (await owner.PostAsJsonAsync($"/api/intents/{intent}/action", new { action = "reply", text = "Happy to quote. Which sizes?" })).EnsureSuccessStatusCode();
        Assert.Equal(1, await Unread(sender));
        var t = await Thread(sender, ownerId);
        Assert.Equal("Happy to quote. Which sizes?", (string)t["messages"]![0]!["text"]!);
        Assert.Equal("Quote for 400 sets of bed linen", (string)t["knock"]!["objective"]!);
        Assert.True((bool)t["knock"]!["mine"]!);
        Assert.Equal(HttpStatusCode.Created, (await Write(sender, ownerId, "160 x 200, all white.")).StatusCode);

        // A declined knock opens nothing.
        var (pushy, _, _) = await Person("pushy@knockdm.example", "Pushy Seller");
        intent = await Knock(pushy, "Buy now");
        (await owner.PostAsJsonAsync($"/api/intents/{intent}/action", new { action = "decline", text = "No thanks" })).EnsureSuccessStatusCode();
        Assert.Empty((await Thread(pushy, ownerId))["messages"]!.AsArray());
        Assert.True((bool)(await Thread(pushy, ownerId))["viaAgent"]!);
    }

    [Fact]
    public async Task Followers_write_to_a_company_and_wait_for_an_answer()
    {
        var (boss, _, _) = await Person("boss@codm.example", "Boss Dm");
        var (guest, guestId, _) = await Person("guest@codm.example", "Guest Dm");
        var made = await boss.PostAsJsonAsync("/api/companies", new { name = "Codm Hotel", tagline = "Rooms by the river", worksHere = true });
        var co = (string)(await made.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;

        Assert.True((bool)(await Thread(guest, co))["viaAgent"]!);
        (await guest.PostAsync($"/api/companies/{co}/follow", null)).EnsureSuccessStatusCode();
        for (var i = 0; i < Messaging.BeforeAnswer; i++) Assert.Equal(HttpStatusCode.Created, (await Write(guest, co, "Question " + i)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(guest, co, "Hello??")).StatusCode);

        // The admin reads and answers as the company.
        var list = await (await boss.SendAsync(As(co, HttpMethod.Get, "/api/messages"))).Content.ReadFromJsonAsync<JsonArray>();
        Assert.Equal(guestId, (string)list!.Single()!["with"]!["id"]!);
        Assert.Equal(HttpStatusCode.Created, (await boss.SendAsync(As(co, HttpMethod.Post, "/api/messages/with/" + guestId, new { text = "Yes, free for guests." }))).StatusCode);
        Assert.Empty((await boss.GetFromJsonAsync<JsonArray>("/api/messages"))!);
        Assert.Equal("Codm Hotel", (string)(await Thread(guest, co))["with"]!["name"]!);
        Assert.Equal(HttpStatusCode.Created, (await Write(guest, co, "Thank you!")).StatusCode);
        // Somebody who is not an admin can't read as the company.
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.SendAsync(As(co, HttpMethod.Get, "/api/messages"))).StatusCode);
    }

    [Fact]
    public async Task Unread_messages_are_emailed_once_until_read()
    {
        var (a, aId, _) = await Person("a@mailto.example", "Anna Mail");
        var (b, bId, _) = await Person("b@mailto.example", "Bert Mail");
        await Connect(a, aId, b, bId);
        using (var s = factory.Services.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AgenticDb>();
            await db.Members.Where(m => m.Id == bId).ExecuteUpdateAsync(x => x.SetProperty(m => m.EmailVerified, true));
        }
        (await Write(a, bId, "Are you coming to the fair?")).EnsureSuccessStatusCode();
        var worker = factory.Services.GetRequiredService<MessageMailWorker>();
        async Task<int> Mails() { await Task.Delay(400); return factory.Mail.Sent.Count(m => m.To == "b@mailto.example" && m.Kind == "messages"); }

        await worker.RunOnce(DateTime.UtcNow);                      // too soon
        Assert.Equal(0, await Mails());
        await worker.RunOnce(DateTime.UtcNow.AddMinutes(20));
        Assert.Equal(1, await Mails());
        var mail = factory.Mail.Sent.Single(m => m.To == "b@mailto.example" && m.Kind == "messages");
        Assert.Equal("Anna Mail sent you a message", mail.Subject);
        Assert.Contains("Are you coming to the fair?", mail.Text);

        (await Write(a, bId, "And bring samples")).EnsureSuccessStatusCode();
        await worker.RunOnce(DateTime.UtcNow.AddMinutes(20));       // still the same unread conversation
        Assert.Equal(1, await Mails());
        await b.PostAsync($"/api/messages/with/{aId}/read", null);
        (await Write(a, bId, "Booth 12")).EnsureSuccessStatusCode();
        await worker.RunOnce(DateTime.UtcNow.AddMinutes(20));
        Assert.Equal(2, await Mails());

        // The link in the email turns them off.
        var token = mail.UnsubscribeUrl!.Split("#messages-off.")[1];
        (await factory.CreateClient().PostAsJsonAsync("/api/messages-off", new { token })).EnsureSuccessStatusCode();
        await b.PostAsync($"/api/messages/with/{aId}/read", null);
        (await Write(a, bId, "Last one")).EnsureSuccessStatusCode();
        await worker.RunOnce(DateTime.UtcNow.AddMinutes(20));
        Assert.Equal(2, await Mails());
        Assert.False((bool)(await b.GetFromJsonAsync<JsonObject>("/api/account"))!["messageEmails"]!);
    }
}
