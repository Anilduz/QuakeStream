using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;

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
