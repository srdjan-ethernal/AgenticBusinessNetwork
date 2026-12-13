using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Agentic.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

/// <summary>One "send" for everybody. To a connection the message arrives at once; to anyone else it goes to their
/// agent, which passes it on, asks something, keeps it for the owner or declines it. While the agent has it, the
/// sender talks to the agent in the same place where the conversation will be.</summary>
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

        if (await Latest(meId, otherId) is { } open && open.Status is null or "held")
        {
            var view = await protocol.View(open, null);
            if (view.OpenQuestions.Count > 0)
            {
                var (status, body) = await protocol.Answer(open, new AnswerSubmission { Answers = [new SubmissionAnswer { Type = view.OpenQuestions[0].Type, Value = t }] });
                return status == 200 ? (Shape((SenderView)body), null) : (null, ((ProtocolError)body).Message);
            }
            if (view.Status is not ("declined" or "rejected" or "closed"))
                return (null, other.Name + "’s agent already has your message. You can write more when it answers.");
        }
        {
            var (status, body) = await protocol.Submit(TextIntent.Read(t, other.AgentAddress, core.Catalog, promotional), meId, viaMessage: true);
            return status == 201 ? (Shape((SenderView)body), null) : (null, ((ProtocolError)body).Message);
        }
    }

    private static Sent Shape(SenderView v) => new(v.Status == "accepted" ? "delivered" : v.Status, null, v.IntentId, v.DeclineReason, v.OpenQuestions.FirstOrDefault()?.Text, v.Notice);

    /// <summary>The conversation, plus what is still with the agent: mine (with its questions) or theirs (waiting for me).</summary>
    public async Task<JsonObject?> Thread(string meId, string otherId, long? before, long? after)
    {
        if (await messaging.Thread(meId, otherId, before, after) is not { } thread) return null;
        var o = System.Text.Json.JsonSerializer.SerializeToNode(thread, Json.Web)!.AsObject();
        if ((bool)o["viaAgent"]! && await Latest(meId, otherId) is { } mine && mine.Status is not ("delivered" or "replied" or "scheduled" or "intro"))
        {
            var view = await protocol.View(mine, null);
            o["agent"] = System.Text.Json.JsonSerializer.SerializeToNode(new
            {
                id = mine.Id, status = view.Status, notice = view.Notice, text = mine.Text, at = mine.ReceivedAt,
                asks = view.OpenQuestions.Count > 0,
                turns = view.Messages.Select(m => new { mine = m.From == "sender", kind = m.Kind, text = m.Text, at = m.At }),
            }, Json.Web);
            // While the agent is thinking or holding it, there is nothing to add.
            if (view.OpenQuestions.Count == 0 && view.Status is "in_review" or "queued_for_digest" or "delivered") { o["canSend"] = false; o["why"] = null; }
        }
        if (await Waiting(meId, otherId) is { } theirs)
            o["request"] = System.Text.Json.JsonSerializer.SerializeToNode(new { id = theirs.Id, theirs.ViaMessage, theirs.Objective, theirs.Text, lane = theirs.EffectiveLane, at = theirs.ReceivedAt, why = theirs.AgentWhy }, Json.Web);
        return o;
    }

    /// <summary>Conversations, and messages of mine that are still with somebody's agent.</summary>
    public async Task<List<object>> List(string me)
    {
        var list = await messaging.List(me);
        var open = await Db.Intents.AsNoTracking()
            .Where(i => i.SenderId == me && i.ViaMessage && (i.Status == null || i.Status == "held" || i.Status == "declined") && i.ReceivedAt > DateTime.UtcNow.AddDays(-60)
                && !Db.Conversations.Any(c => (c.AId == me && c.BId == i.RecipientId) || (c.BId == me && c.AId == i.RecipientId)))
            .OrderByDescending(i => i.UpdatedAt).Take(100).ToListAsync();
        foreach (var it in open.DistinctBy(i => i.RecipientId))
        {
            if (await Db.Members.FindAsync(it.RecipientId) is not { SuspendedAt: null } to) continue;
            var view = await protocol.View(it, null);
            list.Add(new { with = Companies.Card(to), last = it.Text.Length > 140 ? it.Text[..140] + "…" : it.Text, at = it.UpdatedAt, mine = true, unread = false, agent = view.Status });
        }
        return list;
    }
}
