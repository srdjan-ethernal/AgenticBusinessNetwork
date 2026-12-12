using Agentic.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

public static class Visibility
{
    /// <summary>Members <paramref name="me"/> should not see: suspended ones, and anyone either of them blocked.</summary>
    public static IQueryable<string> HiddenFrom(this AgenticDb db, string me) =>
        db.Members.Where(m => m.SuspendedAt != null || db.Blocks.Any(b => (b.MemberId == me && b.BlockedId == m.Id) || (b.BlockedId == me && b.MemberId == m.Id))).Select(m => m.Id);

    public static Task<bool> BlockedBetween(this AgenticDb db, string x, string y) =>
        db.Blocks.AnyAsync(b => (b.MemberId == x && b.BlockedId == y) || (b.MemberId == y && b.BlockedId == x));
}

/// <summary>Blocking (between members), reports, and what the site's moderators do about them. Moderators are
/// the members whose confirmed email is listed in <c>Admin:Emails</c>; nobody can be made one from the site.</summary>
public sealed class Moderation(AgenticDb db, EmailOptions email, IConfiguration config)
{
    public static readonly string[] Reasons = ["spam", "fake", "scam", "harassment", "illegal", "other"];
    private readonly HashSet<string> _admins = (config["Admin:Emails"] ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Accounts.NormalizeEmail).ToHashSet();

    public bool IsAdmin(Member? m) => m is { Kind: "person", EmailVerified: true, Email: not null, SuspendedAt: null } && _admins.Contains(m.Email);
    public async Task<bool> IsAdmin(string id) => _admins.Count > 0 && IsAdmin(await db.Members.FindAsync(id));
    public Task<int> OpenReports() => db.Reports.CountAsync(r => r.Status == "open");

    // ---------- blocking ----------

    public async Task<string?> Block(string me, string other)
    {
        if (me == other) return "You can’t block yourself.";
        if (!await db.Members.AnyAsync(m => m.Id == other)) return "That member isn’t on Knockero.";
        if (await db.Blocks.AnyAsync(b => b.MemberId == me && b.BlockedId == other)) return null;
        db.Blocks.Add(new MemberBlock { MemberId = me, BlockedId = other, At = DateTime.UtcNow });
        // A block ends the connection, open requests and following, both ways. The other person isn't told.
        foreach (var r in await db.Relationships.Where(r => (r.MemberId == me && r.OtherId == other) || (r.MemberId == other && r.OtherId == me)).ToListAsync()) r.Degree = "";
        db.ConnectionRequests.RemoveRange(await db.ConnectionRequests.Where(r => r.Status == "pending" && ((r.FromId == me && r.ToId == other) || (r.FromId == other && r.ToId == me))).ToListAsync());
        db.CompanyFollows.RemoveRange(await db.CompanyFollows.Where(f => (f.CompanyId == me && f.MemberId == other) || (f.CompanyId == other && f.MemberId == me)).ToListAsync());
        await db.SaveChangesAsync();
        return null;
    }

    public Task Unblock(string me, string other) => db.Blocks.Where(b => b.MemberId == me && b.BlockedId == other).ExecuteDeleteAsync();

    public async Task<List<object>> Blocked(string me)
    {
        var ids = await db.Blocks.Where(b => b.MemberId == me).OrderByDescending(b => b.At).Select(b => b.BlockedId).ToListAsync();
        var people = await db.Members.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
        return ids.Where(people.ContainsKey).Select(id => (object)Companies.Card(people[id])).ToList();
    }

    // ---------- reports ----------

