using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Agentic.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

public sealed record ImportResult(int Rows, int Added, int Updated, int WithEmail, int OnNetwork);

/// <summary>Imports a member's LinkedIn connections and makes personal invitation links. Knockero never writes to these
/// people itself: the member sends the link from their own email or LinkedIn, to people they know.</summary>
public sealed class Contacts(AgentCore core)
{
    private AgenticDb Db => core.Db;
    public const int MaxRows = 30_000;

    // ---------- import ----------

    /// <summary>Accepts the whole LinkedIn data archive (.zip) or just its Connections.csv.</summary>
    public static (string? csv, string? error) ReadUpload(byte[] data)
    {
        if (data.Length == 0) return (null, "The file is empty.");
        if (data.Length > 4 && data[0] == 'P' && data[1] == 'K')
        {
            try
            {
                using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
                var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("Connections.csv", StringComparison.OrdinalIgnoreCase));
                if (entry is null) return (null, "This archive has no Connections.csv. In LinkedIn’s data export choose “Connections”, or upload the CSV itself.");
                if (entry.Length > 20_000_000) return (null, "Connections.csv is too large.");
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return (reader.ReadToEnd(), null);
            }
            catch (InvalidDataException) { return (null, "That zip file can’t be read."); }
        }
        using var text = new StreamReader(new MemoryStream(data), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return (text.ReadToEnd(), null);
    }

    public sealed record Row(string First, string Last, string? Email, string? Company, string? Position, string? Url, string? ConnectedOn);

