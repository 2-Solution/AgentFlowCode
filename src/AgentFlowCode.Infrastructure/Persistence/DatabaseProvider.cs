namespace AgentFlowCode.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

/// <summary>
/// The databases the store runs on (ADR 0005, 0056). Each has migrations of its
/// own, because the model of a provider does not fit another one.
/// </summary>
public static class DatabaseProvider
{
    public static readonly IReadOnlyList<string> Names = ["Sqlite", "Postgres", "SqlServer", "MySql", "MariaDb"];

    /// <param name="isDesignTime">Migrations are written without a server to ask for its version.</param>
    public static void Use(DbContextOptionsBuilder options, string provider, string connectionString, bool isDesignTime = false)
    {
        const string Migrations = "AgentFlowCode.Migrations.";
        switch (provider.ToLowerInvariant())
        {
            case "sqlite":
                options.UseSqlite(connectionString, o => o.MigrationsAssembly(Migrations + "Sqlite"));
                break;
            case "postgres":
                options.UseNpgsql(connectionString, o => o.MigrationsAssembly(Migrations + "Npgsql"));
                break;
            case "sqlserver":
                options.UseSqlServer(connectionString, o => o.MigrationsAssembly(Migrations + "SqlServer"));
                break;
            case "mysql" or "mariadb":
                // Both speak the same protocol; the server itself says which one it is.
                options.UseMySql(
                    connectionString,
                    isDesignTime ? new MySqlServerVersion(new Version(8, 0, 36)) : ServerVersion.AutoDetect(connectionString),
                    o => o.MigrationsAssembly(Migrations + "MySql"));
                break;
            default:
                throw new InvalidOperationException($"Database:Provider '{provider}' is unknown; it is one of: {string.Join(", ", Names)}.");
        }
    }

    /// <summary>What the model needs on a database so that it behaves like on the others.</summary>
    internal static void Adapt(ModelBuilder modelBuilder, string? providerName)
    {
        var isSqlServer = providerName == "Microsoft.EntityFrameworkCore.SqlServer";
        if (!isSqlServer && providerName?.Contains("MySql", StringComparison.OrdinalIgnoreCase) != true)
        {
            return;
        }

        // These two compare text without regard to case. The name of a person at an
        // OIDC provider must not match another one that differs only in case.
        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetProperties())
            .Where(p => p.ClrType == typeof(string) || (p.GetValueConverter()?.ProviderClrType ?? p.GetProviderClrType()) == typeof(string)))
        {
            property.SetCollation(isSqlServer ? "Latin1_General_100_BIN2" : "utf8mb4_bin");
        }

        if (isSqlServer)
        {
            // It refuses a second way for a deletion to reach a table; the stores clear these themselves.
            void Stop(string table, string column) => modelBuilder.Model.GetEntityTypes().Single(e => e.GetTableName() == table)
                .GetForeignKeys().Single(k => k.Properties.Single().Name == column).DeleteBehavior = DeleteBehavior.ClientNoAction;
            Stop("backlog_repository_links", "RepositoriesId");
            Stop("tasks", "BacklogId");
            Stop("suggestions", "MessageId");
        }
    }
}
