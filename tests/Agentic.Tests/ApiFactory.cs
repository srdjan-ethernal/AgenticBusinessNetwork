using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Agentic.Tests;

/// <summary>Runs the API against its own throwaway SQLite database, seeded with the demo network.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), "agentic-test-" + Guid.NewGuid().ToString("N") + ".db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", "Data Source=" + _dbPath);
        builder.UseSetting("Auth:DevLogin", "true");
        builder.UseSetting("Seed:Demo", "true");
        builder.UseSetting("Protocol:SubmitPerHour", "1000");
        builder.UseSetting("Auth:AttemptsPer10Min", "1000");
    }

    /// <summary>Lets go of one database file. Clearing all pools would close the ones other tests are using.</summary>
    public static void Release(string dbPath)
    {
        using var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbPath);
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(c);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        ApiFactory.Release(_dbPath);
        foreach (var f in new[] { _dbPath, _dbPath + "-shm", _dbPath + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
