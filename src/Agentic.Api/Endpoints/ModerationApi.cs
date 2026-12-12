using System.Security.Claims;
using Agentic.Api.Services;

namespace Agentic.Api.Endpoints;

public sealed record ReportBody(string? Kind, string? TargetId, string? Reason, string? Note);
public sealed record DecisionBody(string? Action, string? Note);

/// <summary>Block and report (every member), and the moderators' page (members listed in Admin:Emails).</summary>
public static class ModerationApi
{
    public static void MapModerationApi(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/blocks", async (ClaimsPrincipal user, Moderation mod) => Results.Ok(await mod.Blocked(Id(user))));
        api.MapPost("/blocks/{memberId}", async (string memberId, ClaimsPrincipal user, Moderation mod) =>
            await mod.Block(Id(user), memberId) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { blocked = true }));
        api.MapDelete("/blocks/{memberId}", async (string memberId, ClaimsPrincipal user, Moderation mod) =>
        {
            await mod.Unblock(Id(user), memberId);
            return Results.Ok(new { blocked = false });
        });
        api.MapPost("/reports", async (ReportBody body, ClaimsPrincipal user, Moderation mod) =>
            await mod.Report(Id(user), body.Kind, body.TargetId, body.Reason, body.Note) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

        // Everyone else gets 404: the page doesn't exist for them.
        var admin = api.MapGroup("/admin").AddEndpointFilter(async (ctx, next) =>
            await ctx.HttpContext.RequestServices.GetRequiredService<Moderation>().IsAdmin(Id(ctx.HttpContext.User)) ? await next(ctx) : Results.NotFound());

        admin.MapGet("/overview", async (Moderation mod) => Results.Ok(await mod.Overview()));
        admin.MapGet("/reports", async (string? status, Moderation mod) => Results.Ok(await mod.Reports(status != "closed")));
        admin.MapPost("/reports/{id:long}", async (long id, DecisionBody body, ClaimsPrincipal user, Moderation mod) =>
            await mod.Decide(Id(user), id, body.Action, body.Note) is { } error ? Results.BadRequest(new { error }) : Results.Ok(await mod.Reports(true)));
        admin.MapGet("/members", async (string? q, Moderation mod) => Results.Ok(await mod.FindMembers(q)));
        admin.MapPost("/members/{id}/suspend", async (string id, DecisionBody body, ClaimsPrincipal user, Moderation mod) =>
            string.IsNullOrWhiteSpace(body.Note) ? Results.BadRequest(new { error = "Write the reason. The person gets it by email." })
            : await mod.Suspend(Id(user), id, body.Note) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
        admin.MapPost("/members/{id}/restore", async (string id, ClaimsPrincipal user, Moderation mod) =>
            await mod.Restore(Id(user), id) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
        admin.MapGet("/history", async (Moderation mod) => Results.Ok(await mod.History()));
    }

    private static string Id(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
