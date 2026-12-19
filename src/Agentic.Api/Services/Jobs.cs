using System.Text.Json;
using System.Text.Json.Nodes;
using Agentic.Api.Data;
using Agentic.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

public sealed record JobBody(string? Title, string? Location, string? Mode, string? Type, string? Pay, string? Description, List<string>? Must, List<string>? Nice);
public sealed record ApplyAnswer(string? Answer, string? Note);
public sealed record ApplyBody(string? Letter, List<ApplyAnswer>? Answers);
public sealed record ApplicationDecision(string? Status, string? Note);

/// <summary>How one requirement of the job compares with what the applicant said and what their profile shows.</summary>
/// <param name="Result">met (yes, and the profile or an example supports it) · claimed (yes, nothing to support it) · partly · no</param>
public sealed record MatchItem(string Requirement, bool Must, string Result, string Note, bool InProfile);

/// <summary>Compares an application with the posting by fixed rules. It sorts the list for the company and shows the
/// reasons; it never rejects anybody, and the language model has no say in it.</summary>
public static class JobMatch
{
    public static readonly string[] Answers = ["yes", "partly", "no"];

    public static (int? score, List<MatchItem> items) Evaluate(IReadOnlyList<string> must, IReadOnlyList<string> nice, IReadOnlyList<ApplyAnswer> answers, string profileText)
    {
        var all = must.Select(r => (r, must: true)).Concat(nice.Select(r => (r, must: false))).ToList();
        var items = new List<MatchItem>();
        double got = 0, max = 0;
        for (var i = 0; i < all.Count; i++)
        {
            var (req, isMust) = all[i];
            var a = i < answers.Count ? answers[i] : new ApplyAnswer("no", null);
            var note = (a.Note ?? "").Trim();
            var inProfile = Mentions(profileText, req);
            var result = a.Answer switch { "yes" => inProfile || note.Length >= 15 ? "met" : "claimed", "partly" => "partly", _ => "no" };
            var weight = isMust ? 2.0 : 1.0;
            max += weight;
            got += weight * (result switch { "met" => 1.0, "claimed" => 0.6, "partly" => 0.5, _ => 0.0 });
            items.Add(new MatchItem(req, isMust, result, note, inProfile));
        }
        return (max == 0 ? null : (int)Math.Round(100 * got / max), items);
    }

    /// <summary>Words that say nothing about what is required.</summary>
    private static readonly string[] Filler = ["experience", "knowledge", "skill", "year", "good", "least", "minimum", "have", "iskustvo", "znanje", "poznavanje", "godina", "godine", "najmanje", "dobro"];

    /// <summary>At least 60% of the requirement's words appear in the profile.</summary>
    public static bool Mentions(string profileText, string requirement)
    {
        var want = MemberDirectory.Words(requirement);
        want.ExceptWith(Filler);
        if (want.Count == 0) return false;
        var have = MemberDirectory.Words(profileText);
        return want.Count(w => have.Any(h => Same(w, h))) >= Math.Ceiling(want.Count * 0.6);
    }

    /// <summary>The same word, allowing for different endings ("kuvanje" and "kuvar", "accounting" and "accountant").</summary>
    private static bool Same(string a, string b)
    {
        if (a == b) return true;
        var min = Math.Min(a.Length, b.Length);
        if (min < 4) return false;
        var n = 0;
        while (n < min && a[n] == b[n]) n++;
        return n >= Math.Max(4, min - 2);
    }
}

/// <summary>Jobs: companies post them on their page, people apply with their profile, the company decides.</summary>
public sealed class Jobs(AgenticDb db, EmailOptions email, IAgentModel ai, IConfiguration config)
{
    public const int OpenDays = 60, MaxOpenPerCompany = 50, AppliesPerDay = 25;
    public static readonly string[] Modes = ["onsite", "hybrid", "remote"];
    public static readonly string[] Types = ["full-time", "part-time", "contract", "temporary", "internship"];
    /// <summary>What the company can set. "new" is where every application starts.</summary>
    public static readonly string[] Statuses = ["new", "shortlisted", "interview", "hired", "rejected"];
    private static readonly string[] Open = ["new", "shortlisted", "interview"];

