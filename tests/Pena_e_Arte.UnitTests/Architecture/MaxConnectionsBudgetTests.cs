using System.Text.RegularExpressions;
using FluentAssertions;
using Pena_e_Arte.Infrastructure.Persistence;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// Production and staging share one DigitalOcean MySQL cluster. Every API pod (and the migration Job, which runs while
/// the old pods are still up, so it counts like a surge pod) holds two pools: EF Core's, capped per environment by
/// <c>Database__AppMaxPoolSize</c> in the overlay ConfigMaps, and Hangfire's, capped in code by
/// <see cref="DatabasePoolCaps.HangfireMaxPoolSizePerPod"/>. This reads the numbers from the manifests and the code
/// and checks that both environments at their worst moment (every replica plus a surge pod, at the same time) still
/// leave real headroom under max_connections. Raising a replica count or a cap without re-doing the sum fails here.
/// The derivation is in docs/claude/architecture.md, "Every connection pool has a real cap".
/// </summary>
public class MaxConnectionsBudgetTests
{
    // DO "db-s-1vcpu-2gb", read live on 30 Nov and 1 Dec 2026 (SELECT @@max_connections). The plan sets it; a resize
    // changes it.
    private const int MaxConnections = 151;

    // Connections that are not ours: the event_scheduler thread plus DO's own short-lived root and telegraf monitoring
    // logins (3), and two human or diagnostic sessions (a mysql pod, a CLI) at once (2).
    private const int Reserved = 5;

    // Real headroom rather than landing on the ceiling: a little under a tenth of it.
    private const int MinimumHeadroom = 10;

    [Fact]
    public void BothEnvironmentsAtTheirWorstMoment_LeaveHeadroomUnderMaxConnections()
    {
        string root = FindRepoRoot();
        int prodReplicas = ReadInt(Path.Combine(root, "k8s", "base", "api-deployment.yaml"), @"^\s{2}replicas:\s*(\d+)");
        int surge = ReadInt(Path.Combine(root, "k8s", "base", "api-deployment.yaml"), @"maxSurge:\s*(\d+)");
        int stagingReplicas = ReadInt(Path.Combine(root, "k8s", "overlays", "staging", "replica-patch.yaml"), @"^\s{2}replicas:\s*(\d+)");
        int prodAppCap = ReadInt(Path.Combine(root, "k8s", "overlays", "production", "api-config-patch.yaml"), @"Database__AppMaxPoolSize:\s*""(\d+)""");
        int stagingAppCap = ReadInt(Path.Combine(root, "k8s", "overlays", "staging", "api-config-patch.yaml"), @"Database__AppMaxPoolSize:\s*""(\d+)""");
        int hangfireCap = DatabasePoolCaps.HangfireMaxPoolSizePerPod;

        int prodPods = prodReplicas + surge;
        int stagingPods = stagingReplicas + surge;
        int worstCase = (prodPods * (prodAppCap + hangfireCap)) + (stagingPods * (stagingAppCap + hangfireCap)) + Reserved;

        worstCase.Should().BeLessThanOrEqualTo(
            MaxConnections - MinimumHeadroom,
            $"{prodPods} prod pods x ({prodAppCap} + {hangfireCap}) + {stagingPods} staging pods x ({stagingAppCap} + {hangfireCap}) + {Reserved} reserved = {worstCase} of {MaxConnections}");
    }

    [Fact]
    public void TheAppCaps_LeaveRoomForAPodsRequestsAndItsOwnHangfireJobs()
    {
        // A worker's job runs its EF Core queries on the app pool, so each pod's app cap must cover its own workers on
        // top of request traffic: production peaked at 6 requests in flight across both pods (Prometheus, 30 Nov).
        const int ProdPeakInFlightRequests = 6;
        string root = FindRepoRoot();
        int prodAppCap = ReadInt(Path.Combine(root, "k8s", "overlays", "production", "api-config-patch.yaml"), @"Database__AppMaxPoolSize:\s*""(\d+)""");
        int stagingAppCap = ReadInt(Path.Combine(root, "k8s", "overlays", "staging", "api-config-patch.yaml"), @"Database__AppMaxPoolSize:\s*""(\d+)""");

        prodAppCap.Should().BeGreaterThan(ProdPeakInFlightRequests + DatabasePoolCaps.HangfireWorkersPerServer);
        stagingAppCap.Should().BeGreaterThan(DatabasePoolCaps.HangfireWorkersPerServer);
    }

    private static int ReadInt(string path, string pattern)
    {
        Match match = Regex.Match(File.ReadAllText(path), pattern, RegexOptions.Multiline);
        match.Success.Should().BeTrue($"{Path.GetFileName(path)} should match {pattern}");
        return int.Parse(match.Groups[1].Value);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
