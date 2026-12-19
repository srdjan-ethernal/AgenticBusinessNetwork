using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Agentic.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

/// <summary>What a program can do with an API key. REST (/v1) and MCP (/mcp) are two doors to the same actions.
/// Every method returns an HTTP status and a body.</summary>
public sealed class PublicActions(AgentCore core, MemberDirectory directory, Outreach outreach, Protocol protocol, Inbox inbox, Messaging messaging, Social social)
{
    public static readonly string[] InboxActions = ["accept", "reply", "decline", "hold", "archive", "escalate", "report"];
    private AgenticDb Db => core.Db;
    private static (int, object) Error(int status, string code, string message) => (status, new ProtocolError(code, message));
    private static (int, object) NoSuch(string? to) => Error(404, "unknown_recipient", "Nobody on Knockero answers at “" + to + "”.");

    public static object Person(Member m)
    {
        var p = JsonNode.Parse(m.ProfileJson) as JsonObject ?? [];
        return new
        {
            address = m.AgentAddress, member_id = m.Id, kind = m.Kind, name = m.Name, headline = m.Headline,
            location = (string?)p["loc"], website = (string?)p["website"], industries = p["topics"]?.DeepClone(), offers = p["offers"]?.DeepClone(), looking_for = p["needs"]?.DeepClone(),
        };
    }

    /// <summary>By agent address or member id; members who are hidden from <paramref name="me"/> don't exist for them.</summary>
    private async Task<Member?> Find(string me, string? to)
    {
        var t = (to ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0) return null;
        return await Db.Members.AsNoTracking().FirstOrDefaultAsync(m => (m.AgentAddress == t || m.Id == t) && m.Kind != "agent" && !Db.HiddenFrom(me).Contains(m.Id));
    }

    public async Task<(int, object)> Me(string me, string scope) => (200, new { scope, profile = Person(await Db.Members.AsNoTracking().FirstAsync(m => m.Id == me)) });

    public async Task<(int, object)> People(string me, string? q, string? industry, int limit)
    {
        var hits = await directory.Search(me, q, industry, Math.Clamp(limit, 1, 50));
        var ids = hits.Select(h => h.Id).ToList();
        var members = await Db.Members.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
        return (200, new { people = hits.Select(h => Person(members[h.Id])) });
    }

    public async Task<(int, object)> Send(string me, string? actor, string? to, string? text, bool promotional)
    {
        if (await Find(me, to) is not { } other) return NoSuch(to);
        var (sent, error) = await outreach.Send(me, other.Id, text, actor, promotional);
        return sent is null ? Error(400, "not_sent", error!) : (201, sent);
    }

    public async Task<(int, object)> Conversations(string me) => (200, new
    {
        conversations = (await messaging.List(me)).Select(c => System.Text.Json.JsonSerializer.SerializeToNode(c, Json.Protocol)),
    });

    public async Task<(int, object)> Conversation(string me, string with, long? before, long? after)
    {
        if (await Find(me, with) is not { } other || await outreach.Thread(me, other.Id, before, after) is not { } t) return NoSuch(with);
        return (200, new
        {
            with = Person(other), can_send = t["canSend"]?.DeepClone(), via_agent = t["viaAgent"]?.DeepClone(), why_not = t["why"]?.DeepClone(),
            // Every message arrives; the folder and the assistant's note are for the person who received it.
            folder = t["folder"]?.DeepClone(), assistant = t["ai"]?.DeepClone(), messages = t["messages"]?.DeepClone(), more = t["more"]?.DeepClone(),
        });
    }

    public async Task<(int, object)> MarkRead(string me, string with)
    {
        if (await Find(me, with) is not { } other) return NoSuch(with);
        await messaging.MarkRead(me, other.Id);
        return (200, new { ok = true });
    }

    // ---------- sent: structured requests and messages the recipient's assistant read ----------

    public async Task<(int, object)> Status(string me, string id) =>
        await protocol.FindForSender(id, null, me) is { } it ? (200, await protocol.View(it, null)) : Error(404, "not_found", "You sent nothing with that id.");

    public async Task<(int, object)> Answer(string me, string id, AnswerSubmission body) =>
        await protocol.FindForSender(id, null, me) is { } it ? await protocol.Answer(it, body) : Error(404, "not_found", "You sent nothing with that id.");

    // ---------- received ----------

    public async Task<(int, object)> Inbox(string me, string? lane, bool open, int limit)
    {
        lane = lane?.ToLowerInvariant();
        if (lane is not null && !Lanes.All.Contains(lane)) return Error(400, "invalid_request", "lane is one of: " + string.Join(", ", Lanes.All) + ".");
        var list = await Db.Intents.AsNoTracking().Where(i => i.RecipientId == me && (!open || i.Status == null || i.Status == "held") && (lane == null || (i.LaneOverride ?? i.AgentLane ?? i.Lane) == lane))
            .OrderByDescending(i => i.ReceivedAt).Take(Math.Clamp(limit, 1, 100)).ToListAsync();
        return (200, new { items = list.Select(i => WebhookEvents.Received(core.Catalog, i)) });
    }

    public async Task<(int, object)> InboxItem(string me, string id)
    {
        if (await inbox.Find(me, id) is not { } it) return Error(404, "not_found", "Nothing with that id in your inbox.");
        var thread = await Db.Messages.AsNoTracking().Where(m => m.IntentId == id).OrderBy(m => m.Id).Select(m => new { from = m.Who, kind = m.Kind, text = m.Text, at = m.At }).ToListAsync();
        return (200, new { item = WebhookEvents.Received(core.Catalog, it), brief = Briefs.Read(it), thread });
    }

    public async Task<(int, object)> Act(string me, string? actor, string id, string? action, string? text)
    {
        if (!InboxActions.Contains(action)) return Error(400, "invalid_request", "action is one of: " + string.Join(", ", InboxActions) + ".");
        if (action == "reply" && string.IsNullOrWhiteSpace(text)) return Error(400, "invalid_request", "A reply needs text.");
        if (await inbox.Find(me, id) is not { } it) return Error(404, "not_found", "Nothing with that id in your inbox.");
        var (ok, error) = await inbox.Act(me, it, action!, text, null, actor);
        return ok ? await InboxItem(me, id) : Error(400, "not_done", error!);
    }

    // ---------- posts ----------

    public async Task<(int, object)> Feed(string me, long? before) => (200, new { posts = await social.Feed(me, before) });

    public async Task<(int, object)> Post(string me, string? text)
    {
        var (post, error) = await social.CreatePost(me, text);
        return post is null ? Error(400, "not_posted", error!) : (201, new { id = post.Id });
    }
}