    private string Base => (config["App:PublicUrl"] is { Length: > 0 } u ? u : "http://localhost:5320").TrimEnd('/');

    private async Task<bool> Manages(string actingOrPerson, string companyId) =>
        actingOrPerson == companyId || await db.OrgAdmins.AnyAsync(a => a.OrgId == companyId && a.MemberId == actingOrPerson);

    private static List<string> List(string json) => JsonSerializer.Deserialize<List<string>>(json) ?? [];

    // ---------- postings ----------

    private static string? Fill(JobPosting j, JobBody b)
    {
        static string Clean(string? s) => (s ?? "").Trim();
        static List<string> Lines(List<string>? l) => (l ?? []).Select(Clean).Where(x => x.Length > 0).Distinct().ToList();
        var title = Clean(b.Title);
        var text = Clean(b.Description);
        var must = Lines(b.Must);
        var nice = Lines(b.Nice).Except(must).ToList();
        if (title.Length is < 3 or > 100) return "Enter the job title (3 to 100 characters).";
        if (text.Length is < 40 or > 6000) return "Describe the job in 40 to 6,000 characters: what the person will do and for whom.";
        if (!Modes.Contains(b.Mode)) return "Choose where the work is done.";
        if (!Types.Contains(b.Type)) return "Choose the type of employment.";
        if (Clean(b.Location).Length > 80) return "Keep the location under 80 characters.";
        if (b.Mode != "remote" && Clean(b.Location).Length < 2) return "Enter the location.";
        if (Clean(b.Pay).Length > 80) return "Keep the pay under 80 characters.";
        if (must.Count > 8 || nice.Count > 8) return "Use up to 8 requirements and 8 nice-to-haves.";
        if (must.Concat(nice).Any(r => r.Length > 160)) return "Keep each requirement under 160 characters.";
        j.Title = title; j.Description = text; j.Mode = b.Mode!; j.Type = b.Type!;
        j.Location = Clean(b.Location); j.Pay = Clean(b.Pay) is { Length: > 0 } p ? p : null;
        j.MustJson = JsonSerializer.Serialize(must); j.NiceJson = JsonSerializer.Serialize(nice);
        return null;
    }

    public async Task<(JobPosting? job, string? error)> Create(string companyId, string actorId, JobBody body)
    {
        var company = await db.Members.FindAsync(companyId);
        if (company is not { Kind: "company" }) return (null, "Jobs are posted by a company page. Switch to your company first.");
        var now = DateTime.UtcNow;
        if (await db.Jobs.CountAsync(j => j.CompanyId == companyId && j.ClosedAt == null && j.ExpiresAt > now) >= MaxOpenPerCompany) return (null, "A company can have up to " + MaxOpenPerCompany + " open jobs.");
        var job = new JobPosting { CompanyId = companyId, CreatedById = actorId, CreatedAt = now, ExpiresAt = now.AddDays(OpenDays) };
        if (Fill(job, body) is { } error) return (null, error);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return (job, null);
    }

    private async Task<JobPosting?> Managed(string me, long id) => await db.Jobs.FindAsync(id) is { } j && await Manages(me, j.CompanyId) ? j : null;

