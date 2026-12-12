using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Agentic.Api.Data;
using Agentic.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

/// <summary>What happened, queued for every webhook that listens. Saved together with the change itself.</summary>
public static class WebhookEvents
{
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["intent.received"] = "Someone wrote to your agent",
        ["intent.decided"] = "Your agent decided what to do with it",
        ["intent.updated"] = "Something you sent was accepted, declined or got a question",
        ["message.received"] = "You got a direct message",
    };

    private static async Task Emit(AgenticDb db, string memberId, string type, Func<object> data)
    {
        var hooks = (await db.Webhooks.Where(w => w.MemberId == memberId && w.DisabledAt == null).ToListAsync()).Where(w => w.Events.Contains(type)).ToList();
        if (hooks.Count == 0) return;
        var body = Body(type, data());
        foreach (var w in hooks) Queue(db, w, type, body);
    }

    public static string Body(string type, object data) =>
        JsonSerializer.Serialize(new { id = "evt_" + Guid.CreateVersion7().ToString("N")[..24], type, created = DateTime.UtcNow, data }, Json.Protocol);

    public static void Queue(AgenticDb db, Webhook w, string type, string body) =>
        db.WebhookDeliveries.Add(new WebhookDelivery { WebhookId = w.Id, Event = type, Body = body, CreatedAt = DateTime.UtcNow, NextAt = DateTime.UtcNow });

    /// <summary>The recipient's view of something sent to them, with the private lane and score.</summary>
    public static object Received(Catalog catalog, Intent it) => new
    {
        intent_id = it.Id, from = new { name = it.SenderName, organization = it.SenderOrg, member_id = it.SenderId },
        category = it.Category, it.Promotional, plain_message = it.ViaMessage, it.Objective, value_proposition = it.ValueProp, it.Text, requested_action = it.RequestedAction,
        evidence = it.GetEvidence().Select(e => new { type = e.Type, value = e.Value }),
        lane = it.AgentState == "pending" ? null : it.EffectiveLane.ToUpperInvariant(), priority_score = it.Score,
        explanation = it.AgentWhy, status = it.Status ?? (it.AgentState == "pending" ? "in_review" : "open"), received_at = it.ReceivedAt,
    };

    public static Task Received(AgenticDb db, Catalog catalog, Intent it) => Emit(db, it.RecipientId, "intent.received", () => Received(catalog, it));
    public static Task Decided(AgenticDb db, Catalog catalog, Intent it) => Emit(db, it.RecipientId, "intent.decided", () => Received(catalog, it));

    /// <summary>To the sender: only that there is news. The status itself comes from GET /v1/intents/{id}.</summary>
    public static Task Updated(AgenticDb db, Intent it) => it.SenderId is null ? Task.CompletedTask
        : Emit(db, it.SenderId, "intent.updated", () => new { intent_id = it.Id, to = it.RecipientId, objective = it.Objective });

    public static Task Message(AgenticDb db, DirectMessage m, string to) =>
        Emit(db, to, "message.received", () => new { message_id = m.Id, from = m.FromId, text = m.Text, at = m.At });
}

public sealed record WebhookBody(string? Url, List<string>? Events);

/// <summary>A member's webhooks: add, list, test, remove.</summary>
public sealed class Webhooks(AgenticDb db, IConfiguration config)
{
    public const int Max = 10;
    private bool AllowLocal => config.GetValue("Webhooks:AllowLocal", false);

