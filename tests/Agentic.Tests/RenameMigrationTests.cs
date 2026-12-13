using Agentic.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Agentic.Tests;

/// <summary>A database created before the rename (agent addresses @agentic) is moved to @knockero on start.</summary>
public sealed class RenameMigrationTests
{
    [Fact]
    public async Task Existing_addresses_and_the_company_page_get_the_new_name()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentic-rename-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var options = new DbContextOptionsBuilder<AgenticDb>().UseSqlite("Data Source=" + path).Options;
            await using (var db = new AgenticDb(options))
            {
                await db.GetService<IMigrator>().MigrateAsync("20260930043951_AccountEmailsAndDigest");
                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO "Members" ("Id","Name","Kind","Headline","AgentAddress","Reputation","AbuseFlags","Verified","Template","ProfileJson","CreatedAt","EmailVerified","DigestEnabled")
                    VALUES ('maya-okafor','Maya Okafor','person','GP','maya.okafor@agentic',80,0,'[]','investor','{{"addr":"maya.okafor@agentic"}}','2026-09-01 00:00:00',0,1),
                           ('other','Other','person','x','someone@elsewhere',50,0,'[]','founder','{{}}','2026-09-01 00:00:00',0,1);
                    INSERT INTO "Organizations" ("Id","Name","Verified","ProfileJson") VALUES ('abn','Agentic Business Network',1,'{{"name":"Agentic Business Network"}}');
                    """);
            }
            await using (var db = new AgenticDb(options))
            {
                await db.Database.MigrateAsync();
                var maya = await db.Members.FindAsync("maya-okafor");
                Assert.Equal("maya.okafor@knockero", maya!.AgentAddress);
                Assert.Contains("maya.okafor@knockero", maya.ProfileJson);
                Assert.Equal("someone@elsewhere", (await db.Members.FindAsync("other"))!.AgentAddress);
                var org = await db.Organizations.FindAsync("abn");
                Assert.Equal("Knockero", org!.Name);
                Assert.Contains("Knockero", org.ProfileJson);
            }
        }
        finally
        {
            ApiFactory.Release(path);
            foreach (var f in new[] { path, path + "-shm", path + "-wal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }

    [Fact]
    public async Task Existing_owners_decide_themselves_and_queued_invitations_are_dropped()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentic-owner-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var options = new DbContextOptionsBuilder<AgenticDb>().UseSqlite("Data Source=" + path).Options;
            await using (var db = new AgenticDb(options))
            {
                await db.GetService<IMigrator>().MigrateAsync("20261212053551_OpenSendingAndApiKeys");
                var now = DateTime.UtcNow;
                var policy = new Agentic.Api.Domain.PolicyDocument();
                policy.Autonomy.AutoDecline = true;
                var record = new PolicyRecord { OwnerId = "ana" };
                record.Write(policy);
                var waiting = new Contact { OwnerId = "ana", FirstName = "Wai", LastName = "Ting", Email = "w@example.org", Status = "invited", InvitedAt = now, InviteCount = 1, InviteCode = "w", ImportedAt = now };
                var sent = new Contact { OwnerId = "ana", FirstName = "Al", LastName = "Sent", Email = "s@example.org", Status = "invited", InvitedAt = now, InviteCount = 1, InviteCode = "s", ImportedAt = now };
                db.AddRange(record, waiting, sent);
                await db.SaveChangesAsync();
                db.Outbox.AddRange(
                    new OutboundEmail { Kind = "invite", OwnerId = "ana", ContactId = waiting.Id, To = "w@example.org", CreatedAt = now },
                    new OutboundEmail { Kind = "invite", OwnerId = "ana", ContactId = sent.Id, To = "s@example.org", Status = "sent", CreatedAt = now },
                    new OutboundEmail { Kind = "reset", OwnerId = "ana", To = "ana@example.org", CreatedAt = now });
                await db.SaveChangesAsync();
            }
            await using (var db = new AgenticDb(options))
            {
                await db.Database.MigrateAsync();
                Assert.False((await db.Policies.FindAsync("ana"))!.Read().Autonomy.AutoDecline);
                Assert.Equal(["s@example.org", "ana@example.org"], await db.Outbox.OrderBy(m => m.Id).Select(m => m.To).ToListAsync());
                Assert.Equal(["new", "invited"], await db.Contacts.OrderBy(c => c.Id).Select(c => c.Status).ToListAsync());
            }
        }
        finally
        {
            ApiFactory.Release(path);
            foreach (var f in new[] { path, path + "-shm", path + "-wal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
