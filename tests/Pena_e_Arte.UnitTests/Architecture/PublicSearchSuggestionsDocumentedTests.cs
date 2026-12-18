using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// REDESIGN-INK P2 (CLAUDE.md rule 2): the anonymous search-suggestions endpoint is mapped with AllowAnonymous and the
/// public-read rate limit, and it has its row in architecture.md's "AllowAnonymous Exceptions" table; its
/// IgnoreQueryFilters() site has its row in "IgnoreQueryFilters() Approved Usages".
/// </summary>
public class PublicSearchSuggestionsDocumentedTests
{
    private const string Route = "/api/v1/public/search/suggestions";

    [Fact]
    public void The_endpoint_is_anonymous_and_rate_limited()
    {
        string endpoints = File.ReadAllText(Path.Combine(FindRepoRoot(), "Pena_e_Arte.API", "Endpoints", "PublicEndpoints.cs"));
        Regex mapping = new(@"MapGet\(""/search/suggestions"",\s*GetSearchSuggestions\)\s*\.AllowAnonymous\(\)\s*\.RequireRateLimiting\(""public-read""\)");
        mapping.IsMatch(endpoints).Should().BeTrue("the suggestions endpoint is anonymous only behind the public-read limit");
    }

    [Fact]
    public void The_endpoint_has_its_row_in_the_AllowAnonymous_Exceptions_table()
    {
        string section = Section("## AllowAnonymous Exceptions");
        section.Should().Contain($"| `GET {Route}` |", "a new AllowAnonymous endpoint needs its documented row in the same change");
    }

    [Fact]
    public void The_handler_has_its_row_in_the_IgnoreQueryFilters_table()
    {
        string section = Section("## IgnoreQueryFilters() Approved Usages");
        section.Should().Contain("`GetSearchSuggestionsHandler`", "every IgnoreQueryFilters() call site is listed");
    }

    private static string Section(string heading)
    {
        string doc = File.ReadAllText(Path.Combine(FindRepoRoot(), "docs", "claude", "architecture.md"));
        int start = doc.IndexOf(heading, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"architecture.md has the section {heading}");
        int end = doc.IndexOf("\n## ", start + heading.Length, StringComparison.Ordinal);
        return end < 0 ? doc[start..] : doc[start..end];
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
