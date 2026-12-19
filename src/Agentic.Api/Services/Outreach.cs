using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Agentic.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

/// <summary>One "send" for everybody: site, <c>/v1/messages</c> and MCP. Every message arrives in the conversation at once.
/// When the two don't know each other yet, the recipient's AI assistant also reads it and sorts the conversation (focused,
/// other, spam); if the owner allows it, it asks a question or says no in the same conversation, marked as the assistant.</summary>
public sealed class Outreach(AgentCore core, Protocol protocol, Messaging messaging, Inbox inbox)
{
    private AgenticDb Db => core.Db;

    public sealed record Sent(string Status, long? MessageId, string? IntentId, string? Reason, string? Question, string? Notice = null);

    private Task<Intent?> Latest(string from, string to) =>
        Db.Intents.Where(i => i.SenderId == from && i.RecipientId == to && i.ViaMessage).OrderByDescending(i => i.ReceivedAt).FirstOrDefaultAsync();

    /// <summary>Something they sent me that I have not decided about.</summary>
    private Task<Intent?> Waiting(string me, string from) =>
        Db.Intents.Where(i => i.SenderId == from && i.RecipientId == me && (i.Status == null || i.Status == "held") && i.Lane != Lanes.Blocked).OrderByDescending(i => i.ReceivedAt).FirstOrDefaultAsync();

    public async Task<(Sent? sent, string? error)> Send(string meId, string otherId, string? text, string? actorId, bool promotional = false)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return (null, "Write a message first.");
        if (t.Length > Messaging.MaxText) return (null, "Keep messages under 4,000 characters.");
        var me = await Db.Members.FindAsync(meId);
        var other = await Db.Members.FindAsync(otherId);
        if (me is null || other is null) return (null, "That member isn’t on Knockero any more.");
        var (way, why) = await messaging.WayTo(me, other, await messaging.Between(meId, otherId));
        if (way == Way.No) return (null, why);

        // They wrote first and I answer: that accepts what they sent.
        if (await Waiting(meId, otherId) is { } waiting)
        {
            var (ok, error) = await inbox.Act(meId, waiting, "reply", t, null, actorId);
            return ok ? (new Sent("delivered", null, waiting.Id, null, null), null) : (null, error);
        }
        if (way == Way.Direct)
        {
            var (m, error) = await messaging.Send(meId, otherId, t, actorId);
            return m is null ? (null, error) : (new Sent("delivered", m.Id, null, null, null), null);
        }

        // Someone new: the message arrives, and the recipient's assistant reads it. Both or neither.
        await using var tx = Db.Database.CurrentTransaction is null ? await Db.Database.BeginTransactionAsync() : null;
        var (sent, sendError) = await messaging.Send(meId, otherId, t, actorId);
        if (sent is null) return (null, sendError);
        string intentId;
        if (await Latest(meId, otherId) is { } open && open.Status is null or "held")
        {
            // A further message; when the assistant asked something, this is the answer.
            var view = await protocol.View(open, null);
            if (view.OpenQuestions.Count > 0)
            {
                var (status, body) = await protocol.Answer(open, new AnswerSubmission { Answers = [new SubmissionAnswer { Type = view.OpenQuestions[0].Type, Value = t }] });
                if (status != 200) return (null, ((ProtocolError)body).Message);
            }
            intentId = open.Id;
        }
        else
        {
            var (status, body) = await protocol.Submit(TextIntent.Read(t, other.AgentAddress, core.Catalog, promotional), meId, viaMessage: true);
            if (status != 201) return (null, ((ProtocolError)body).Message);
            intentId = ((SenderView)body).IntentId;
        }
        if (tx is not null) await tx.CommitAsync();
        return (new Sent("delivered", sent.Id, intentId, null, null, Protocol.Notice(other.Name)), null);
    }

    public async Task<JsonObject?> Thread(string meId, string otherId, long? before, long? after) =>
        await messaging.Thread(meId, otherId, before, after) is { } t ? System.Text.Json.JsonSerializer.SerializeToNode(t, Json.Web)!.AsObject() : null;

    /// <summary>Conversations, and requests that arrived outside a conversation: from people without an account, or
    /// written as a structured request. Those open in the request view.</summary>
    public async Task<List<object>> List(string me)
    {
        var list = await messaging.List(me);
        var open = await Db.Intents.AsNoTracking()
            .Where(i => i.RecipientId == me && !i.ViaMessage && (i.Status == null || i.Status == "held") && i.ReceivedAt > DateTime.UtcNow.AddDays(-90))
            .OrderByDescending(i => i.ReceivedAt).Take(100).ToListAsync();
        foreach (var it in open)
        {
            var from = it.SenderId is null ? null : await Db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == it.SenderId && m.SuspendedAt == null);
            if (it.SenderId is not null && from is null) continue;
            if (from is not null && await Db.HiddenFrom(me).AnyAsync(x => x == from.Id)) continue;
            var s = Messaging.Sorting(it);
            list.Add(new
            {
                request = it.Id, with = from is null ? (object)new { id = Inbox.AnonId(it), name = it.SenderName, headline = it.SenderOrg ?? "Without a Knockero account", kind = "guest" } : Companies.Card(from),
                last = it.Objective, at = it.ReceivedAt, mine = false, ai = false, unread = it.Status == null && s.Folder == "focused", folder = s.Folder, note = s.Note,
            });
        }
        return list;
    }
}
