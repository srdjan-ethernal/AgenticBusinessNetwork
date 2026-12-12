using System.Security.Claims;
using Agentic.Api.Domain;
using Agentic.Api.Services;

namespace Agentic.Api.Endpoints;

public sealed record SendBody(string? To, string? Text, bool? Promotional);
public sealed record InboxActionBody(string? Action, string? Text);

/// <summary>The part of the public API that needs a key (snake_case JSON). The open part, sending a Business Intent
/// without an account, is in <see cref="ProtocolApi"/>.</summary>
public static class PublicApi
{
    public static void MapPublicApi(this WebApplication app)
    {
        app.MapGet("/v1/openapi.json", (OpenApi spec, HttpRequest req) => Results.Text(spec.Json(AccountApi.BaseUrl(req, app.Configuration)), "application/json"));

        var send = app.MapGroup("/v1").RequireRateLimiting("api").AddEndpointFilter((c, next) => Guard(c, next, full: false));
        var full = app.MapGroup("/v1").RequireRateLimiting("api").AddEndpointFilter((c, next) => Guard(c, next, full: true));

        send.MapGet("/me", async (ClaimsPrincipal u, PublicActions a) => Out(await a.Me(Id(u), u.FindFirstValue(ApiKeys.ScopeClaim)!)));
        send.MapGet("/people", async (string? q, string? industry, int? limit, ClaimsPrincipal u, PublicActions a) => Out(await a.People(Id(u), q, industry, limit ?? 20)));
        send.MapPost("/messages", async (HttpRequest req, ClaimsPrincipal u, PublicActions a) =>
            await Read<SendBody>(req) is { } b ? Out(await a.Send(Id(u), Actor(u), b.To, b.Text, b.Promotional ?? false)) : BadJson()).RequireRateLimiting("submit");

        full.MapGet("/messages", async (ClaimsPrincipal u, PublicActions a) => Out(await a.Conversations(Id(u))));
        full.MapGet("/messages/{with}", async (string with, long? before, long? after, ClaimsPrincipal u, PublicActions a) => Out(await a.Conversation(Id(u), with, before, after)));
        full.MapPost("/messages/{with}/read", async (string with, ClaimsPrincipal u, PublicActions a) => Out(await a.MarkRead(Id(u), with)));
        full.MapGet("/inbox", async (string? lane, string? state, int? limit, ClaimsPrincipal u, PublicActions a) => Out(await a.Inbox(Id(u), lane, state != "all", limit ?? 50)));
        full.MapGet("/inbox/{id}", async (string id, ClaimsPrincipal u, PublicActions a) => Out(await a.InboxItem(Id(u), id)));
        full.MapPost("/inbox/{id}/actions", async (string id, HttpRequest req, ClaimsPrincipal u, PublicActions a) =>
            await Read<InboxActionBody>(req) is { } b ? Out(await a.Act(Id(u), Actor(u), id, b.Action, b.Text)) : BadJson());
        full.MapGet("/feed", async (long? before, ClaimsPrincipal u, PublicActions a) => Out(await a.Feed(Id(u), before)));
        full.MapPost("/posts", async (HttpRequest req, ClaimsPrincipal u, PublicActions a) => await Read<TextBody>(req) is { } b ? Out(await a.Post(Id(u), b.Text)) : BadJson());

        full.MapGet("/webhooks", async (ClaimsPrincipal u, Webhooks hooks) => Out((200, new { webhooks = await hooks.List(Id(u)) })));
        full.MapPost("/webhooks", async (HttpRequest req, ClaimsPrincipal u, Webhooks hooks) =>
        {
            if (await Read<WebhookBody>(req) is not { } b) return BadJson();
            var (w, error) = await hooks.Add(Id(u), Actor(u), b);
            return w is null ? Out((400, new ProtocolError("invalid_request", error!))) : Out((201, Webhooks.Shape(w, withSecret: true)));
        });
        full.MapPost("/webhooks/{id:long}/test", async (long id, ClaimsPrincipal u, Webhooks hooks) => await hooks.Test(Id(u), id) ? Out((200, new { ok = true })) : NotFound());
        full.MapDelete("/webhooks/{id:long}", async (long id, ClaimsPrincipal u, Webhooks hooks) => await hooks.Remove(Id(u), id) ? Out((200, new { ok = true })) : NotFound());
    }

