using System.Net;
using System.Security.Claims;
using Agentic.Api.Data;
using Agentic.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Agentic.Api.Endpoints;

public sealed record DeleteAccountBody(string? Password, string? Confirm, bool Companies);

/// <summary>Privacy policy and terms (public), and what they promise: download your data, delete your account.</summary>
public static class LegalApi
{
    public static void MapLegalApi(this WebApplication app, string webRoot)
    {
        var config = app.Configuration;
        // Who runs this server: shown in both texts. Never guessed; unset values say so.
        var op = config["Legal:Operator"] is { Length: > 0 } o ? o : "The operator of Knockero";
        var address = config["Legal:Address"] is { Length: > 0 } a ? ", " + a + "," : "";
        var contact = config["Legal:Contact"] is { Length: > 0 } c ? c : "";

        app.MapGet("/api/legal", () => Results.Ok(new { @operator = op, address, contact }));

        // Stand-alone pages, readable without JavaScript: Google's consent screen and emails link here.
        foreach (var (name, title) in new[] { ("privacy", "Privacy policy"), ("terms", "Terms of use") })
            app.MapGet("/" + name, () =>
            {
                var file = Path.Combine(webRoot, "js", "legal", name + ".html");
                if (!File.Exists(file)) return Results.NotFound();
                var mail = WebUtility.HtmlEncode(contact);
                var body = File.ReadAllText(file)
                    .Replace("{{operator}}", WebUtility.HtmlEncode(op)).Replace("{{address}}", WebUtility.HtmlEncode(address))
                    .Replace("{{contact}}", contact.Length == 0 ? "not published yet" : contact.Contains('@') ? $"<a href=\"mailto:{mail}\">{mail}</a>" : mail)
                    .Replace("{{terms}}", "/terms").Replace("{{privacy}}", "/privacy");
                return Results.Content("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>" + title + " · Knockero</title>" +
                    "<link rel=\"stylesheet\" href=\"/css/styles.css\"></head><body><main class=\"page\"><p style=\"margin-bottom:16px\"><a class=\"link\" href=\"/\">Knockero</a></p><article class=\"card pad-24 legal\">" + body + "</article></main></body></html>", "text/html; charset=utf-8");
            });

        // Always as the signed-in person; /api/account is never an "acting as a company" path.
        var me = app.MapGroup("/api/account").RequireAuthorization();

        me.MapGet("/export", async (ClaimsPrincipal user, MyData data) =>
            Results.File(await data.Export(Id(user)), "application/zip", "knockero-" + DateTime.UtcNow.ToString("yyyy-MM-dd") + ".zip")).RequireRateLimiting("auth");

        me.MapGet("/delete", async (ClaimsPrincipal user, MyData data) =>
            Results.Ok(new { companies = (await data.SoleCompanies(Id(user))).Select(x => new { id = x.Id, name = x.Name }) }));

        me.MapPost("/delete", async (DeleteAccountBody body, ClaimsPrincipal user, HttpContext ctx, AgenticDb db, MyData data) =>
        {
            var m = await db.Members.FindAsync(Id(user));
            if (m?.Email is null) return Results.BadRequest(new { error = "Development accounts can’t be deleted here." });
            if (m.PasswordHash is not null ? !Accounts.VerifyPassword(body.Password ?? "", m.PasswordHash) : !string.Equals(body.Confirm?.Trim(), "DELETE", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { error = m.PasswordHash is not null ? "Your password isn’t right." : "Type DELETE to confirm." });
            var companies = await data.SoleCompanies(m.Id);
            if (companies.Count > 0 && !body.Companies)
                return Results.Conflict(new { error = "You’re the only admin of " + string.Join(", ", companies.Select(x => x.Name)) + ". Add another admin first, or confirm that the page is deleted too." });
            await data.Delete(m.Id);
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new { ok = true });
        }).RequireRateLimiting("auth");
    }

    private static string Id(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
