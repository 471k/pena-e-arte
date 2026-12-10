using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// MG1 (9 Dec 2026): the EF model and the migrations' model snapshot must match. Production's migrate Job runs
/// <c>MigrateAsync</c>, and EF Core 9 throws <c>PendingModelChangesWarning</c> (an error by default) when they differ,
/// so a model change without a migration, or a bad snapshot merge between two migration PRs, would otherwise first
/// show up as a failed production deploy.
/// <para>
/// The context is built the way production builds it (InfrastructureServiceExtensions): the MySQL provider through
/// <see cref="TestDatabaseOptions"/> with <see cref="DatabaseServerVersion.MySql"/>, and the migrations assembly left
/// at the context's own assembly, which is what production names explicitly. No connection is opened: the check
/// compares the snapshot with the model in memory, so this needs no running server.
/// </para>
/// </summary>
public class NoPendingModelChangesTests
{
    // Never opened. The provider needs a connection string to be configured, nothing more.
    private const string UnusedConnectionString =
        "Server=127.0.0.1;Port=3306;Database=mg1_model_check;User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    [Fact]
    public void TheModel_HasNoChangesThatNoMigrationCovers()
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseTestMySql(UnusedConnectionString)
            .Options;
        using AppDbContext context = new(options, new CurrentTenantService());

        // The check is only meaningful if EF found the migrations where production's MigrationsAssembly(...) points.
        IMigrationsAssembly migrations = context.GetService<IMigrationsAssembly>();
        migrations.Assembly.Should().BeSameAs(typeof(AppDbContext).Assembly);
        migrations.Migrations.Should().NotBeEmpty();
        migrations.ModelSnapshot.Should().NotBeNull();

        bool pending = context.Database.HasPendingModelChanges();

        pending.Should().BeFalse(
            "the model has changes no migration covers: run dotnet ef migrations add <Name> "
            + "--project Pena_e_Arte.Infrastructure --startup-project Pena_e_Arte.API "
            + "(docs/claude/database.md, Migrations), or fix the model snapshot after a merge of two migration PRs");
    }
}
