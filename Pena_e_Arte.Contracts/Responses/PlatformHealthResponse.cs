namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// PB5: the admin Health page (<c>GET /api/v1/platform/health</c>). One section per tile, each with a state, a plain
/// one-line reason and figures. Counts, times and fixed words only: never a name, an email, a studio name, a job's
/// arguments or an exception message (they can carry personal data). Cached 30 s, so <see cref="GeneratedAtUtc"/> can
/// be up to 30 s older than the request.
/// </summary>
public record PlatformHealthResponse(
    DateTime GeneratedAtUtc,
    IReadOnlyList<HealthSectionResponse> Sections,
    IReadOnlyList<HealthJobFailureResponse> RecentJobFailures,
    IReadOnlyList<HealthRecurringJobResponse> RecurringJobs);

/// <param name="Key">Stable id: core, jobs, subscriptions, deposits, webhooks, messages.</param>
/// <param name="State"><c>ok</c>, <c>warn</c> or <c>fail</c>.</param>
/// <param name="Reason">One plain line saying why the state is what it is.</param>
public record HealthSectionResponse(
    string Key,
    string Title,
    string State,
    string Reason,
    IReadOnlyList<HealthFigureResponse> Figures);

/// <summary>One line of a tile: a count, a time (UTC) or a short fixed word (e.g. "Healthy"); the others are null.</summary>
public record HealthFigureResponse(string Label, int? Count, DateTime? AtUtc, string? Text);

/// <summary>A failed background job: its type and method, when, and the exception's type only (never its message).</summary>
public record HealthJobFailureResponse(string JobType, DateTime? FailedAtUtc, string ExceptionType);

/// <param name="State"><c>ok</c> or <c>warn</c> (its last run failed, or it is late: older than twice its interval).</param>
public record HealthRecurringJobResponse(
    string Id,
    string? LastRunState,
    DateTime? LastRunAtUtc,
    DateTime? NextRunAtUtc,
    string State,
    string? Reason);
