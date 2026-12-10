using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;
using Testcontainers.MsSql;

namespace MopBoss.Server.Tests.Support;

/// <summary>
/// A throwaway SQL Server 2022 container (Docker required), started once per test run.
/// Every test gets its own freshly created MopBossTest_* database. Nothing here can reach
/// MB-Dev or MB-Prod: the server is the container, and database names are guarded.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>Connection string for a new, empty, uniquely named test database.</summary>
    public string NewDatabase()
    {
        var builder = new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = $"MopBossTest_{Guid.NewGuid():N}",
            Encrypt = SqlConnectionEncryptOption.Optional,
        };
        Guard(builder);
        return builder.ConnectionString;
    }

    /// <summary>Connection string for a new database that exists but has no tables at all.</summary>
    public async Task<string> NewEmptyDatabaseAsync()
    {
        var connectionString = NewDatabase();
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using var conn = new SqlConnection(master.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand($"CREATE DATABASE [{name}]", conn);
        await cmd.ExecuteNonQueryAsync();
        return connectionString;
    }

    /// <summary>Connection string for a new test database with all migrations applied.</summary>
    public async Task<string> NewMigratedDatabaseAsync()
    {
        var connectionString = NewDatabase();
        await using var db = Context(connectionString);
        await db.Database.MigrateAsync();
        return connectionString;
    }

    /// <summary>
    /// Creates a SQL login with exactly the runtime GRANT lines from database/least-privilege.sql
    /// and returns a connection string that signs in as it.
    /// </summary>
    public async Task<string> RuntimeLoginAsync(string connectionString, int expectedGrants)
    {
        var login = $"mb_runtime_{Guid.NewGuid():N}"[..24];
        var password = $"Rt!{Guid.NewGuid():N}aA1";
        var template = await File.ReadAllTextAsync(SqlServerTests.FindRepoFile("database/least-privilege.sql"));
        var grants = template.Split('\n').Select(l => l.Trim())
            .Where(l => l.StartsWith("GRANT ", StringComparison.Ordinal) && l.Contains("[<RUNTIME_USER>]"))
            .Select(l => l.Replace("<RUNTIME_USER>", login)).ToList();
        Assert.Equal(expectedGrants, grants.Count);

        static async Task Exec(string cs, string text)
        {
            await using var conn = new SqlConnection(cs);
            await conn.OpenAsync();
            await using var cmd = new SqlCommand(text, conn);
            await cmd.ExecuteNonQueryAsync();
        }
        await Exec(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString,
            $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF");
        await Exec(connectionString, $"CREATE USER [{login}] FOR LOGIN [{login}];\n" + string.Join("\n", grants));
        return new SqlConnectionStringBuilder(connectionString) { UserID = login, Password = password }.ConnectionString;
    }

    public static MopBossDbContext Context(string connectionString)
    {
        Guard(new SqlConnectionStringBuilder(connectionString));
        return new MopBossDbContext(
            new DbContextOptionsBuilder<MopBossDbContext>().UseSqlServer(connectionString).Options);
    }

    /// <summary>Refuses anything that is not a disposable test database.</summary>
    private static void Guard(SqlConnectionStringBuilder builder)
    {
        var name = builder.InitialCatalog;
        if (!name.StartsWith("MopBossTest_", StringComparison.Ordinal)
            || name.Equals("MB-Dev", StringComparison.OrdinalIgnoreCase)
            || name.Equals("MB-Prod", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Tests may only use disposable MopBossTest_* databases.");
    }
}

[CollectionDefinition(Name)]
public class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}