    /// <summary>LinkedIn's Connections.csv: a few "Notes:" lines, then
    /// <c>First Name,Last Name,URL,Email Address,Company,Position,Connected On</c>.</summary>
    public static (List<Row> rows, string? error) ParseLinkedIn(string csv)
    {
        var records = Csv(csv);
        var headerAt = records.FindIndex(r => r.Any(c => c.Trim().Equals("First Name", StringComparison.OrdinalIgnoreCase)) && r.Any(c => c.Trim().Equals("Last Name", StringComparison.OrdinalIgnoreCase)));
        if (headerAt < 0) return ([], "This doesn’t look like LinkedIn’s Connections.csv (no “First Name, Last Name” header).");
        var header = records[headerAt].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(params string[] names) => names.Select(n => header.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int first = Col("first name"), last = Col("last name"), url = Col("url", "profile url"), mail = Col("email address", "email"),
            company = Col("company"), position = Col("position"), connected = Col("connected on");
        string? Get(List<string> r, int i) => i >= 0 && i < r.Count && r[i].Trim().Length > 0 ? r[i].Trim() : null;

        var rows = new List<Row>();
        foreach (var r in records.Skip(headerAt + 1))
        {
            var f = Get(r, first) ?? ""; var l = Get(r, last) ?? "";
            if (f.Length == 0 && l.Length == 0) continue;
            var e = Get(r, mail);
            if (e is not null && !Accounts.LooksLikeEmail(Accounts.NormalizeEmail(e))) e = null;
            rows.Add(new Row(Cut(f, 80)!, Cut(l, 80)!, e is null ? null : Accounts.NormalizeEmail(e), Cut(Get(r, company), 120), Cut(Get(r, position), 160), NormalizeUrl(Get(r, url)), Cut(Get(r, connected), 40)));
            if (rows.Count > MaxRows) return ([], "That file has more than " + MaxRows.ToString("N0") + " connections.");
        }
        if (rows.Count == 0) return ([], "No connections found in that file.");
        return (rows, null);
    }

    public async Task<(ImportResult? result, string? error)> Import(string ownerId, byte[] data)
    {
        var (csv, readError) = ReadUpload(data);
        if (csv is null) return (null, readError);
        var (rows, parseError) = ParseLinkedIn(csv);
        if (parseError is not null) return (null, parseError);

        // Your own address can be in the export (for example a second account); never import yourself.
        var ownEmail = (await Db.Members.FindAsync(ownerId))?.Email;
        if (ownEmail is not null) rows = rows.Where(r => r.Email != ownEmail).ToList();
        var existing = await Db.Contacts.Where(c => c.OwnerId == ownerId).ToListAsync();
        var byKey = new Dictionary<string, Contact>();
        foreach (var c in existing) byKey.TryAdd(Key(c.LinkedInUrl, c.Email, c.FirstName, c.LastName, c.Company), c);

        int added = 0, updated = 0;
        var now = DateTime.UtcNow;
        foreach (var r in rows)
        {
            var key = Key(r.Url, r.Email, r.First, r.Last, r.Company);
            if (byKey.TryGetValue(key, out var c))
            {
                c.FirstName = r.First; c.LastName = r.Last; c.Company = r.Company; c.Position = r.Position; c.ConnectedOn = r.ConnectedOn;
                c.Email = r.Email ?? c.Email;
                updated++;
                continue;
            }
            c = new Contact { OwnerId = ownerId, FirstName = r.First, LastName = r.Last, Email = r.Email, Company = r.Company, Position = r.Position, LinkedInUrl = r.Url, ConnectedOn = r.ConnectedOn, ImportedAt = now };
            Db.Contacts.Add(c);
            byKey[key] = c;
            added++;
        }
        await Db.SaveChangesAsync();
        await MarkMembers(ownerId);
        var mine = Db.Contacts.Where(c => c.OwnerId == ownerId);
        return (new ImportResult(rows.Count, added, updated, await mine.CountAsync(c => c.Email != null), await mine.CountAsync(c => c.Status == "member" || c.Status == "joined")), null);
    }

    /// <summary>Contacts whose email already belongs to a member are not invited again.</summary>
    private async Task MarkMembers(string ownerId)
    {
        var emails = await Db.Contacts.Where(c => c.OwnerId == ownerId && c.Email != null && (c.Status == "new" || c.Status == "invited")).Select(c => c.Email!).ToListAsync();
        if (emails.Count == 0) return;
        var members = await Db.Members.Where(m => m.Email != null && emails.Contains(m.Email)).ToDictionaryAsync(m => m.Email!, m => m.Id);
        if (members.Count == 0) return;
        foreach (var c in await Db.Contacts.Where(c => c.OwnerId == ownerId && c.Email != null && members.Keys.Contains(c.Email)).ToListAsync())
        {
            if (c.Status is "new" or "invited") { c.Status = "member"; c.JoinedMemberId = members[c.Email!]; }
        }
        await Db.SaveChangesAsync();
    }

    // ---------- list ----------

    public async Task<object> List(string ownerId)
    {
        await MarkMembers(ownerId);
        var list = await Db.Contacts.AsNoTracking().Where(c => c.OwnerId == ownerId).OrderBy(c => c.FirstName).ThenBy(c => c.LastName).ToListAsync();
        return new
        {
            summary = new
            {
                total = list.Count,
                withEmail = list.Count(c => c.Email is not null),
                invited = list.Count(c => c.Status == "invited"),
                joined = list.Count(c => c.Status == "joined"),
                onNetwork = list.Count(c => c.Status == "member"),
                optedOut = list.Count(c => c.Status == "opted_out"),
            },
            contacts = list.Select(c => new
            {
                id = c.Id,
                first = c.FirstName,
                last = c.LastName,
                email = c.Email,
                company = c.Company,
                position = c.Position,
                url = c.LinkedInUrl,
                connectedOn = c.ConnectedOn,
                status = c.Status,
                invitedAt = c.InvitedAt,
                memberId = c.JoinedMemberId,
            }),
        };
    }

    /// <summary>The owner's own contacts matching a name, company, position or email (for the global search box).</summary>
    public async Task<List<object>> Search(string ownerId, string? query, int take = 5)
    {
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length < 2) return [];
        var hits = await Db.Contacts.AsNoTracking()
            .Where(c => c.OwnerId == ownerId && (
                (c.FirstName + " " + c.LastName).ToLower().Contains(q) ||
                (c.Company ?? "").ToLower().Contains(q) ||
                (c.Position ?? "").ToLower().Contains(q) ||
                (c.Email ?? "").Contains(q)))
            // People who are already here first, then those you can email, then the rest.
            .OrderByDescending(c => c.Status == "joined" || c.Status == "member")
            .ThenByDescending(c => c.Email != null)
            .ThenBy(c => c.FirstName).ThenBy(c => c.LastName)
            .Take(Math.Clamp(take, 1, 10))
            .ToListAsync();
        return hits.Select(c => (object)new
        {
            id = c.Id, first = c.FirstName, last = c.LastName, company = c.Company, position = c.Position,
            hasEmail = c.Email is not null, url = c.LinkedInUrl, status = c.Status, memberId = c.JoinedMemberId,
        }).ToList();
    }

    // ---------- invite ----------

    /// <summary>A personal invitation the member sends from their own email or LinkedIn. No url for people who are
    /// already here or who asked not to be invited.</summary>
    public async Task<object?> Link(string ownerId, int id, string baseUrl)
    {
        var c = await Db.Contacts.FirstOrDefaultAsync(x => x.OwnerId == ownerId && x.Id == id);
        if (c is null) return null;
        if (c.Status is "new" or "invited" && c.Email is not null)
        {
            var hash = EmailHash(c.Email);
            if (await Db.OptOuts.AnyAsync(o => o.EmailHash == hash)) c.Status = "opted_out";
        }
        if (c.Status is "new" or "invited") c.InviteCode ??= NewCode();
        await Db.SaveChangesAsync();
        if (c.Status is not ("new" or "invited")) return new { url = (string?)null, subject = (string?)null, message = (string?)null, status = c.Status };
        var url = InviteUrl(baseUrl, c.InviteCode!);
        var brand = core.Catalog.BrandName;
        var message = "Hi " + c.FirstName + ",\n\nI’ve moved my inbound business requests to " + brand +
            ": an AI agent I control screens them, so the relevant ones get my full attention. Setting up your own agent takes two minutes, and this link connects us there:\n\n" + url;
        return new { url, subject = "Connecting on " + brand, message, status = c.Status };
    }

