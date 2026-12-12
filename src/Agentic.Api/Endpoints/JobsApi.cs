using System.Security.Claims;
using Agentic.Api.Data;
using Agentic.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Endpoints;

/// <summary>Job postings (public), applications (members) and the company's side of them (its admins).</summary>
public static class JobsApi
{
    public static void MapJobsApi(this WebApplication app)
    {
        app.MapGet("/api/jobs", async (string? q, string? mode, string? type, string? company, long? before, ClaimsPrincipal user, Jobs jobs) =>
            Results.Ok(await jobs.Search(Id(user), q, mode, type, company, before)));
        app.MapGet("/api/jobs/{id:long}", async (long id, ClaimsPrincipal user, Jobs jobs) =>
            await jobs.View(Id(user), id) is { } job ? Results.Ok(job) : Results.NotFound(new { error = "This job isn’t open any more." }));

        var g = app.MapGroup("/api/jobs").RequireAuthorization();
        g.MapPost("", async (JobBody body, ClaimsPrincipal user, Jobs jobs) =>
        {
            var (job, error) = await jobs.Create(Id(user), Actor(user), body);
            return job is null ? Results.BadRequest(new { error }) : Results.Json(new { id = job.Id }, statusCode: StatusCodes.Status201Created);
        });
        g.MapPut("/{id:long}", async (long id, JobBody body, ClaimsPrincipal user, Jobs jobs) =>
            await jobs.Update(Id(user), id, body) switch { null => Results.Ok(await jobs.View(Id(user), id)), "" => Results.NotFound(), var error => Results.BadRequest(new { error }) });
        g.MapPost("/{id:long}/close", async (long id, ClaimsPrincipal user, Jobs jobs) => await jobs.SetOpen(Id(user), id, false) ? Results.Ok(await jobs.View(Id(user), id)) : Results.NotFound());
        g.MapPost("/{id:long}/reopen", async (long id, ClaimsPrincipal user, Jobs jobs) => await jobs.SetOpen(Id(user), id, true) ? Results.Ok(await jobs.View(Id(user), id)) : Results.NotFound());
        g.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, Jobs jobs) => await jobs.Delete(Id(user), id) ? Results.Ok(new { ok = true }) : Results.NotFound());

        g.MapPost("/{id:long}/apply", async (long id, ApplyBody body, ClaimsPrincipal user, Jobs jobs) =>
            await jobs.Apply(Id(user), id, body) is { } error ? Results.BadRequest(new { error }) : Results.Ok(await jobs.View(Id(user), id)));
        g.MapDelete("/{id:long}/apply", async (long id, ClaimsPrincipal user, Jobs jobs) => await jobs.Withdraw(Id(user), id) ? Results.Ok(new { ok = true }) : Results.NotFound());
        g.MapGet("/applications/mine", async (ClaimsPrincipal user, Jobs jobs) => Results.Ok(await jobs.MyApplications(Id(user))));

        g.MapGet("/{id:long}/applications", async (long id, ClaimsPrincipal user, Jobs jobs) =>
            await jobs.Applications(Id(user), id) is { } list ? Results.Ok(list) : Results.NotFound());
        g.MapPut("/applications/{id:long}", async (long id, ApplicationDecision body, ClaimsPrincipal user, Jobs jobs) =>
        {
            var (jobId, error) = await jobs.Decide(Id(user), Actor(user), id, body);
            return error is null ? Results.Ok(await jobs.Applications(Id(user), jobId)) : error.Length == 0 ? Results.NotFound() : Results.BadRequest(new { error });
        });

        // knockero.com/job/{id}: a link to share, with a title and description for previews.
        app.MapGet("/job/{id:long}", async (long id, AgenticDb db, HttpContext ctx) =>
        {
            var now = DateTime.UtcNow;
            var target = "/#job." + id;
            var x = await (from j in db.Jobs.AsNoTracking() join c in db.Members.AsNoTracking() on j.CompanyId equals c.Id
                           where j.Id == id && j.ClosedAt == null && j.ExpiresAt > now && c.SuspendedAt == null select new { j.Title, j.Description, j.Location, c.Name }).FirstOrDefaultAsync();
            return x is null ? Results.Redirect(target)
                : CompaniesApi.SharePage(ctx, "/job/" + id, target, x.Title + " at " + x.Name + (x.Location.Length > 0 ? " · " + x.Location : ""), x.Description.Length > 200 ? x.Description[..200] + "…" : x.Description);
        });
    }

    private static string Id(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.NameIdentifier)! : "";
    private static string Actor(ClaimsPrincipal user) => user.FindFirstValue(CompaniesApi.ActorClaim) ?? Id(user);
}
