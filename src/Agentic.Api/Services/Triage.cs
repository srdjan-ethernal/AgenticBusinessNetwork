using Agentic.Api.Data;
using Agentic.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

/// <summary>What the recipient's AI assistant does with something that arrived. Everything reaches the owner; the assistant
/// sorts it (the lane becomes focused, other or spam in Messages) and, only when the owner allows it, asks a question or
/// says no in the conversation.
/// The fixed rules (closed categories, blocked topics, injection, required verification, focus mode) always win.
/// Within them the language model, when there is one, weighs the message against the owner's own instructions.</summary>
public sealed class Triage(AgentCore core, IAgentModel ai, Messaging messaging)
{
    /// <summary>In a conversation the agent asks one thing at a time, and no more than this in all.</summary>
    public const int MaxQuestions = 3;
    private AgenticDb Db => core.Db;

    public async Task Run(Intent it, PolicyDocument pol, Evaluation ev, bool answered)
    {
        it.AgentLane = null; it.AgentWhy = null; it.AgentState = null;
        if (ev.Lane == Lanes.Blocked) { /* spam: sorted, nothing is said */ }
        else if (ev.Lane == Lanes.Declined) { if (pol.Autonomy.AutoDecline) await Decline(it, ev.Why, Reason(it, ev), answered); }
        else if (WantsModel(it, pol, ev, answered)) { it.AgentState = "pending"; return; }
        else await ByRules(it, pol, ev, answered);
        Briefs.Queue(it, ev, ai);
    }

    private bool WantsModel(Intent it, PolicyDocument pol, Evaluation ev, bool answered)
    {
        if (!ai.Enabled || !pol.Autonomy.AiDecides || it.DemoJson is not null || ev.Vip) return false;
        // A clear yes by the rules needs no second opinion unless the owner asked for something specific.
        if (ev.Lane == Lanes.High) return pol.Instructions.Length > 0;
        // Structured Knocks first bring what the policy requires.
        return it.ViaMessage || answered || ev.Lane != Lanes.Medium || ev.Questions.Count == 0 || !pol.Autonomy.AutoQuestion;
    }

    /// <summary>The decision without a language model.</summary>
    public async Task ByRules(Intent it, PolicyDocument pol, Evaluation ev, bool answered)
    {
        var au = pol.Autonomy;
        // The rules read keywords. When they can't tell what a message is about, the owner decides, not the rules.
        if (it.ViaMessage && it.Category == "other" && ev.Lane == Lanes.Low)
        {
            it.AgentLane = Lanes.Medium;
            it.AgentWhy = "Your AI assistant couldn’t tell what this is about, so it kept it in Focused for you.";
        }
        else if (ev.Lane == Lanes.High) await Accept(it, pol);
        else if (ev.Lane == Lanes.Medium && au.AutoQuestion && ev.Questions.Count > 0)
        {
            if (it.ViaMessage)
            {
                var asked = it.GetAsked();
                if (asked.Count < MaxQuestions && ev.Questions.FirstOrDefault(q => asked.All(a => a.Type != q.Type)) is { } q) await Ask(it, q);
            }
            else if (!answered)
            {
                core.SetAsked(it, ev.Questions);
                foreach (var q in ev.Questions) core.Say(it, "agent", "question", q.Q, q.Type);
            }
        }
        else if (ev.Lane == Lanes.Low && au.AutoDecline) await Decline(it, ev.Why, Reason(it, ev), answered);
    }

    /// <summary>The decision with the model's reading of it. The model can't lift what the rules hold back.</summary>
    public async Task ByModel(Intent it, PolicyDocument pol, Evaluation ev, AgentVerdict v)
    {
        var au = pol.Autonomy;
        it.AgentWhy = v.Why;
        switch (v.Decision)
        {
            case "accept" when !pol.Focus && (!pol.RequireVerified || ev.Verified):
                it.AgentLane = Lanes.High;
                await Accept(it, pol);
                break;
            case "ask" when au.AutoQuestion && it.GetAsked().Count < MaxQuestions && v.Question.Length > 0 && !Repeats(v.Question, pol.Instructions):
                it.AgentLane = Lanes.Medium;
                // Free questions share the "context" evidence type; number them so that each can be answered.
                var n = it.GetAsked().Count;
                await Ask(it, new Question(n == 0 ? "context" : "context_" + (n + 1), v.Question));
                break;
            case "decline":
                it.AgentLane = Lanes.Low;
                if (au.AutoDecline) await Decline(it, v.Why, SafeReason(v.Reason), it.Answered);
                break;
            default:
                it.AgentLane = Lanes.Medium;
                break;
        }
        core.Log(it, it.AgentLane!, ev.Score, "Agent: " + v.Decision, v.Why, pol.Version, "agent");
    }