    /// <summary>The member opened or copied the invitation; the list shows when.</summary>
    public async Task<bool> Shared(string ownerId, int id)
    {
        var c = await Db.Contacts.FirstOrDefaultAsync(x => x.OwnerId == ownerId && x.Id == id);
        if (c is null || c.Status is not ("new" or "invited")) return false;
        c.Status = "invited";
        c.InvitedAt = DateTime.UtcNow;
        c.InviteCount++;
        await Db.SaveChangesAsync();
        return true;
    }

    public async Task<int> DeleteAll(string ownerId)
    {
        var all = await Db.Contacts.Where(c => c.OwnerId == ownerId).ToListAsync();
        Db.Contacts.RemoveRange(all);
        await Db.SaveChangesAsync();
        return all.Count;
    }

    // ---------- the invited person's side ----------

    public async Task<(Contact contact, Member inviter)?> FindInvite(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64) return null;
        var c = await Db.Contacts.FirstOrDefaultAsync(x => x.InviteCode == code);
        if (c is null || c.Status is "joined" or "opted_out") return null;
        var inviter = await Db.Members.FindAsync(c.OwnerId);
        return inviter is null ? null : (c, inviter);
    }

    public async Task<bool> OptOut(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64) return false;
        var c = await Db.Contacts.FirstOrDefaultAsync(x => x.InviteCode == code);
        if (c is null) return false;
        c.Status = "opted_out";
        if (c.Email is not null)
        {
            var hash = EmailHash(c.Email);
            if (!await Db.OptOuts.AnyAsync(o => o.EmailHash == hash)) Db.OptOuts.Add(new EmailOptOut { EmailHash = hash, CreatedAt = DateTime.UtcNow });
            // Nobody else's import can make an invitation for this address again.
            foreach (var other in await Db.Contacts.Where(x => x.Email == c.Email && (x.Status == "new" || x.Status == "invited")).ToListAsync()) other.Status = "opted_out";
        }
        await Db.SaveChangesAsync();
        return true;
    }

    /// <summary>After sign-up through an invite: the code is used up and both agents know each other.</summary>
    public async Task Accept(Contact c, Member joined)
    {
        c.Status = "joined";
        c.JoinedMemberId = joined.Id;
        c.InviteCode = null;
        foreach (var (a, b) in new[] { (joined.Id, c.OwnerId), (c.OwnerId, joined.Id) })
            if (!await Db.Relationships.AnyAsync(r => r.MemberId == a && r.OtherId == b))
                Db.Relationships.Add(new Relationship { MemberId = a, OtherId = b, Degree = "1st", Prior = 1, Mutuals = 0 });
        // Others who imported the same person see them as already on the network.
        if (joined.Email is not null)
            foreach (var other in await Db.Contacts.Where(x => x.Id != c.Id && x.Email == joined.Email && (x.Status == "new" || x.Status == "invited")).ToListAsync())
            { other.Status = "member"; other.JoinedMemberId = joined.Id; }
        await Db.SaveChangesAsync();
    }

    // ---------- helpers ----------

    public static string InviteUrl(string baseUrl, string code) => baseUrl.TrimEnd('/') + "/#invite." + code;

    private static string NewCode() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string EmailHash(string email) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Accounts.NormalizeEmail(email))));

    private static string Key(string? url, string? email, string first, string last, string? company) =>
        url is not null ? "u:" + url : email is not null ? "e:" + email : "n:" + (first + " " + last + " " + company).ToLowerInvariant();

    private static string? NormalizeUrl(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return null;
        if (!u.Host.EndsWith("linkedin.com", StringComparison.OrdinalIgnoreCase)) return null;
        return ("https://www.linkedin.com" + u.AbsolutePath.TrimEnd('/')).ToLowerInvariant();
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;

    /// <summary>RFC 4180 CSV: quoted fields, doubled quotes, newlines inside quotes.</summary>
    public static List<List<string>> Csv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '"' when field.Length == 0: quoted = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n': row.Add(field.ToString()); field.Clear(); rows.Add(row); row = []; break;
                default: field.Append(ch); break;
            }
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }
}