    /// <summary>What a report points at: who wrote it and a copy of the text, so deleting the original doesn't hide it.</summary>
    private async Task<(string subject, string snapshot)?> Target(string reporter, string kind, string targetId)
    {
        _ = long.TryParse(targetId, out var n);
        switch (kind)
        {
            case "post": return await db.Posts.AsNoTracking().Where(p => p.Id == n).Select(p => new { p.AuthorId, p.Text }).FirstOrDefaultAsync() is { } p ? (p.AuthorId, p.Text) : null;
            case "comment": return await db.PostComments.AsNoTracking().FirstOrDefaultAsync(c => c.Id == n) is { } c ? (c.AuthorId, c.Text) : null;
            case "job": return await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == n) is { } job ? (job.CompanyId, job.Title + "\n" + job.Description) : null;
            case "member": return await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == targetId) is { } m ? (m.Id, m.Name + " · " + m.Headline) : null;
            case "message":
                // Only someone in the conversation can report a message from it.
                var dm = await db.DirectMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == n && db.Conversations.Any(v => v.Id == x.ConversationId && (v.AId == reporter || v.BId == reporter)));
                return dm is null ? null : (dm.FromId, dm.Text);
            default: return null;
        }
    }

    public async Task<string?> Report(string reporter, string? kind, string? targetId, string? reason, string? note)
    {
        if (!Reasons.Contains(reason)) return "Choose what is wrong.";
        if (await Target(reporter, kind ?? "", targetId ?? "") is not { } t) return "That isn’t there any more.";
        if (t.subject == reporter) return "You can’t report yourself.";
        return await Add(reporter, kind!, targetId!, t.subject, t.snapshot, reason!, note);
    }

    /// <summary>"Report abuse" on a Knock from a member also reaches the moderators.</summary>
    public Task<string?> ReportKnock(string reporter, Intent it, string? note) =>
        it.SenderId is null ? Task.FromResult<string?>(null) : Add(reporter, "knock", it.Id, it.SenderId, it.Text, "spam", note);

    private async Task<string?> Add(string reporter, string kind, string targetId, string subject, string snapshot, string reason, string? note)
    {
        if (await db.Reports.AnyAsync(r => r.ReporterId == reporter && r.Kind == kind && r.TargetId == targetId && r.Status == "open")) return null;
        if (await db.Reports.CountAsync(r => r.ReporterId == reporter && r.At > DateTime.UtcNow.AddDays(-1)) >= 30) return "You sent a lot of reports today. Write to us if it’s urgent.";
        var first = !await db.Reports.AnyAsync(r => r.Status == "open");
        db.Reports.Add(new Report { ReporterId = reporter, Kind = kind, TargetId = targetId, SubjectId = subject, Snapshot = Clip(snapshot, 2000), Reason = reason, Note = Clip(note, 1000) is { Length: > 0 } x ? x : null, At = DateTime.UtcNow });
        // One email when the queue stops being empty, not one per report.
        if (first)
            foreach (var a in (await db.Members.Where(m => m.Email != null && _admins.Contains(m.Email)).ToListAsync()).Where(IsAdmin))
                db.Outbox.Add(Mail.Compose("report", a, email, "Someone reported a " + kind, "Hi " + a.Name.Split(' ')[0] + ",",
                    ["A " + kind + " was reported as “" + reason + "” and is waiting for a decision."], ("Open reports", Base + "/#moderation"), "You get this because you moderate Knockero. No more emails until the queue is empty again."));
        await db.SaveChangesAsync();
        return null;
    }

    private string Base => (config["App:PublicUrl"] is { Length: > 0 } u ? u : "http://localhost:5320").TrimEnd('/');

    public async Task<object> Reports(bool open)
    {
        var list = open ? await db.Reports.AsNoTracking().Where(r => r.Status == "open").OrderBy(r => r.Id).Take(200).ToListAsync()
            : await db.Reports.AsNoTracking().Where(r => r.Status != "open").OrderByDescending(r => r.HandledAt).Take(200).ToListAsync();
        var ids = list.SelectMany(r => new[] { r.SubjectId, r.ReporterId, r.HandledById }).OfType<string>().Distinct().ToList();
        var people = await db.Members.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
        object? Who(string? id) => id is not null && people.TryGetValue(id, out var m) ? Companies.Card(m) : null;
        // The same thing reported by several people is one case.
        return list.GroupBy(r => (r.Kind, r.TargetId, r.Status, open ? null : r.HandledAt)).Select(g => new
        {
            id = g.First().Id, kind = g.Key.Kind, targetId = g.Key.TargetId, subject = Who(g.First().SubjectId), suspended = people.TryGetValue(g.First().SubjectId, out var s) && s.SuspendedAt is not null,
            snapshot = g.First().Snapshot, at = g.First().At, status = g.Key.Status, handledBy = Who(g.First().HandledById), handledAt = g.First().HandledAt,
            reports = g.Select(r => new { reason = r.Reason, note = r.Note, by = Who(r.ReporterId), at = r.At }),
        }).ToList();
    }

    /// <summary>dismiss · remove (the post, comment or other content) · suspend (the account). Closes every open report about the same thing.</summary>
    public async Task<string?> Decide(string adminId, long reportId, string? action, string? note)
    {
        var r = await db.Reports.FirstOrDefaultAsync(x => x.Id == reportId && x.Status == "open");
        if (r is null) return "That report was already handled.";
        string status;
        switch (action)
        {
            case "dismiss": status = "dismissed"; Log(adminId, "dismiss", r.Kind, r.TargetId, r.SubjectId, note); break;
            case "remove":
                if (!await RemoveContent(r.Kind, r.TargetId)) return "This kind of report can only be dismissed or lead to a suspension.";
                status = "removed";
                Log(adminId, "remove", r.Kind, r.TargetId, r.SubjectId, note);
                await Tell(r.SubjectId, "We removed your " + Noun(r.Kind), "Your " + Noun(r.Kind) + " was removed because it breaks the terms of use" + Because(note), "“" + Clip(r.Snapshot, 300) + "”");
                break;
            case "suspend":
                if (await Suspend(adminId, r.SubjectId, note) is { } error) return error;
                status = "suspended";
                break;
            default: return "Unknown action.";
        }
        var now = DateTime.UtcNow;
        var same = await db.Reports.Where(x => x.Status == "open" && (status == "suspended" ? x.SubjectId == r.SubjectId : x.Kind == r.Kind && x.TargetId == r.TargetId)).ToListAsync();
        foreach (var x in same) { x.Status = status; x.HandledById = adminId; x.HandledAt = now; }
        await db.SaveChangesAsync();
        return null;
    }

    private async Task<bool> RemoveContent(string kind, string targetId)
    {
        _ = long.TryParse(targetId, out var n);
        switch (kind)
        {
            case "post":
                await db.PostLikes.Where(l => l.PostId == n).ExecuteDeleteAsync();
                await db.PostComments.Where(c => c.PostId == n).ExecuteDeleteAsync();
                await db.Notifications.Where(x => x.PostId == n).ExecuteDeleteAsync();
                await db.Posts.Where(p => p.Id == n).ExecuteDeleteAsync();
                return true;
            case "comment": await db.PostComments.Where(c => c.Id == n).ExecuteDeleteAsync(); return true;
            case "job": await Jobs.Remove(db, n); return true;
            case "message": await db.DirectMessages.Where(m => m.Id == n).ExecuteUpdateAsync(s => s.SetProperty(m => m.Text, "(removed by a moderator)")); return true;
            default: return false;
        }
    }

    // ---------- accounts ----------

    public async Task<string?> Suspend(string adminId, string memberId, string? reason)
    {
        var m = await db.Members.FindAsync(memberId);
        if (m is null) return "That member isn’t on Knockero any more.";
        if (IsAdmin(m)) return "Moderators can’t be suspended from here.";
        if (m.SuspendedAt is not null) return null;
        m.SuspendedAt = DateTime.UtcNow;
        m.SuspendedReason = Clip(reason, 500) is { Length: > 0 } x ? x : null;
        Accounts.RotateStamp(m);
        Log(adminId, "suspend", "member", m.Id, m.Id, reason);
        await Tell(m.Id, "Your " + (m.Kind == "company" ? "company page" : "account") + " is suspended", (m.Kind == "company" ? m.Name + " was suspended" : "Your account was suspended") + " because it breaks the terms of use" + Because(reason), null);
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<string?> Restore(string adminId, string memberId)
    {
        var m = await db.Members.FindAsync(memberId);
        if (m is null) return "That member isn’t on Knockero any more.";
        if (m.SuspendedAt is null) return null;
        m.SuspendedAt = null; m.SuspendedReason = null;
        Log(adminId, "restore", "member", m.Id, m.Id, null);
        await Tell(m.Id, "Your " + (m.Kind == "company" ? "company page" : "account") + " is active again", "We looked at it again and lifted the suspension. Sorry for the trouble.", null);
        await db.SaveChangesAsync();
        return null;
    }

    private void Log(string adminId, string action, string kind, string targetId, string subjectId, string? note) =>
        db.ModerationLog.Add(new ModerationAction { AdminId = adminId, Action = action, Kind = kind, TargetId = targetId, SubjectId = subjectId, Note = Clip(note, 1000) is { Length: > 0 } x ? x : null, At = DateTime.UtcNow });

    private static string Noun(string kind) => kind == "job" ? "job posting" : kind;
    private static string Because(string? note) => string.IsNullOrWhiteSpace(note) ? "." : ": " + note.Trim().TrimEnd('.') + ".";

    /// <summary>People are told what was decided and why; for a company page, its admins are.</summary>
    private async Task Tell(string memberId, string subject, string what, string? quote)
    {
        var to = await db.Members.Where(m => m.Email != null && (m.Id == memberId || db.OrgAdmins.Any(a => a.OrgId == memberId && a.MemberId == m.Id))).ToListAsync();
        var contact = config["Legal:Contact"] is { Length: > 0 } c ? "If you think this is a mistake, write to " + c + " and a person will look at it again." : "The terms explain how to ask us to look at it again.";
        foreach (var m in to)
            db.Outbox.Add(Mail.Compose("moderation", m, email, subject, "Hi " + m.Name.Split(' ')[0] + ",", quote is null ? [what] : [what, quote], ("Terms of use", Base + "/terms"), contact));
    }

    // ---------- the moderators' page ----------

    public async Task<object> Overview()
    {
        var week = DateTime.UtcNow.AddDays(-7);
        return new
        {
            openReports = await OpenReports(),
            people = await db.Members.CountAsync(m => m.Kind == "person" && m.Email != null), newPeople = await db.Members.CountAsync(m => m.Kind == "person" && m.Email != null && m.CreatedAt > week),
            companies = await db.Members.CountAsync(m => m.Kind == "company"), suspended = await db.Members.CountAsync(m => m.SuspendedAt != null),
            posts = await db.Posts.CountAsync(), newPosts = await db.Posts.CountAsync(p => p.CreatedAt > week), knocks = await db.Intents.CountAsync(), newKnocks = await db.Intents.CountAsync(i => i.ReceivedAt > week),
            failedEmails = await db.Outbox.CountAsync(o => o.Status == "failed" && o.CreatedAt > week),
        };
    }

    public async Task<List<object>> FindMembers(string? q)
    {
        var term = (q ?? "").Trim().ToLower();
        var list = await db.Members.AsNoTracking().Where(m => m.Kind != "agent" && (term == "" || m.Name.ToLower().Contains(term) || (m.Email != null && m.Email.Contains(term)) || m.Id.Contains(term)))
            .OrderByDescending(m => m.CreatedAt).Take(50).ToListAsync();
        return list.Select(m =>
        {
            var card = Companies.Card(m);
            card["email"] = m.Email; card["emailVerified"] = m.EmailVerified; card["joined"] = m.CreatedAt; card["suspendedAt"] = m.SuspendedAt; card["suspendedReason"] = m.SuspendedReason; card["moderator"] = IsAdmin(m);
            return (object)card;
        }).ToList();
    }

    public async Task<List<object>> History()
    {
        var list = await db.ModerationLog.AsNoTracking().OrderByDescending(x => x.Id).Take(100).ToListAsync();
        var ids = list.SelectMany(x => new[] { x.AdminId, x.SubjectId }).Distinct().ToList();
        var names = await db.Members.Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Name);
        return list.Select(x => (object)new { by = names.GetValueOrDefault(x.AdminId, "A former moderator"), action = x.Action, kind = x.Kind, subject = names.GetValueOrDefault(x.SubjectId, "a deleted account"), subjectId = x.SubjectId, note = x.Note, at = x.At }).ToList();
    }

    private static string Clip(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] + "…" : s; }
}