    private async Task Ask(Intent it, Question q)
    {
        core.SetAsked(it, it.GetAsked().Append(q));
        core.Say(it, "agent", "question", q.Q, q.Type);
        await messaging.AgentSays(it, q.Q);
    }

    /// <summary>A plain message is in Messages already; accepting marks it as one the owner wants. A structured request waits for the owner's answer.</summary>
    private async Task Accept(Intent it, PolicyDocument pol)
    {
        if (!it.ViaMessage || !pol.Autonomy.AutoAccept) return;
        // In one step: delivering saves along the way, and nobody should see the message decided but not delivered.
        await using var tx = Db.Database.CurrentTransaction is null ? await Db.Database.BeginTransactionAsync() : null;
        if (await messaging.Deliver(it))
        {
            it.Status = "delivered";
            it.StatusDetail = "Passed on to your messages.";
            await Db.SaveChangesAsync();
        }
        if (tx is not null) await tx.CommitAsync();
    }

    private async Task Decline(Intent it, string why, string reason, bool answered)
    {
        it.Status = "declined";
        it.StatusDetail = "Declined automatically: " + why;
        var text = (answered ? "Thanks for the answers. This still isn’t a match. " : "Thanks for reaching out. ") + reason;
        core.Say(it, "agent", "decline", text);
        await messaging.AgentSays(it, text);
    }

    private string Reason(Intent it, Evaluation ev) => Protocol.SenderReason(core.Catalog, ev, it.Category);

    /// <summary>The model only picks one of these; its own words about the owner's wishes never reach a sender.</summary>
    public static string SafeReason(string reason) => reason switch
    {
        "not_now" => "The timing isn’t right for this.",
        "too_generic" => "It reads like a message sent to many people. Say why you’re writing to this person in particular.",
        "marketing" => "Marketing messages aren’t welcome here right now.",
        "unclear" => "It isn’t clear what you’re asking for.",
        _ => "It doesn’t match what the recipient is looking for at the moment.",
    };

    /// <summary>True when a question repeats a run of the owner's private instructions.</summary>
    public static bool Repeats(string question, string instructions)
    {
        static string[] Words(string s) => new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const int run = 5;
        var q = " " + string.Join(' ', Words(question)) + " ";
        var w = Words(instructions);
        for (var i = 0; i + run <= w.Length; i++)
            if (q.Contains(" " + string.Join(' ', w[i..(i + run)]) + " ", StringComparison.Ordinal)) return true;
        return false;
    }

    // ---------- the model's turn, in the background ----------

    /// <summary>Decides everything that waits for the model. A failed or missing model means: decide by the rules.</summary>
    public async Task<int> DecidePending(CancellationToken ct)
    {
        var batch = await Db.Intents.Where(i => i.AgentState == "pending").OrderBy(i => i.UpdatedAt).Take(5).ToListAsync(ct);
        foreach (var it in batch)
        {
            AgentVerdict? verdict = null;
            if (ai.Enabled && await BriefWorker.Input(core, it) is { } input)
                verdict = await ai.Decide(input, (await core.PolicyFor(it.RecipientId)).Instructions, it.RecipientId, ct);
            // The owner may have acted, or the sender may have been stopped, while the model was reading.
            await Db.Entry(it).ReloadAsync(ct);
            if (Db.Entry(it).State == EntityState.Detached || it.AgentState != "pending") continue;
            it.AgentState = null;
            if (it.Status is null)
            {
                var pol = await core.PolicyFor(it.RecipientId);
                var ev = await core.Evaluate(it, pol);
                if (ev.Lane == Lanes.Blocked) { }
                else if (ev.Lane == Lanes.Declined) { if (pol.Autonomy.AutoDecline) await Decline(it, ev.Why, Reason(it, ev), it.Answered); }
                else if (verdict is null) await ByRules(it, pol, ev, it.Answered);
                else await ByModel(it, pol, ev, verdict);
                Briefs.Queue(it, ev, ai);
                it.UpdatedAt = DateTime.UtcNow;
                await WebhookEvents.Decided(Db, core.Catalog, it);
                await WebhookEvents.Updated(Db, it);
            }
            await Db.SaveChangesAsync(ct);
        }
        return batch.Count;
    }
}