    public async Task<(Webhook? hook, string? error)> Add(string me, string? actorId, WebhookBody body)
    {
        if (!Uri.TryCreate((body.Url ?? "").Trim(), UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 || uri.AbsoluteUri.Length > 500) return (null, "Enter the full address, for example https://example.com/hooks/knockero.");
        if (uri.Scheme != "https" && !(AllowLocal && uri.Scheme == "http")) return (null, "Webhooks need an https:// address.");
        var events = (body.Events ?? []).Distinct().ToList();
        if (events.Count == 0) events = [.. WebhookEvents.All.Keys];
        if (events.FirstOrDefault(e => !WebhookEvents.All.ContainsKey(e)) is { } unknown) return (null, "Unknown event: " + unknown + ".");
        if (await db.Webhooks.CountAsync(w => w.MemberId == me) >= Max) return (null, "You can have " + Max + " webhooks. Remove one first.");
        var w = new Webhook { MemberId = me, CreatedById = actorId ?? me, Url = uri.AbsoluteUri, Events = events, Secret = "whsec_" + AgentCore.NewToken(), CreatedAt = DateTime.UtcNow };
        db.Webhooks.Add(w);
        await db.SaveChangesAsync();
        return (w, null);
    }

    public static object Shape(Webhook w, bool withSecret = false) => new
    {
        id = w.Id, url = w.Url, events = w.Events, active = w.DisabledAt is null, lastStatus = w.LastStatus, lastAt = w.LastAt, createdAt = w.CreatedAt, secret = withSecret ? w.Secret : null,
    };

    public async Task<List<object>> List(string me) => (await db.Webhooks.AsNoTracking().Where(w => w.MemberId == me).OrderBy(w => w.Id).ToListAsync()).Select(w => Shape(w)).ToList();

    /// <summary>Sends a test event, and turns a webhook that was switched off after failures back on.</summary>
    public async Task<bool> Test(string me, long id)
    {
        if (await db.Webhooks.FirstOrDefaultAsync(w => w.Id == id && w.MemberId == me) is not { } w) return false;
        w.DisabledAt = null; w.Failures = 0;
        WebhookEvents.Queue(db, w, "ping", WebhookEvents.Body("ping", new { message = "It works." }));
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> Remove(string me, long id)
    {
        var n = await db.Webhooks.Where(w => w.Id == id && w.MemberId == me).ExecuteDeleteAsync();
        if (n > 0) await db.WebhookDeliveries.Where(d => d.WebhookId == id).ExecuteDeleteAsync();
        return n > 0;
    }

    /// <summary>t=timestamp,v1=HMAC-SHA256 of "timestamp.body" with the webhook's secret.</summary>
    public static string Sign(string secret, string body, long unix) =>
        "t=" + unix + ",v1=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(unix + "." + body))).ToLowerInvariant();

    /// <summary>Members choose the address, so the server must not be talked into calling itself or its neighbours.</summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // Only global unicast, without the ranges that carry an IPv4 address inside (NAT64 lies outside 2000::/3, 6to4 and Teredo within).
            var global = (b[0] & 0xE0) == 0x20;
            var sixToFour = b[0] == 0x20 && b[1] == 0x02;
            var special = b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] is 0 or 2 || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8);
            return global && !sixToFour && !special;
        }
        return !(b[0] is 0 or 10 or 127 or >= 224
            || (b[0] == 100 && b[1] is >= 64 and <= 127) || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168) || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2) || (b[0] == 198 && b[1] is 18 or 19) || (b[0] == 198 && b[1] == 51 && b[2] == 100) || (b[0] == 203 && b[1] == 0 && b[2] == 113));
    }
}

/// <summary>Delivers queued events: a signed POST, retried with growing pauses for about a day.</summary>
public sealed class WebhookWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<WebhookWorker> log) : BackgroundService
{
    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(3), TimeSpan.FromHours(20)];
    /// <summary>Events in a row that failed for good before the webhook is turned off.</summary>
    private const int OffAfter = 5;
    private readonly int _pollMs = config.GetValue("Webhooks:PollMs", 2000);
    private readonly HttpClient _http = Client(config.GetValue("Webhooks:AllowLocal", false));

    private static HttpClient Client(bool allowLocal)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5), PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            // Checks the address that is really connected to, so a name can't point somewhere else between check and call.
            ConnectCallback = async (ctx, ct) =>
            {
                var ips = (await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct)).Where(ip => allowLocal || Webhooks.IsPublic(ip)).ToArray();
                if (ips.Length == 0) throw new HttpRequestException("The address does not lead to a public server.");
                var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await s.ConnectAsync(ips, ctx.DnsEndPoint.Port, ct); return new NetworkStream(s, ownsSocket: true); }
                catch { s.Dispose(); throw; }
            },
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { while (await RunOnce(DateTime.UtcNow, stoppingToken) > 0) { } }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Webhook deliveries failed"); }
            try { await Task.Delay(_pollMs, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task<int> RunOnce(DateTime now, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AgenticDb>();
        await db.WebhookDeliveries.Where(d => d.Status != "pending" && d.CreatedAt < now.AddDays(-7)).ExecuteDeleteAsync(ct);
        var batch = await db.WebhookDeliveries.Where(d => d.Status == "pending" && d.NextAt <= now).OrderBy(d => d.Id).Take(20).ToListAsync(ct);
        var ids = batch.Select(d => d.WebhookId).Distinct().ToList();
        var hooks = await db.Webhooks.Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);
        // One slow receiver must not hold up the others.
        await Parallel.ForEachAsync(batch.GroupBy(d => d.WebhookId), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (g, token) =>
        {
            if (!hooks.TryGetValue(g.Key, out var w) || w.DisabledAt is not null) { foreach (var d in g) d.Status = "failed"; return; }
            foreach (var d in g) await Deliver(w, d, now, token);
        });
        await db.SaveChangesAsync(ct);
        return batch.Count;
    }

    private async Task Deliver(Webhook w, WebhookDelivery d, DateTime now, CancellationToken ct)
    {
        var status = 0;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, w.Url) { Content = new StringContent(d.Body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Knockero-Signature", Webhooks.Sign(w.Secret, d.Body, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            req.Headers.TryAddWithoutValidation("User-Agent", "Knockero-Webhooks/1");
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            status = (int)res.StatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or SocketException && !ct.IsCancellationRequested)
        {
            log.LogInformation("Webhook {Id} could not be reached: {Message}", w.Id, e.Message);
        }
        w.LastStatus = status; w.LastAt = now;
        if (status is >= 200 and < 300) { d.Status = "sent"; w.Failures = 0; return; }
        if (d.Attempts < Pauses.Length) { d.NextAt = now + Pauses[d.Attempts]; d.Attempts++; return; }
        d.Status = "failed";
        if (++w.Failures >= OffAfter) w.DisabledAt = now;
    }

    public override void Dispose() { _http.Dispose(); base.Dispose(); }
}
