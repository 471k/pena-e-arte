using FluentAssertions;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// TD4 (6 Dec 2026): a test context is configured in one place per kind, so the EF Core provider, the declared server
/// version and the model can't drift between test files again (they did: 31 files once declared MySQL 8.0.0 while
/// production declared 8.4.0, and the suite could not translate a query that runs on every card payment).
/// <list type="bullet">
/// <item>Integration tests: <see cref="TestDatabaseOptions"/> (<c>UseTestMySql</c>).</item>
/// <item>Unit tests: <c>FakeDbContext.Create()</c>, the only class in the test projects that derives from DbContext.</item>
/// </list>
/// A source scan, like the other architecture ratchets: the thing it guards is how the tests are written.
/// </summary>
public class TestContextsAreConfiguredInOnePlaceTests
{
    private static readonly (string Call, string AllowedFile, string Instead)[] Rules =
    [
        ("UseMySql(", "TestDatabaseOptions.cs", "UseTestMySql(connectionString)"),
        ("MySqlServerVersion(", "", "DatabaseServerVersion.MySql, through UseTestMySql"),
        ("ServerVersion.AutoDetect(", "", "DatabaseServerVersion.MySql, through UseTestMySql"),
        ("UseInMemoryDatabase(", "FakeDbContext.cs", "FakeDbContext.Create()"),
    ];

    [Fact]
    public void NoTestFile_ConfiguresAProviderItself()
    {
        string tests = Path.Combine(FindRepoRoot(), "tests");
        string self = nameof(TestContextsAreConfiguredInOnePlaceTests) + ".cs";
        List<string> offenders = [];
        int scanned = 0;

        foreach (string file in Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(tests, file).Replace(Path.DirectorySeparatorChar, '/');
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal)) continue;
            string name = Path.GetFileName(file);
            if (name == self) continue;
            scanned++;

            string text = File.ReadAllText(file);
            foreach ((string call, string allowedFile, string instead) in Rules)
            {
                if (name == allowedFile) continue;
                if (text.Contains(call, StringComparison.Ordinal))
                    offenders.Add($"{relative}: calls {call}...) itself; use {instead}");
            }
        }

        scanned.Should().BeGreaterThan(500, "the scan must find the test sources, or this test proves nothing");
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void OnlyTheSharedFake_DerivesFromDbContext()
    {
        string tests = Path.Combine(FindRepoRoot(), "tests");
        List<string> derived = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(
                File.ReadAllText(f),
                @"class\s+\w+(\s*\([^)]*\))?\s*:\s*(\w+\.)*(DbContext|AppDbContext|IdentityDbContext)\b"))
            .Select(f => Path.GetFileName(f))
            .ToList();

        derived.Should().BeEquivalentTo(["FakeDbContext.cs"]);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