    /// <summary>Null when fine, "" when there is no such job for this person, otherwise the problem.</summary>
    public async Task<string?> Update(string me, long id, JobBody body)
    {
        if (await Managed(me, id) is not { } j) return "";
        // People answered these exact requirements, so they stay as they were.
        if (await db.JobApplications.AnyAsync(a => a.JobId == id) &&
            (!List(j.MustJson).SequenceEqual((body.Must ?? []).Select(x => x.Trim()).Where(x => x.Length > 0)) || !List(j.NiceJson).SequenceEqual((body.Nice ?? []).Select(x => x.Trim()).Where(x => x.Length > 0))))
            return "People have already applied, so the requirements can’t change. You can edit everything else, or close this job and post a new one.";
        if (Fill(j, body) is { } error) return error;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<bool> SetOpen(string me, long id, bool open)
    {
        if (await Managed(me, id) is not { } j) return false;
        var now = DateTime.UtcNow;
        j.ClosedAt = open ? null : j.ClosedAt ?? now;
        if (open) j.ExpiresAt = now.AddDays(OpenDays);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> Delete(string me, long id)
    {
        if (await Managed(me, id) is null) return false;
        await Remove(db, id);
        return true;
    }

    /// <summary>The posting with its applications and notifications. Also used by moderators.</summary>
    public static async Task Remove(AgenticDb db, long id)
    {
        await db.JobApplications.Where(a => a.JobId == id).ExecuteDeleteAsync();
        await db.Notifications.Where(n => n.JobId == id).ExecuteDeleteAsync();
        await db.Jobs.Where(j => j.Id == id).ExecuteDeleteAsync();
    }

    /// <summary>Postings people can see: open, not expired, from a company that is neither suspended nor blocked.</summary>
    private IQueryable<JobPosting> Visible(string me)
    {
        var now = DateTime.UtcNow;
        return db.Jobs.AsNoTracking().Where(j => j.ClosedAt == null && j.ExpiresAt > now && !db.HiddenFrom(me).Contains(j.CompanyId));
    }

    public async Task<List<object>> Search(string me, string? q, string? mode, string? type, string? company, long? before)
    {
        var query = Visible(me);
        // On its own page a company also sees the closed ones.
        if (company is { Length: > 0 }) query = me.Length > 0 && await Manages(me, company) ? db.Jobs.AsNoTracking().Where(j => j.CompanyId == company) : query.Where(j => j.CompanyId == company);
        if (mode is { Length: > 0 }) query = query.Where(j => j.Mode == mode);
        if (type is { Length: > 0 }) query = query.Where(j => j.Type == type);
        if (before is long b) query = query.Where(j => j.Id < b);
        var list = await query.OrderByDescending(j => j.Id).Take(500).ToListAsync();
        var companies = await Cards(list.Select(j => j.CompanyId));
        foreach (var w in (q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8))
            list = list.Where(j => string.Join(' ', j.Title, j.Location, j.Description, j.MustJson, companies.TryGetValue(j.CompanyId, out var c) ? (string?)c["name"] : "").Contains(w, StringComparison.OrdinalIgnoreCase)).ToList();
        list = list.Take(30).ToList();
        var ids = list.Select(j => j.Id).ToList();
        var applied = (await db.JobApplications.Where(a => a.MemberId == me && ids.Contains(a.JobId)).Select(a => a.JobId).ToListAsync()).ToHashSet();
        var counts = company is { Length: > 0 } && me.Length > 0 && await Manages(me, company)
            ? await db.JobApplications.Where(a => ids.Contains(a.JobId)).GroupBy(a => a.JobId).Select(g => new { g.Key, All = g.Count(), New = g.Count(a => a.Status == "new") }).ToDictionaryAsync(x => x.Key, x => (x.All, x.New))
            : null;
        return list.Where(j => companies.ContainsKey(j.CompanyId)).Select(j => (object)new
        {
            id = j.Id, title = j.Title, company = companies[j.CompanyId].DeepClone(), location = j.Location, mode = j.Mode, type = j.Type, pay = j.Pay, at = j.CreatedAt,
            open = IsOpen(j), applied = applied.Contains(j.Id),
            applications = counts is null ? (int?)null : counts.GetValueOrDefault(j.Id).All, fresh = counts is null ? (int?)null : counts.GetValueOrDefault(j.Id).New,
        }).ToList();
    }

    private static bool IsOpen(JobPosting j) => j.ClosedAt is null && j.ExpiresAt > DateTime.UtcNow;

    private async Task<Dictionary<string, JsonObject>> Cards(IEnumerable<string> ids)
    {
        var set = ids.Distinct().ToList();
        return (await db.Members.AsNoTracking().Where(m => set.Contains(m.Id)).ToListAsync()).ToDictionary(m => m.Id, Companies.Card);
    }

    /// <summary>One posting. Closed ones stay visible to the company and to people who applied.</summary>
    public async Task<object?> View(string me, long id)
    {
        var j = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !db.HiddenFrom(me).Contains(x.CompanyId));
        if (j is null) return null;
        var admin = me.Length > 0 && await Manages(me, j.CompanyId);
        var mine = me.Length == 0 ? null : await db.JobApplications.AsNoTracking().FirstOrDefaultAsync(a => a.JobId == id && a.MemberId == me);
        if (!IsOpen(j) && !admin && mine is null) return null;
        var company = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == j.CompanyId);
        if (company is null) return null;
        var viewer = me.Length == 0 ? null : await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == me && m.Kind == "person");
        var text = viewer is null ? "" : MemberDirectory.ProfileText(viewer);
        object Req(string r) => new { text = r, inProfile = viewer is not null && JobMatch.Mentions(text, r) };
        return new
        {
            id = j.Id, title = j.Title, company = Companies.Card(company), location = j.Location, mode = j.Mode, type = j.Type, pay = j.Pay, description = j.Description,
            must = List(j.MustJson).Select(Req), nice = List(j.NiceJson).Select(Req), at = j.CreatedAt, expiresAt = j.ExpiresAt, open = IsOpen(j), admin, canApply = viewer is not null && !admin,
            applications = admin ? await db.JobApplications.CountAsync(a => a.JobId == id) : (int?)null,
            mine = mine is null ? null : Mine(mine, j),
        };
    }

    private static object Mine(JobApplication a, JobPosting j) => new
    {
        id = a.Id, status = Public(a.Status, j), note = a.Note, at = a.At, statusAt = a.StatusAt, letter = a.Letter,
    };

    /// <summary>What the applicant sees. "new" and "shortlisted" look the same: the company is still deciding.</summary>
    private static string Public(string status, JobPosting j) => status is "new" or "shortlisted" ? IsOpen(j) ? "in-review" : "in-review-closed" : status;

    // ---------- applying ----------

    public async Task<string?> Apply(string me, long id, ApplyBody body)
    {
        var m = await db.Members.FindAsync(me);
        if (m is not { Kind: "person" }) return "Apply as yourself, not as a company page.";
        var j = await Visible(me).FirstOrDefaultAsync(x => x.Id == id);
        if (j is null) return "This job isn’t open any more.";
        if (await Manages(me, j.CompanyId)) return "You manage this company page, so you can’t apply to its jobs.";
        if (await db.JobApplications.AnyAsync(a => a.JobId == id && a.MemberId == me)) return "You’ve already applied for this job.";
        var now = DateTime.UtcNow;
        if (await db.JobApplications.CountAsync(a => a.MemberId == me && a.At > now.AddDays(-1)) >= AppliesPerDay) return "You applied for " + AppliesPerDay + " jobs today. Try again tomorrow.";
        var letter = (body.Letter ?? "").Trim();
        if (letter.Length is < 20 or > 3000) return "Write a few sentences about why you fit (20 to 3,000 characters).";
        List<string> must = List(j.MustJson), nice = List(j.NiceJson);
        var answers = (body.Answers ?? []).Select(a => new ApplyAnswer(a.Answer, Clip(a.Note, 400))).ToList();
        if (answers.Count != must.Count + nice.Count || answers.Any(a => !JobMatch.Answers.Contains(a.Answer))) return "Answer every requirement.";
        var (score, items) = JobMatch.Evaluate(must, nice, answers, MemberDirectory.ProfileText(m));
        // One email when nothing else is waiting on this job, not one per application.
        var first = !await db.JobApplications.AnyAsync(a => a.JobId == id && a.Status == "new");
        db.JobApplications.Add(new JobApplication
        {
            JobId = id, MemberId = me, Letter = letter, Score = score, MatchJson = JsonSerializer.Serialize(items, Json.Web), At = now,
            // The model only summarises. Text that tries to instruct it is left for people to read.
            BriefStatus = ai.Enabled && PolicyEngine.DetectInjection(letter + " " + string.Join(' ', answers.Select(a => a.Note))) is null ? "pending" : null,
        });
        db.Notifications.Add(new Notification { MemberId = j.CompanyId, Kind = "application", ActorId = me, JobId = id, CreatedAt = now });
        if (first)
            foreach (var a in await db.Members.Where(x => x.Email != null && x.EmailVerified && db.OrgAdmins.Any(o => o.OrgId == j.CompanyId && o.MemberId == x.Id)).ToListAsync())
                db.Outbox.Add(Mail.Compose("application", a, email, "New application: " + j.Title, "Hi " + a.Name.Split(' ')[0] + ",",
                    [m.Name + " applied for " + j.Title + ". Your AI assistant compared the application with the requirements; the decision is yours."], ("See applications", Base + "/#job." + id),
                    "You get one email when applications start waiting, not one per application."));
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>Withdrawing removes the application for the company too.</summary>
    public async Task<bool> Withdraw(string me, long id)
    {
        await db.Notifications.Where(n => n.JobId == id && n.ActorId == me && n.Kind == "application").ExecuteDeleteAsync();
        return await db.JobApplications.Where(a => a.JobId == id && a.MemberId == me).ExecuteDeleteAsync() > 0;
    }

    public async Task<List<object>> MyApplications(string me)
    {
        var list = await (from a in db.JobApplications.AsNoTracking() join j in db.Jobs.AsNoTracking() on a.JobId equals j.Id where a.MemberId == me orderby a.Id descending select new { a, j }).Take(200).ToListAsync();
        var companies = await Cards(list.Select(x => x.j.CompanyId));
        return list.Where(x => companies.ContainsKey(x.j.CompanyId)).Select(x => (object)new
        {
            jobId = x.j.Id, title = x.j.Title, company = companies[x.j.CompanyId].DeepClone(), location = x.j.Location, mode = x.j.Mode, type = x.j.Type,
            status = Public(x.a.Status, x.j), note = x.a.Note, at = x.a.At, statusAt = x.a.StatusAt,
        }).ToList();
    }

    // ---------- deciding ----------

    /// <summary>Everyone who applied, best match first. Nobody is left out or rejected by the score.</summary>
    public async Task<List<object>?> Applications(string me, long id)
    {
        if (await Managed(me, id) is not { } j) return null;
        var list = await db.JobApplications.AsNoTracking().Where(a => a.JobId == id && !db.HiddenFrom(j.CompanyId).Contains(a.MemberId)).OrderByDescending(a => a.Score).ThenBy(a => a.Id).Take(1000).ToListAsync();
        var people = await Cards(list.Select(a => a.MemberId));
        return list.Where(a => people.ContainsKey(a.MemberId)).Select(a => (object)new
        {
            id = a.Id, by = people[a.MemberId], status = a.Status, note = a.Note, at = a.At, letter = a.Letter, score = a.Score,
            match = JsonNode.Parse(a.MatchJson), brief = a.BriefStatus == "ready" && a.BriefJson is not null ? JsonNode.Parse(a.BriefJson) : null, briefPending = a.BriefStatus == "pending",
        }).ToList();
    }

    public async Task<(long jobId, string? error)> Decide(string me, string actorId, long applicationId, ApplicationDecision body)
    {
        var a = await db.JobApplications.FindAsync(applicationId);
        if (a is null || await Managed(me, a.JobId) is not { } j) return (0, "");
        if (!Statuses.Contains(body.Status)) return (a.JobId, "Unknown status.");
        var note = Clip(body.Note, 1000) is { Length: > 0 } n ? n : null;
        var changed = a.Status != body.Status;
        a.Status = body.Status!; a.Note = note; a.ById = actorId; a.StatusAt = DateTime.UtcNow;
        // The applicant hears about real steps. Putting somebody on the shortlist stays inside the company.
        if (changed && (a.Status is "interview" or "hired" or "rejected"))
        {
            var company = await db.Members.FindAsync(j.CompanyId);
            var to = await db.Members.FindAsync(a.MemberId);
            db.Notifications.Add(new Notification { MemberId = a.MemberId, Kind = "job-" + a.Status, ActorId = j.CompanyId, JobId = j.Id, CreatedAt = DateTime.UtcNow });
            if (to?.Email is not null && to.EmailVerified && company is not null)
            {
                var (subject, what) = a.Status switch
                {
                    "interview" => (company.Name + " wants to talk to you", company.Name + " read your application for " + j.Title + " and wants to talk to you. You can write to each other in Messages."),
                    "hired" => ("You got the job: " + j.Title, company.Name + " chose you for " + j.Title + ". Congratulations!"),
                    _ => ("Your application for " + j.Title, company.Name + " read your application for " + j.Title + " and decided to go on with other candidates."),
                };
                db.Outbox.Add(Mail.Compose("job-status", to, email, subject, "Hi " + to.Name.Split(' ')[0] + ",", note is null ? [what] : [what, "“" + note + "”"],
                    ("Open the job", Base + "/#job." + j.Id), "You get this because you applied for this job on Knockero."));
            }
        }
        await db.SaveChangesAsync();
        return (j.Id, null);
    }

    /// <summary>Applicant and company can write to each other while the application is open.</summary>
    public static Task<bool> Linked(AgenticDb db, string x, string y) =>
        db.JobApplications.AnyAsync(a => a.Status != "rejected" &&
            ((a.MemberId == x && a.Status != "new" && a.Status != "shortlisted" && db.Jobs.Any(j => j.Id == a.JobId && j.CompanyId == y)) ||
             (a.MemberId == y && db.Jobs.Any(j => j.Id == a.JobId && j.CompanyId == x))));

    private static string Clip(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }
}

