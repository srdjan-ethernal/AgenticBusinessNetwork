using Agentic.Api.Data;
using Agentic.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

/// <summary>How a message gets to someone. Everything that may be sent arrives; <see cref="Agent"/> means the recipient's AI
/// assistant also reads it and sorts it, because the two don't know each other yet.</summary>
public enum Way { Direct, Agent, No }

/// <summary>Where a conversation sits for one side, and what their AI assistant says about it.</summary>
public sealed record Sorted(string Folder, string? Note, string? IntentId, string? Draft, string? NextStep, bool Reading, bool Asked, bool Auto);

/// <summary>Direct messages. Every message arrives in the conversation. Between people who don't know each other yet the
/// recipient's AI assistant also reads it and sorts the conversation into focused, other or spam (<see cref="Outreach"/>,
/// <see cref="Sort"/>). Nobody can pile messages on someone who has not answered yet.</summary>
public sealed class Messaging(AgenticDb db, EmailOptions email, IConfiguration config)
{
    public const int MaxText = 4000, PageSize = 50, PerHour = 120, NewPerDay = 40;
    /// <summary>Messages you can send to someone who is not a connection before they answer.</summary>
    public const int BeforeAnswer = 3;
    public static readonly string[] Folders = ["focused", "other", "spam"];
    private static readonly string[] Handled = ["replied", "scheduled", "intro", "delivered"];

    private static (string a, string b) Pair(string x, string y) => string.CompareOrdinal(x, y) < 0 ? (x, y) : (y, x);

    public Task<Conversation?> Between(string me, string other)
    {
        var (a, b) = Pair(me, other);
        return db.Conversations.FirstOrDefaultAsync(c => c.AId == a && c.BId == b);
    }


    private Task<bool> Connected(string x, string y) =>
        db.Relationships.AnyAsync(r => r.MemberId == x && r.OtherId == y && r.Degree == "1st");

    /// <summary>How a message from <paramref name="me"/> reaches <paramref name="other"/>; with the reason when it can't.</summary>
    public async Task<(Way way, string? why)> WayTo(Member me, Member other, Conversation? existing)
    {
        if (me.Id == other.Id) return (Way.No, "You can’t message yourself.");
        if (other.Kind == "agent") return (Way.No, "This agent has no inbox for messages.");
        if (other.SuspendedAt is not null || await db.BlockedBetween(me.Id, other.Id)) return (Way.No, "You can’t message " + other.Name + ".");
        if (await Connected(me.Id, other.Id)) return (Way.Direct, null);
        if (existing is not null)
        {
            // Once the other person answered, it is a normal conversation.
            if (await db.DirectMessages.AnyAsync(m => m.ConversationId == existing.Id && m.FromId == other.Id && !m.ByAgent)) return (Way.Direct, null);
            // Until then, a few messages at a time; a question from their AI assistant opens room to answer it.
            var lastTheirs = await db.DirectMessages.Where(m => m.ConversationId == existing.Id && m.FromId == other.Id).MaxAsync(m => (long?)m.Id) ?? 0;
            if (await db.DirectMessages.CountAsync(m => m.ConversationId == existing.Id && m.FromId == me.Id && m.Id > lastTheirs) >= BeforeAnswer)
                return (Way.No, "You’ve sent " + BeforeAnswer + " messages. You can write again when " + other.Name + " answers.");
        }
        // People who already deal with each other skip the assistant: an accepted message, a company they follow or work
        // for, a job application. Everyone else's messages arrive too, and the assistant reads them.
        var knocked = await db.Intents.AnyAsync(i => Handled.Contains(i.Status!) &&
            ((i.SenderId == me.Id && i.RecipientId == other.Id) || (i.SenderId == other.Id && i.RecipientId == me.Id)));
        var company = other.Kind == "company" && me.Kind == "person" &&
            (me.OrgId == other.Id || await db.CompanyFollows.AnyAsync(f => f.CompanyId == other.Id && f.MemberId == me.Id));
        return (knocked || company || await Jobs.Linked(db, me.Id, other.Id) ? Way.Direct : Way.Agent, null);
    }

