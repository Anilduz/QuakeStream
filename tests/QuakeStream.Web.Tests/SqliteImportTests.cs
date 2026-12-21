using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using QuakeStream.Core;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;
using QuakeStream.Web.Services.Felt;
using QuakeStream.Web.Services.Push;

namespace QuakeStream.Web.Tests;

/// <summary>Moving to SQL Server copies the old SQLite file over once (runs only when a test SQL Server is configured).</summary>
public sealed class SqliteImportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-import-").FullName;

    private sealed class Host(string dir) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseTestDatabase(dir)
                .ConfigureServices(services => services.RemoveAll<IHostedService>());
    }

    [Fact]
    public async Task Sqlite_data_is_copied_to_sql_server_once()
    {
        if (TestDatabase.Server is null)
        {
            return; // Needs QUAKESTREAM_TEST_SQLSERVER.
        }

        var file = Path.Combine(_dir, "test.db");
        var sqlite = new QuakeDatabase(file);
        await SettingsTable.SaveAsync(sqlite, "import-test", new { Host = "depremler.example" });
        var quake = new Earthquake("afad:imp1", "AFAD", DateTimeOffset.UtcNow.AddHours(-1), 4.4, "ML", 7, 39.2, 28.1, "Sındırgı (Balıkesir)", "Balıkesir");
        var repo = new SqlQuakeRepository(sqlite);
        await repo.InitializeAsync(default);
        await repo.UpsertAsync([quake], default);
        var push = new PushStore(sqlite, NullLogger<PushStore>.Instance);
        Assert.True(await push.UpsertAsync(new PushSubscription("https://fcm.googleapis.com/imp", "k", "a", 3.5, PushRegion.Turkey, null, "tr", DateTimeOffset.UtcNow)));
        var felt = new FeltStore(sqlite, TimeProvider.System, NullLogger<FeltStore>.Instance);
        Assert.True(await felt.AddAsync("afad:imp1", new FeltCell(392, 281), 4));

        using (var host = new Host(_dir))
        {
            var db = host.Services.GetRequiredService<QuakeDatabase>();
            Assert.True(db.IsSqlServer);
            Assert.True(File.Exists(SqliteImport.MarkerPath(file)));
            Assert.Equal("depremler.example", (await SettingsTable.LoadAsync<Dictionary<string, string>>(db, "import-test"))!["Host"]);
            Assert.NotNull(await host.Services.GetRequiredService<IQuakeRepository>().FindAsync("afad:imp1", default));
            Assert.Equal(3.5, (await host.Services.GetRequiredService<PushStore>().FindAsync("https://fcm.googleapis.com/imp"))!.MinMagnitude);
            Assert.Equal([(new FeltCell(392, 281), 4)], await host.Services.GetRequiredService<FeltStore>().ReportsAsync("afad:imp1"));
        }

        // A second start does not copy again, even if the SQLite file changed.
        await SettingsTable.SaveAsync(sqlite, "import-test", new { Host = "changed.example" });
        using (var host = new Host(_dir))
        {
            var db = host.Services.GetRequiredService<QuakeDatabase>();
            Assert.Equal("depremler.example", (await SettingsTable.LoadAsync<Dictionary<string, string>>(db, "import-test"))!["Host"]);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