/// <summary>Writes the summaries of applications in the background (only with a Claude key).</summary>
public sealed class ApplicationBriefWorker(IServiceScopeFactory scopes, IAgentModel ai, IConfiguration config, ILogger<ApplicationBriefWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!ai.Enabled) return;
        while (!stop.IsCancellationRequested)
        {
            try { await RunOnce(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Application briefs failed"); }
            try { await Task.Delay(config.GetValue("Ai:PollMs", 3000), stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task RunOnce(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AgenticDb>();
        foreach (var a in await db.JobApplications.Where(x => x.BriefStatus == "pending").OrderBy(x => x.Id).Take(5).ToListAsync(ct))
        {
            var j = await db.Jobs.FindAsync([a.JobId], ct);
            var m = await db.Members.FindAsync([a.MemberId], ct);
            var bullets = j is null || m is null ? null : await ai.Application(new ApplicationInput(
                j.Title, j.Description, MemberDirectory.ProfileText(m), a.Letter, JsonSerializer.Deserialize<List<MatchItem>>(a.MatchJson, Json.Web) ?? []), j.CompanyId, ct);
            // Withdrawn or deleted while the model was writing: nothing to save.
            var json = bullets is null ? null : JsonSerializer.Serialize(bullets, Json.Web);
            await db.JobApplications.Where(x => x.Id == a.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.BriefJson, json).SetProperty(x => x.BriefStatus, json == null ? "failed" : "ready"), ct);
        }
    }
}
