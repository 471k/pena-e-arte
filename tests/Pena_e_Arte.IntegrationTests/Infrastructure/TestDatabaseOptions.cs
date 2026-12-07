using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// TD4 (6 Dec 2026): the ONE place an integration-test context is pointed at MySQL. 47 test files used to call
/// <c>UseMySql</c> themselves; each took the server version from <see cref="DatabaseServerVersion"/> by then, but a
/// provider option added in one place (or a version literal written in one) reached only that file. Now the provider,
/// the declared server version and any option a test context needs are set here, and
/// <c>TestContextsAreConfiguredInOnePlaceTests</c> fails when anything else in the test projects calls <c>UseMySql</c>.
/// </summary>
public static class TestDatabaseOptions
{
    /// <summary>For a typed builder (<c>new DbContextOptionsBuilder&lt;AppDbContext&gt;()</c>), keeping <c>.Options</c> typed.</summary>
    public static DbContextOptionsBuilder<TContext> UseTestMySql<TContext>(
        this DbContextOptionsBuilder<TContext> builder, string connectionString)
        where TContext : DbContext
    {
        builder.UseMySql(connectionString, DatabaseServerVersion.MySql);
        return builder;
    }

    /// <summary>For <c>services.AddDbContext&lt;AppDbContext&gt;(options =&gt; ...)</c> in a test's own host.</summary>
    public static DbContextOptionsBuilder UseTestMySql(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseMySql(connectionString, DatabaseServerVersion.MySql);
}
