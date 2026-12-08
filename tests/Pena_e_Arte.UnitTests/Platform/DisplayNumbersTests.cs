using FluentAssertions;
using Pena_e_Arte.Application.Platform;

namespace Pena_e_Arte.UnitTests.Platform;

/// <summary>PB7 (6 Dec 2026): one rounding rule for the usage and growth figures. See <see cref="DisplayNumbers"/>.</summary>
public class DisplayNumbersTests
{
    private const long Gb = 1024L * 1024L * 1024L;

    [Theory]
    [InlineData(0L, "0")]
    [InlineData(Gb / 4, "0.3")]            // exactly 0.25 GB: the old double rounding showed 0.2
    [InlineData(Gb * 3 / 4, "0.8")]        // exactly 0.75 GB: a half goes up here too
    [InlineData(Gb + Gb / 2, "1.5")]
    [InlineData(Gb * 2 - 1, "2.0")]        // one byte under 2 GB shows as 2.0; the limit check still sees the byte
    [InlineData(Gb * 2, "2")]
    public void StorageGb_IsOneDecimal_HalfUp(long bytes, string expected)
    {
        DisplayNumbers.StorageGb(bytes).Should().Be(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void TheOldRule_RoundedAQuarterGigabyteDown()
    {
        // Why the rule exists: this is the expression the three sites used.
        Math.Round(Gb / 4 / 1024.0 / 1024.0 / 1024.0, 1).Should().Be(0.2);
    }

    [Theory]
    [InlineData("400", "400.25", "0.1")]   // 0.0625 %
    [InlineData("400", "401", "0.3")]      // exactly 0.25 %: a half goes up
    [InlineData("400", "399", "-0.3")]     // and away from zero when it fell
    [InlineData("100", "112.5", "12.5")]
    [InlineData("100", "100", "0")]
    public void PercentChange_IsOneDecimal_HalfAwayFromZero(string before, string now, string expected)
    {
        decimal? change = DisplayNumbers.PercentChange(
            decimal.Parse(now, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(before, System.Globalization.CultureInfo.InvariantCulture));

        change.Should().Be(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void PercentChange_IsNull_WhenThereWasNothingBefore()
    {
        DisplayNumbers.PercentChange(50m, 0m).Should().BeNull();
    }

    // Guard: a figure rounded on a double with the default mode, the shape all four old sites had. One line at a
    // time, like the rating guard; distances (a measured double, no exact midpoint to get wrong) don't match.
    [Fact]
    public void NoUsageOrGrowthFigure_IsRoundedOnADouble()
    {
        string root = FindRepoRoot();
        List<string> offenders = [];
        int scanned = 0;

        foreach (string project in new[] { "Pena_e_Arte.Application", "Pena_e_Arte.Infrastructure", "Pena_e_Arte.API" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
                if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal)
                    || relative.Contains("/Migrations/", StringComparison.Ordinal)) continue;
                scanned++;

                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (!line.Contains("Math.Round(", StringComparison.Ordinal)) continue;
                    if (line.Contains("(double)", StringComparison.Ordinal) || line.Contains("1024.0", StringComparison.Ordinal))
                        offenders.Add($"{relative}:{i + 1}: {line.Trim()}");
                }
            }
        }

        scanned.Should().BeGreaterThan(500, "the scan must find the sources, or this test proves nothing");
        offenders.Should().BeEmpty("usage and growth figures go through DisplayNumbers (decimal, rounded once, half up)");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
