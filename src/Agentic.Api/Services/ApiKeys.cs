using System.Security.Claims;
using Agentic.Api.Data;
using Agentic.Api.Domain;
using Agentic.Api.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Services;

public sealed record ApiKeyBody(string? Name, string? Scope);

/// <summary>Keys for the public API (/v1 and /mcp). A key acts as the member or company page it was made for, and
/// only there: the web client's own endpoints never accept one.</summary>
public sealed class ApiKeys(AgenticDb db)
{
    public const string Prefix = "knk_";
    public const string KeyClaim = "abn:key", ScopeClaim = "abn:scope";
    public const int Max = 10;
    public static readonly string[] Scopes = ["send", "full"];

    public async Task<(ApiKey? key, string? secret, string? error)> Create(string me, string? actorId, ApiKeyBody body)
    {
        var name = (body.Name ?? "").Trim();
        if (name.Length is 0 or > 60) return (null, null, "Give the key a name of up to 60 characters, for example “CRM”.");
        var scope = body.Scope ?? "send";
        if (!Scopes.Contains(scope)) return (null, null, "Choose what the key may do: send or full.");
        if (await db.ApiKeys.CountAsync(k => k.MemberId == me) >= Max) return (null, null, "You can have " + Max + " keys. Revoke one first.");
        var secret = Prefix + AgentCore.NewToken();
        var key = new ApiKey { MemberId = me, CreatedById = actorId ?? me, Name = name, Scope = scope, Prefix = secret[..10], Hash = AgentCore.HashToken(secret), CreatedAt = DateTime.UtcNow };
        db.ApiKeys.Add(key);
        await db.SaveChangesAsync();
        return (key, secret, null);
    }

    public async Task<List<object>> List(string me) =>
        (await db.ApiKeys.AsNoTracking().Where(k => k.MemberId == me).OrderBy(k => k.Id).ToListAsync())
            .Select(k => (object)new { id = k.Id, name = k.Name, scope = k.Scope, prefix = k.Prefix, createdAt = k.CreatedAt, lastUsedAt = k.LastUsedAt }).ToList();

    public async Task<bool> Revoke(string me, long id) => await db.ApiKeys.Where(k => k.Id == id && k.MemberId == me).ExecuteDeleteAsync() > 0;

    /// <summary>On /v1 and /mcp a key in the Authorization header replaces any cookie session.</summary>
    public static async Task Authenticate(HttpContext ctx, Func<Task> next)
    {
        var v1 = ctx.Request.Path.StartsWithSegments("/v1") || ctx.Request.Path.StartsWithSegments("/mcp");
        var auth = ctx.Request.Headers.Authorization.ToString();
        if (v1 && auth.StartsWith("Bearer " + Prefix, StringComparison.OrdinalIgnoreCase))
        {
            var db = ctx.RequestServices.GetRequiredService<AgenticDb>();
            var hash = AgentCore.HashToken(auth[7..].Trim());
            var key = await db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(k => k.Hash == hash);
            var m = key is null ? null : await db.Members.AsNoTracking().FirstOrDefaultAsync(x => x.Id == key.MemberId);
            if (key is null || m is null || m.SuspendedAt is not null)
            {
                ctx.Response.StatusCode = m?.SuspendedAt is null ? StatusCodes.Status401Unauthorized : StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(m?.SuspendedAt is null
                    ? new ProtocolError("invalid_key", "That API key isn’t valid. It may have been revoked.")
                    : new ProtocolError("suspended", "This account is suspended."), Json.Protocol);
                return;
            }
            var now = DateTime.UtcNow;
            if (key.LastUsedAt is null || now - key.LastUsedAt > TimeSpan.FromMinutes(1))
                await db.ApiKeys.Where(k => k.Id == key.Id).ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now));
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, key.MemberId), new(KeyClaim, key.Id.ToString()), new(ScopeClaim, key.Scope) };
            if (key.CreatedById is not null && key.CreatedById != key.MemberId) claims.Add(new Claim(CompaniesApi.ActorClaim, key.CreatedById));
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "api_key"));
        }
        await next();
    }
}
