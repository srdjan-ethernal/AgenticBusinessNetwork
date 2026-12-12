using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

/// <summary>A member's own data: download all of it, or delete the account with everything tied to it.</summary>
public sealed class MyData(AgenticDb db)
{
    private static readonly JsonSerializerOptions Pretty = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---------- download ----------

    /// <summary>A ZIP with data.json (readable in any editor) and the member's images. No password hash or other secrets.</summary>
    public async Task<byte[]> Export(string id)
    {
        var m = await db.Members.AsNoTracking().FirstAsync(x => x.Id == id);
        var posts = await db.Posts.AsNoTracking().Where(p => p.AuthorId == id).OrderBy(p => p.Id).ToListAsync();
        var conversations = await db.Conversations.AsNoTracking().Where(c => c.AId == id || c.BId == id).ToListAsync();
        var convIds = conversations.Select(c => c.Id).ToList();
        var messages = (await db.DirectMessages.AsNoTracking().Where(x => convIds.Contains(x.ConversationId)).OrderBy(x => x.Id).ToListAsync()).ToLookup(x => x.ConversationId);
        var intents = await db.Intents.AsNoTracking().Where(i => i.RecipientId == id || i.SenderId == id).OrderBy(i => i.ReceivedAt).ToListAsync();
        var intentIds = intents.Select(i => i.Id).ToList();
        var thread = (await db.Messages.AsNoTracking().Where(x => intentIds.Contains(x.IntentId)).OrderBy(x => x.Id).ToListAsync()).ToLookup(x => x.IntentId);
        var names = await db.Members.AsNoTracking().Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        string Name(string? who) => who is null ? "Guest" : names.GetValueOrDefault(who, who);
        var policy = await db.Policies.AsNoTracking().FirstOrDefaultAsync(p => p.OwnerId == id);

        var data = new
        {
            exportedAt = DateTime.UtcNow,
            account = new { m.Id, m.Name, m.Email, m.EmailVerified, signsInWithGoogle = m.GoogleSubject is not null, hasPassword = m.PasswordHash is not null, m.AgentAddress, m.CreatedAt, dailyDigest = m.DigestEnabled, messageEmails = m.MessageEmails, reputation = m.Reputation, verified = m.Verified },
            profile = JsonNode.Parse(m.ProfileJson),
            worksAt = m.OrgId is null ? null : Name(m.OrgId),
            policy = policy is null ? null : JsonNode.Parse(policy.Json),
            managesCompanies = (await db.OrgAdmins.Where(a => a.MemberId == id).Select(a => a.OrgId).ToListAsync()).Select(Name),
            followsCompanies = (await db.CompanyFollows.Where(f => f.MemberId == id).ToListAsync()).Select(f => new { company = Name(f.CompanyId), f.At }),
            connections = (await db.Relationships.Where(r => r.MemberId == id && r.Degree == "1st").Select(r => r.OtherId).ToListAsync()).Select(Name),
            connectionRequests = (await db.ConnectionRequests.AsNoTracking().Where(r => r.FromId == id || r.ToId == id).ToListAsync()).Select(r => new { from = Name(r.FromId), to = Name(r.ToId), r.Note, r.Status, r.CreatedAt }),
            blocked = (await db.Blocks.Where(b => b.MemberId == id).Select(b => b.BlockedId).ToListAsync()).Select(Name),
            reportsIMade = (await db.Reports.AsNoTracking().Where(r => r.ReporterId == id).ToListAsync()).Select(r => new { r.Kind, about = Name(r.SubjectId), r.Reason, r.Note, r.Status, r.At }),
            posts = posts.Select(p => new { p.Id, p.Text, p.CreatedAt, image = p.Image is null ? null : "images/post-" + p.Id + Ext(p.ImageType) }),
            comments = (await db.PostComments.AsNoTracking().Where(c => c.AuthorId == id).ToListAsync()).Select(c => new { c.PostId, c.Text, c.CreatedAt }),
            likes = (await db.PostLikes.AsNoTracking().Where(l => l.MemberId == id).ToListAsync()).Select(l => new { l.PostId, l.At }),
            conversations = conversations.Select(c => new
            {
                with = Name(c.AId == id ? c.BId : c.AId),
                messages = messages[c.Id].Select(x => new { from = x.FromId == id ? "me" : Name(x.FromId), x.Text, x.At }),
            }),
            knocks = intents.Select(i => new
            {
                i.Id, direction = i.SenderId == id ? "sent" : "received", from = i.SenderId is null ? i.SenderName : Name(i.SenderId), to = Name(i.RecipientId),
                i.Category, i.Objective, i.ValueProp, i.Text, evidence = i.GetEvidence(), i.ReceivedAt,
                // The lane and score are the recipient's private view.
                decision = i.RecipientId == id ? new { i.Lane, i.Score, i.Status } : null,
                thread = thread[i.Id].Select(x => new { x.Who, x.Kind, x.Text, x.At }),
            }),
            jobApplications = (await (from a in db.JobApplications.AsNoTracking() join j in db.Jobs.AsNoTracking() on a.JobId equals j.Id where a.MemberId == id select new { a, j }).ToListAsync())
                .Select(x => new { job = x.j.Title, company = Name(x.j.CompanyId), x.a.Letter, x.a.Score, match = JsonNode.Parse(x.a.MatchJson), x.a.Status, x.a.Note, x.a.At }),
            importedContacts = (await db.Contacts.AsNoTracking().Where(c => c.OwnerId == id).ToListAsync()).Select(c => new { c.FirstName, c.LastName, c.Email, c.Company, c.Position, c.LinkedInUrl, c.ConnectedOn, c.Status, c.ImportedAt, c.InvitedAt }),
            apiKeys = (await db.ApiKeys.AsNoTracking().Where(k => k.MemberId == id).ToListAsync()).Select(k => new { k.Name, k.Scope, k.Prefix, k.CreatedAt, k.LastUsedAt }),
            webhooks = (await db.Webhooks.AsNoTracking().Where(w => w.MemberId == id).ToListAsync()).Select(w => new { w.Url, w.Events, w.CreatedAt }),
            notifications = (await db.Notifications.AsNoTracking().Where(n => n.MemberId == id).ToListAsync()).Select(n => new { n.Kind, from = Name(n.ActorId), n.PostId, n.CreatedAt }),
            emailsSentToMe = (await db.Outbox.AsNoTracking().Where(o => o.To == m.Email && m.Email != null).ToListAsync()).Select(o => new { o.Kind, o.Subject, o.CreatedAt, o.Status }),
        };

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using (var s = zip.CreateEntry("data.json").Open()) await JsonSerializer.SerializeAsync(s, data, Pretty);
            if (await db.Photos.AsNoTracking().FirstOrDefaultAsync(p => p.MemberId == id) is { } photo) await Add(zip, "images/profile" + Ext(photo.ContentType), photo.Bytes);
            foreach (var p in posts.Where(p => p.Image is not null)) await Add(zip, "images/post-" + p.Id + Ext(p.ImageType), p.Image!);
        }
        return ms.ToArray();
    }

    private static async Task Add(ZipArchive zip, string name, byte[] bytes)
    {
        await using var s = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        await s.WriteAsync(bytes);
    }

    private static string Ext(string? type) => type switch { "image/png" => ".png", "image/webp" => ".webp", _ => ".jpg" };

    // ---------- delete ----------

    /// <summary>Company pages that only this person manages: they go with the account.</summary>
    public async Task<List<Member>> SoleCompanies(string id)
    {
        var mine = await db.OrgAdmins.Where(a => a.MemberId == id && !db.OrgAdmins.Any(b => b.OrgId == a.OrgId && b.MemberId != id)).Select(a => a.OrgId).ToListAsync();
        return await db.Members.AsNoTracking().Where(m => mine.Contains(m.Id)).OrderBy(m => m.Name).ToListAsync();
    }

    /// <summary>Deletes a person or a company page and everything tied to it, in one transaction.</summary>
    public async Task Delete(string id)
    {
        var ids = (await SoleCompanies(id)).Select(c => c.Id).Append(id).ToList();
        await using var tx = await db.Database.BeginTransactionAsync();
        foreach (var x in ids) await Remove(x);
        await tx.CommitAsync();
        db.ChangeTracker.Clear();
    }

    private async Task Remove(string id)
    {
        var email = await db.Members.Where(m => m.Id == id).Select(m => m.Email).FirstOrDefaultAsync();

        // Knocks, both received and sent, with their threads and decisions.
        var intents = db.Intents.Where(i => i.RecipientId == id || i.SenderId == id).Select(i => i.Id);
        await db.Messages.Where(x => intents.Contains(x.IntentId)).ExecuteDeleteAsync();
        await db.Decisions.Where(x => intents.Contains(x.IntentId)).ExecuteDeleteAsync();
        await db.AbuseReports.Where(x => intents.Contains(x.IntentId) || x.ReporterId == id || x.SubjectId == id).ExecuteDeleteAsync();
        await db.Intents.Where(i => i.RecipientId == id || i.SenderId == id).ExecuteDeleteAsync();

        // Direct messages.
        var conversations = db.Conversations.Where(c => c.AId == id || c.BId == id).Select(c => c.Id);
        await db.DirectMessages.Where(x => conversations.Contains(x.ConversationId)).ExecuteDeleteAsync();
        await db.DirectMessages.Where(x => x.ById == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ById, (string?)null));
        await db.Conversations.Where(c => c.AId == id || c.BId == id).ExecuteDeleteAsync();
        await db.Blocks.Where(b => b.MemberId == id || b.BlockedId == id).ExecuteDeleteAsync();

        // Posts, with everyone's likes and comments on them, and this member's own elsewhere.
        var posts = db.Posts.Where(p => p.AuthorId == id).Select(p => p.Id);
        await db.PostLikes.Where(l => l.MemberId == id || posts.Contains(l.PostId)).ExecuteDeleteAsync();
        await db.PostComments.Where(c => c.AuthorId == id || posts.Contains(c.PostId)).ExecuteDeleteAsync();
        await db.Notifications.Where(n => n.MemberId == id || n.ActorId == id || (n.PostId != null && posts.Contains(n.PostId.Value))).ExecuteDeleteAsync();
        await db.Posts.Where(p => p.AuthorId == id).ExecuteDeleteAsync();

        // Jobs with every application to them, and this person's own applications elsewhere.
        var jobs = db.Jobs.Where(j => j.CompanyId == id).Select(j => j.Id);
        await db.JobApplications.Where(a => a.MemberId == id || jobs.Contains(a.JobId)).ExecuteDeleteAsync();
        await db.JobApplications.Where(a => a.ById == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.ById, (string?)null));
        await db.Notifications.Where(n => n.JobId != null && jobs.Contains(n.JobId.Value)).ExecuteDeleteAsync();
        await db.Jobs.Where(j => j.CompanyId == id).ExecuteDeleteAsync();
        await db.Jobs.Where(j => j.CreatedById == id).ExecuteUpdateAsync(s => s.SetProperty(j => j.CreatedById, (string?)null));

        // Reports about them and what was decided go; reports they made stay useful without their name.
        await db.Reports.Where(r => r.SubjectId == id).ExecuteDeleteAsync();
        await db.Reports.Where(r => r.ReporterId == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.ReporterId, ""));
        await db.Reports.Where(r => r.HandledById == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.HandledById, (string?)null));
        await db.ModerationLog.Where(x => x.SubjectId == id).ExecuteDeleteAsync();
        await db.ModerationLog.Where(x => x.AdminId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.AdminId, ""));

        // The graph.
        await db.Relationships.Where(r => r.MemberId == id || r.OtherId == id).ExecuteDeleteAsync();
        await db.ConnectionRequests.Where(r => r.FromId == id || r.ToId == id).ExecuteDeleteAsync();
        await db.CompanyFollows.Where(f => f.CompanyId == id || f.MemberId == id).ExecuteDeleteAsync();
        await db.OrgAdmins.Where(a => a.OrgId == id || a.MemberId == id).ExecuteDeleteAsync();
        await db.Members.Where(m => m.OrgId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OrgId, (string?)null));
        await db.Organizations.Where(o => o.Id == id).ExecuteDeleteAsync();

        // Imported contacts, mail and sign-in tokens. Somebody else's contact entry for this person stays theirs, unlinked.
        await db.Contacts.Where(c => c.OwnerId == id).ExecuteDeleteAsync();
        await db.Contacts.Where(c => c.JoinedMemberId == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.JoinedMemberId, (string?)null).SetProperty(c => c.Status, "new"));
        await db.Outbox.Where(o => o.OwnerId == id || (email != null && o.To == email)).ExecuteDeleteAsync();
        await db.EmailTokens.Where(t => t.MemberId == id).ExecuteDeleteAsync();
        await db.AiUsage.Where(u => u.MemberId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.MemberId, (string?)null));
        // API keys (also ones they made for a company page: an admin who left must not keep a way in) and webhooks.
        await db.ApiKeys.Where(k => k.MemberId == id || k.CreatedById == id).ExecuteDeleteAsync();
        var hooks = db.Webhooks.Where(w => w.MemberId == id || w.CreatedById == id).Select(w => w.Id);
        await db.WebhookDeliveries.Where(d => hooks.Contains(d.WebhookId)).ExecuteDeleteAsync();
        await db.Webhooks.Where(w => w.MemberId == id || w.CreatedById == id).ExecuteDeleteAsync();
        await db.Photos.Where(p => p.MemberId == id).ExecuteDeleteAsync();
        await db.Policies.Where(p => p.OwnerId == id).ExecuteDeleteAsync();
        await db.Members.Where(m => m.Id == id).ExecuteDeleteAsync();
    }
}