    /// <summary>Managing keys and webhooks from the website (cookie session; never with a key).</summary>
    public static void MapApiAccess(this WebApplication app)
    {
        var keys = app.MapGroup("/api/keys").RequireAuthorization();
        keys.MapGet("", async (ClaimsPrincipal u, ApiKeys k) => Results.Ok(await k.List(Id(u))));
        keys.MapPost("", async (ApiKeyBody body, ClaimsPrincipal u, ApiKeys k) =>
        {
            var (key, secret, error) = await k.Create(Id(u), Actor(u), body);
            return key is null ? Results.BadRequest(new { error }) : Results.Json(new { id = key.Id, name = key.Name, scope = key.Scope, key = secret }, statusCode: StatusCodes.Status201Created);
        });
        keys.MapDelete("/{id:long}", async (long id, ClaimsPrincipal u, ApiKeys k) => await k.Revoke(Id(u), id) ? Results.Ok(new { ok = true }) : Results.NotFound());

        var hooks = app.MapGroup("/api/webhooks").RequireAuthorization();
        hooks.MapGet("", async (ClaimsPrincipal u, Webhooks w) => Results.Ok(new { events = WebhookEvents.All, webhooks = await w.List(Id(u)) }));
        hooks.MapPost("", async (WebhookBody body, ClaimsPrincipal u, Webhooks w) =>
        {
            var (hook, error) = await w.Add(Id(u), Actor(u), body);
            return hook is null ? Results.BadRequest(new { error }) : Results.Json(Webhooks.Shape(hook, withSecret: true), Json.Web, statusCode: StatusCodes.Status201Created);
        });
        hooks.MapPost("/{id:long}/test", async (long id, ClaimsPrincipal u, Webhooks w) => await w.Test(Id(u), id) ? Results.Ok(new { ok = true }) : Results.NotFound());
        hooks.MapDelete("/{id:long}", async (long id, ClaimsPrincipal u, Webhooks w) => await w.Remove(Id(u), id) ? Results.Ok(new { ok = true }) : Results.NotFound());
    }

    /// <summary>A key is required here; a cookie session is not enough, so no web page can call this on a visitor's behalf.</summary>
    private static async ValueTask<object?> Guard(EndpointFilterInvocationContext c, EndpointFilterDelegate next, bool full)
    {
        var u = c.HttpContext.User;
        if (u.FindFirstValue(ApiKeys.KeyClaim) is null)
            return Out((401, new ProtocolError("key_required", "Send an API key: Authorization: Bearer knk_… You make one under “API access” in your account.")));
        if (full && u.FindFirstValue(ApiKeys.ScopeClaim) != "full")
            return Out((403, new ProtocolError("scope", "This key may only search and send. Make a key with full access for this.")));
        return await next(c);
    }

    private static async Task<T?> Read<T>(HttpRequest req) where T : class
    {
        if (!req.HasJsonContentType()) return null;
        try { return await req.ReadFromJsonAsync<T>(Json.Protocol); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static IResult Out((int status, object body) r) => Results.Json(r.body, Json.Protocol, statusCode: r.status);
    private static IResult BadJson() => Out((400, new ProtocolError("invalid_json", "Send a JSON object with Content-Type: application/json.")));
    private static IResult NotFound() => Out((404, new ProtocolError("not_found", "There is no webhook with that id.")));
    private static string Id(ClaimsPrincipal u) => u.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private static string? Actor(ClaimsPrincipal u) => u.FindFirstValue(CompaniesApi.ActorClaim);
}
