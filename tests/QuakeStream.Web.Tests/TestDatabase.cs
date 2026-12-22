using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace QuakeStream.Web.Tests;

/// <summary>
/// Points a test host at its own database: a SQLite file in the test folder, or, when the
/// QUAKESTREAM_TEST_SQLSERVER environment variable holds a SQL Server connection string, a fresh
/// database on that server named after the folder (so a restarted host in the same test sees the same data).
/// </summary>
public static class TestDatabase
{
    public const string Variable = "QUAKESTREAM_TEST_SQLSERVER";

    public static string? Server => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } cs ? cs : null;

    public static IWebHostBuilder UseTestDatabase(this IWebHostBuilder builder, string dir)
    {
        builder.UseSetting("Storage:Path", Path.Combine(dir, "test.db"));
        if (ConnectionString(dir) is { } cs)
        {
            builder.UseSetting("ConnectionStrings:Depremler", cs);
        }

        return builder;
    }

    /// <summary>The SQL Server connection string for <paramref name="dir"/>, creating its database; null without a server.</summary>
    public static string? ConnectionString(string dir)
    {
        if (Server is not { } server)
        {
            return null;
        }

        var name = "qs_test_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dir))))[..16].ToLowerInvariant();
        using (var c = new SqlConnection(new SqlConnectionStringBuilder(server) { InitialCatalog = "master" }.ConnectionString))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"IF DB_ID(N'{name}') IS NULL CREATE DATABASE [{name}]";
            cmd.ExecuteNonQuery();
        }

        return new SqlConnectionStringBuilder(server) { InitialCatalog = name }.ConnectionString;
    }
}

/// <summary>
/// A standalone test host: its own database in a temporary folder, no background services (no polling,
/// no outbound HTTP), removed again when the host is disposed. Subclasses add their own settings in <see cref="Configure"/>.
/// </summary>
public abstract class TestHost : WebApplicationFactory<Program>
{
    protected string Dir { get; } = Directory.CreateTempSubdirectory("quakestream-test-").FullName;

    protected sealed override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseSetting("QuakeStream:Mode", "Standalone")
            .UseTestDatabase(Dir)
            .UseSetting("Site:BaseUrl", "https://deprem.example.org")
            .ConfigureServices(services => services.RemoveAll<IHostedService>());
        Configure(builder);
    }

    protected virtual void Configure(IWebHostBuilder builder)
    {
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, true); } catch (IOException) { }
    }
}