    public async Task<(DirectMessage? sent, string? error)> Send(string meId, string otherId, string? text, string? actorId)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return (null, "Write a message first.");
        if (t.Length > MaxText) return (null, "Keep messages under 4,000 characters.");
        var me = await db.Members.FindAsync(meId);
        var other = await db.Members.FindAsync(otherId);
        if (me is null || other is null) return (null, "That member isn’t on Knockero any more.");
        var existing = await Between(meId, otherId);
        var (way, why) = await WayTo(me, other, existing);
        if (way == Way.No) return (null, why);
        var now = DateTime.UtcNow;
        if (await db.DirectMessages.CountAsync(m => m.FromId == meId && m.At > now.AddHours(-1)) >= PerHour) return (null, "That’s a lot of messages in one hour. Try again later.");
        if (existing is null && await db.Conversations.CountAsync(c => c.StartedById == meId && c.CreatedAt > now.AddDays(-1)) >= NewPerDay)
            return (null, "You started " + NewPerDay + " conversations today. Try again tomorrow.");
        var m = await Append(existing, meId, otherId, t, actorId, null);
        return (m, null);
    }

    /// <summary>The recipient answered a member's Knock: the answer becomes a message and the two can talk on.</summary>
    public async Task ContinueKnock(Intent it, string text, string? actorId)
    {
        if (it.SenderId is null || !await db.Members.AnyAsync(m => m.Id == it.SenderId && m.Kind != "agent")) return;
        if (await db.BlockedBetween(it.RecipientId, it.SenderId)) return;
        // A plain message the owner answers is a normal conversation: first what they wrote, then the answer.
        if (it.ViaMessage) await Deliver(it);
        await Append(await Between(it.RecipientId, it.SenderId), it.RecipientId, it.SenderId, text.Length > MaxText ? text[..MaxText] : text, actorId, it.ViaMessage ? null : it.Id);
    }

    /// <summary>The owner's AI assistant writes in the conversation (a question, or a polite no), marked as the assistant's.</summary>
    public async Task AgentSays(Intent it, string text)
    {
        if (!it.ViaMessage || it.SenderId is null || !await db.Members.AnyAsync(m => m.Id == it.SenderId && m.Kind != "agent")) return;
        await Append(await Between(it.RecipientId, it.SenderId), it.RecipientId, it.SenderId, text, null, null, byAgent: true);
    }

    /// <summary>At start: messages from before everything arrived at once, still waiting with an agent, move into their
    /// conversations. Each one once.</summary>
    public async Task<int> MoveWaitingIn()
    {
        var waiting = await db.Intents.Where(i => i.ViaMessage && !i.InThread && (i.Status == null || i.Status == "held")).ToListAsync();
        foreach (var it in waiting)
            if (!await Deliver(it)) { it.InThread = true; await db.SaveChangesAsync(); }
        return waiting.Count;
    }

    /// <summary>Messages written before everything arrived at once waited with the agent; this puts one in the conversation, as
    /// it was written, followed by what the sender answered the agent. New messages are there already.</summary>
    public async Task<bool> Deliver(Intent it)
    {
        if (it.SenderId is null || !await db.Members.AnyAsync(m => m.Id == it.SenderId && m.Kind != "agent" && m.SuspendedAt == null)) return false;
        if (await db.BlockedBetween(it.RecipientId, it.SenderId)) return false;
        if (it.InThread) return true;
        await db.SaveChangesAsync();
        // Once only, also when the owner archives it and answers later.
        if (await Between(it.RecipientId, it.SenderId) is { } c && await db.DirectMessages.AnyAsync(m => m.ConversationId == c.Id && m.FromId == it.SenderId && m.At >= it.ReceivedAt && m.Text == it.Text)) return true;
        var answers = await db.Messages.AsNoTracking().Where(m => m.IntentId == it.Id && m.Who == "sender").OrderBy(m => m.Id).Select(m => m.Text).ToListAsync();
        foreach (var text in answers.Prepend(it.Text))
            await Append(await Between(it.RecipientId, it.SenderId), it.SenderId, it.RecipientId, text, null, null);
        it.InThread = true;
        await db.SaveChangesAsync();
        return true;
    }

    private async Task<DirectMessage> Append(Conversation? c, string from, string to, string text, string? actorId, string? intentId, bool byAgent = false)
    {
        var now = DateTime.UtcNow;
        if (c is null)
        {
            var (a, b) = Pair(from, to);
            c = new Conversation { AId = a, BId = b, StartedById = from, CreatedAt = now };
            db.Conversations.Add(c);
            await db.SaveChangesAsync();
        }
        if (intentId is not null) c.IntentId = intentId;
        var m = new DirectMessage { ConversationId = c.Id, FromId = from, ById = actorId, ByAgent = byAgent, Text = text, At = now };
        db.DirectMessages.Add(m);
        await db.SaveChangesAsync();
        c.LastId = m.Id; c.LastAt = now; c.LastFromId = from; c.LastByAgent = byAgent;
        c.LastText = text.Length > 140 ? text[..140] + "…" : text;
        // Writing in a conversation means you have read it (not when your assistant writes for you).
        if (!byAgent) { if (c.AId == from) c.AReadId = m.Id; else c.BReadId = m.Id; }
        await WebhookEvents.Message(db, m, to);
        await db.SaveChangesAsync();
        return m;
    }

    private static object Shape(DirectMessage m, string me) => new { id = m.Id, mine = m.FromId == me, ai = m.ByAgent, text = m.Text, at = m.At };

    /// <summary>Unread conversations, without the ones in spam.</summary>
    public async Task<int> Unread(string me)
    {
        var unread = await db.Conversations.AsNoTracking().Where(c => c.LastFromId != me && ((c.AId == me && c.LastId > c.AReadId) || (c.BId == me && c.LastId > c.BReadId))).ToListAsync();
        if (unread.Count == 0) return 0;
        var sorted = await Sort(me, unread);
        return unread.Count(c => sorted[c.Id].Folder != "spam");
    }

    public async Task<List<object>> List(string me)
    {
        var list = await db.Conversations.AsNoTracking().Where(c => c.AId == me || c.BId == me).OrderByDescending(c => c.LastId).Take(200).ToListAsync();
        var ids = list.Select(c => Other(c, me)).ToList();
        var people = await db.Members.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
        list = list.Where(c => people.ContainsKey(Other(c, me))).ToList();
        var sorted = await Sort(me, list);
        return list.Select(c => (object)new
        {
            with = Companies.Card(people[Other(c, me)]), last = c.LastText, at = c.LastAt, mine = c.LastFromId == me, ai = c.LastByAgent,
            unread = c.LastFromId != me && c.LastId > ReadId(c, me), folder = sorted[c.Id].Folder, note = sorted[c.Id].Note,
        }).ToList();
    }

    /// <summary>Where each conversation sits for <paramref name="me"/>. People I know, and conversations I wrote in, are focused.
    /// For the rest my AI assistant decided when their first message arrived. What I moved myself stays where I put it.</summary>
    public async Task<Dictionary<long, Sorted>> Sort(string me, List<Conversation> convs)
    {
        var others = convs.Select(c => Other(c, me)).Distinct().ToList();
        var ids = convs.Select(c => c.Id).ToList();
        var connected = (await db.Relationships.AsNoTracking().Where(r => r.MemberId == me && r.Degree == "1st" && others.Contains(r.OtherId)).Select(r => r.OtherId).ToListAsync()).ToHashSet();
        var wrote = (await db.DirectMessages.AsNoTracking().Where(m => ids.Contains(m.ConversationId) && m.FromId == me && !m.ByAgent).Select(m => m.ConversationId).Distinct().ToListAsync()).ToHashSet();
        var latest = (await db.Intents.AsNoTracking().Where(i => i.RecipientId == me && i.SenderId != null && others.Contains(i.SenderId)).ToListAsync())
            .GroupBy(i => i.SenderId!).ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.ReceivedAt).First());
        var result = new Dictionary<long, Sorted>();
        foreach (var c in convs)
        {
            var mine = c.AId == me ? c.AFolder : c.BFolder;
            var known = connected.Contains(Other(c, me)) || wrote.Contains(c.Id);
            var s = latest.TryGetValue(Other(c, me), out var it) && !known ? Sorting(it) : new Sorted("focused", null, it?.Id, null, null, false, false, false);
            result[c.Id] = mine is null ? s : s with { Folder = mine };
        }
        return result;
    }

    /// <summary>What the AI assistant made of something that arrived from someone the owner doesn't know.</summary>
    public static Sorted Sorting(Intent it)
    {
        var brief = Briefs.Read(it);
        var asked = it.GetAsked().Count > 0;
        if (it.AgentState == "pending") return new Sorted("focused", "Your AI assistant is reading this.", it.Id, null, null, true, asked, false);
        var (folder, fallback) = it.Status switch
        {
            "replied" or "scheduled" or "intro" or "delivered" => ("focused", "Matches what you’re looking for."),
            "declined" => ("other", "Your AI assistant politely said no for you."),
            "archived" => ("other", "You archived this."),
            "reported" => ("spam", "You reported this."),
            _ => it.EffectiveLane switch
            {
                Lanes.High => ("focused", "Matches what you’re looking for."),
                Lanes.Medium => ("focused", asked ? "Could be relevant. Your AI assistant asked what was missing." : "Could be relevant, but something you usually ask for is missing."),
                Lanes.Low => ("other", "Doesn’t look like what you’re looking for."),
                Lanes.Declined => ("other", "It’s about something you said you don’t want."),
                _ => ("spam", "Looks like spam, an attempt to trick your AI assistant, or the sender was reported for abuse."),
            },
        };
        var auto = it.Status == "declined" && (it.StatusDetail ?? "").StartsWith("Declined automatically", StringComparison.Ordinal);
        var note = it.Status == "declined" ? fallback : it.AgentWhy ?? fallback;
        return new Sorted(folder, note, it.Id, brief?.ReplyDraft is { Length: > 0 } d ? d : null, brief?.NextStep is { Length: > 0 } n ? n : null, false, asked, auto);
    }

    /// <summary>The owner moves a conversation; null gives it back to the AI assistant.</summary>
    public async Task<bool> Move(string me, string otherId, string? folder)
    {
        if (folder is not null && !Folders.Contains(folder)) return false;
        if (await Between(me, otherId) is not { } c) return false;
        if (c.AId == me) c.AFolder = folder; else c.BFolder = folder;
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>One conversation: the newest page, older ones with <paramref name="before"/>, only new ones with <paramref name="after"/>.</summary>
    public async Task<object?> Thread(string meId, string otherId, long? before, long? after)
    {
        var me = await db.Members.FindAsync(meId);
        var other = await db.Members.FindAsync(otherId);
        if (me is null || other is null || me.Id == other.Id) return null;
        var c = await Between(meId, otherId);
        List<DirectMessage> page = [];
        if (c is not null)
        {
            var q = db.DirectMessages.AsNoTracking().Where(m => m.ConversationId == c.Id);
            page = after is long a
                ? await q.Where(m => m.Id > a).OrderBy(m => m.Id).Take(200).ToListAsync()
                : (await q.Where(m => before == null || m.Id < before).OrderByDescending(m => m.Id).Take(PageSize).ToListAsync()).OrderBy(m => m.Id).ToList();
        }
        var (way, why) = await WayTo(me, other, c);
        Sorted? sorted = c is null ? null : (await Sort(meId, [c]))[c.Id];
        object? knock = null;
        if (c?.IntentId is { } iid && await db.Intents.AsNoTracking().FirstOrDefaultAsync(i => i.Id == iid) is { } it)
            knock = new { id = it.Id, objective = it.Objective, mine = it.SenderId == meId };
        return new
        {
            with = Companies.Card(other), canSend = way != Way.No, viaAgent = way == Way.Agent, why, knock,
            folder = sorted?.Folder, mineFolder = c is null ? null : c.AId == meId ? c.AFolder : c.BFolder, ai = sorted?.Note is null ? null : sorted,
            blocked = await db.Blocks.AnyAsync(b => b.MemberId == meId && b.BlockedId == otherId),
            more = after is null && page.Count == PageSize, messages = page.Select(m => Shape(m, meId)),
        };
    }

    public async Task MarkRead(string me, string other)
    {
        var c = await Between(me, other);
        if (c is null) return;
        if (c.AId == me) c.AReadId = c.LastId; else c.BReadId = c.LastId;
        await db.SaveChangesAsync();
    }

    private static string Other(Conversation c, string me) => c.AId == me ? c.BId : c.AId;
    private static long ReadId(Conversation c, string me) => c.AId == me ? c.AReadId : c.BReadId;

    // ---------- email about messages nobody has read yet ----------

    /// <summary>One email per person about conversations that stayed unread for a while. A conversation is mentioned
    /// once until it is read again. Messages to a company page go to its admins.</summary>
    public async Task<int> MailUnread(DateTime utcNow, TimeSpan wait)
    {
        var cutoff = utcNow - wait;
        var due = await db.Conversations.Where(c => c.LastAt <= cutoff &&
            ((c.LastFromId != c.AId && c.LastId > c.AReadId && c.AMailedId <= c.AReadId) || (c.LastFromId != c.BId && c.LastId > c.BReadId && c.BMailedId <= c.BReadId)))
            .OrderBy(c => c.Id).Take(500).ToListAsync();
        if (due.Count == 0) return 0;

        var baseUrl = (config["App:PublicUrl"] is { Length: > 0 } u ? u : "http://localhost:5320").TrimEnd('/');
        var lines = new Dictionary<string, (Member to, List<(string from, string text, string? company)> items)>();
        foreach (var c in due)
        {
            var toId = c.LastFromId == c.AId ? c.BId : c.AId;
            if (c.AId == toId) c.AMailedId = c.LastId; else c.BMailedId = c.LastId;
            // No email about spam.
            if ((await Sort(toId, [c]))[c.Id].Folder == "spam") continue;
            var to = await db.Members.FindAsync(toId);
            var from = await db.Members.FindAsync(c.LastFromId);
            if (to is null || from is null) continue;
            List<Member> readers = [to];
            if (to.Kind == "company")
            {
                var admins = await db.OrgAdmins.Where(a => a.OrgId == to.Id).Select(a => a.MemberId).ToListAsync();
                readers = await db.Members.Where(m => admins.Contains(m.Id)).ToListAsync();
            }
            foreach (var r in readers.Where(r => r.Email is not null && r.EmailVerified && r.MessageEmails))
            {
                if (!lines.TryGetValue(r.Id, out var entry)) lines[r.Id] = entry = (r, []);
                entry.items.Add((from.Name, c.LastText, to.Kind == "company" ? to.Name : null));
            }
        }
        foreach (var (to, items) in lines.Values)
        {
            to.DigestToken ??= AgentCore.NewToken();
            var names = items.Select(i => i.from).Distinct().ToList();
            db.Outbox.Add(Mail.Compose("messages", to, email,
                names.Count == 1 ? names[0] + " sent you a message" : "You have messages from " + names.Count + " people",
                "Hi " + to.Name.Split(' ')[0] + ",",
                items.Take(10).Select(i => i.from + (i.company is null ? "" : " to " + i.company) + ": “" + i.text + "”"),
                ("Read and reply", baseUrl + "/#messages"),
                "You get one email per conversation until you read it.",
                unsubscribeUrl: baseUrl + "/#messages-off." + to.DigestToken));
        }
        await db.SaveChangesAsync();
        return lines.Count;
    }
}

/// <summary>Looks every minute for messages that stayed unread longer than <c>Messages:EmailAfterMinutes</c>.</summary>
public sealed class MessageMailWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<MessageMailWorker> log) : BackgroundService
{
    private readonly TimeSpan _wait = TimeSpan.FromMinutes(config.GetValue("Messages:EmailAfterMinutes", 15));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Messages:Emails", true)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
            catch (OperationCanceledException) { return; }
            try { await RunOnce(DateTime.UtcNow); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Message emails failed"); }
        }
    }

    public async Task<int> RunOnce(DateTime utcNow)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Messaging>().MailUnread(utcNow, _wait);
    }
}
