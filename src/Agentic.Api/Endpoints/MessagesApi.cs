using System.Security.Claims;
using Agentic.Api.Data;
using Agentic.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Endpoints;

/// <summary>Direct messages between members, and between members and company pages (admins act as the company).</summary>
public static class MessagesApi
{
    public static void MapMessagesApi(this WebApplication app)
    {
        var g = app.MapGroup("/api/messages").RequireAuthorization();

        g.MapGet("", async (ClaimsPrincipal user, Messaging messaging) => Results.Ok(await messaging.List(Id(user))));
        g.MapGet("/with/{memberId}", async (string memberId, long? before, long? after, ClaimsPrincipal user, Messaging messaging) =>
            await messaging.Thread(Id(user), memberId, before, after) is { } t ? Results.Ok(t) : Results.NotFound(new { error = "That member isn’t on Knockero." }));
        g.MapPost("/with/{memberId}", async (string memberId, TextBody body, ClaimsPrincipal user, Messaging messaging) =>
        {
            var (view, error) = await messaging.Send(Id(user), memberId, body.Text, user.FindFirstValue(CompaniesApi.ActorClaim));
            return view is null ? Results.BadRequest(new { error }) : Results.Json(view, statusCode: StatusCodes.Status201Created);
        });
        g.MapPost("/with/{memberId}/read", async (string memberId, ClaimsPrincipal user, Messaging messaging) =>
        {
            await messaging.MarkRead(Id(user), memberId);
            return Results.Ok(new { unread = await messaging.Unread(Id(user)) });
        });

        // The link in a message email; works without signing in.
        app.MapPost("/api/messages-off", async (TokenBody body, AgenticDb db) =>
        {
            if (string.IsNullOrWhiteSpace(body.Token) || body.Token.Length > 100) return Results.NotFound();
            var m = await db.Members.FirstOrDefaultAsync(x => x.DigestToken == body.Token);
            if (m is null) return Results.NotFound();
            m.MessageEmails = false;
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true });
        }).RequireRateLimiting("auth");
    }

    private static string Id(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
