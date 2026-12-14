using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Platform.Health;

public record SubscriptionHealthInput(
    int EventsReceived,
    int EventsFailed,
    IReadOnlyDictionary<string, int> PeriodEndChargesByStatus,
    int RefundsToPay,
    DateTime? OldestRefundDueUtc,
    RecurringJobInfo? Reconciliation);

public record DepositHealthInput(int StudiosConnected, int CardDepositsTaken, int CardDepositsRefunded, int CardPaymentsFailed);

public record WebhookHealthInput(int Attempts, int Failed);

public record MessageHealthInput(int EmailSent, int EmailFailed, int SmsSent, int SmsFailed);

/// <summary>
/// PB5: how each tile of the admin Health page gets its state (ok / warn / fail) and its one-line reason. Pure
/// functions over counts the handler has read, so every threshold is unit-tested here. The window is the last 24 hours
/// unless a line says otherwise. Thresholds (docs/claude/architecture.md, "Admin Health page"):
/// <list type="bullet">
/// <item>Core: fail when the database, Redis or Vault is not Healthy (a sealed Vault stops every card payment).</item>
/// <item>Jobs: fail with no job server, or 3+ recurring jobs late or failed (the job server is likely down); warn on any
/// failed job or any late/failed recurring job. A recurring job is late when its last run is older than twice its
/// interval (from its cron).</item>
/// <item>Studio subscriptions: fail on 3+ events that failed to process, or a bank-transfer refund past its due date
/// (Terms §8(f)); warn on any failed event, a late/failed reconciliation run, or a failed/retrying period-end charge.</item>
/// <item>Client deposits: warn when 3+ card payments failed and fewer succeeded (POK may be refusing them).</item>
/// <item>Studio webhooks: fail on 10+ failed deliveries that are half or more of all attempts; warn on any.</item>
/// <item>Email and SMS: fail when a channel has 5+ failures and nothing sent (the provider may be down); warn on any.</item>
/// </list>
/// </summary>
public static class PlatformHealthRules
{
    public const string Ok = "ok";
    public const string Warn = "warn";
    public const string Fail = "fail";

    public const int LateRecurringJobsForFail = 3;
    public const int FailedEventsForFail = 3;
    public const int FailedCardPaymentsForWarn = 3;
    public const int FailedWebhooksForFail = 10;
    public const int FailedMessagesForFail = 5;

    public static readonly string[] CoreChecks = ["database", "redis", "vault"];

    // ---------------------------------------------------------------- Core

    public static HealthSectionResponse Core(IReadOnlyList<CoreCheckResult> checks)
    {
        List<HealthFigureResponse> figures = [];
        List<string> problems = [];
        foreach (string name in CoreChecks)
        {
            CoreCheckResult? check = checks.FirstOrDefault(c => c.Name == name);
            string label = CoreLabel(name);
            if (check is null)
            {
                figures.Add(Text(label, "Not checked"));
                continue;
            }
            figures.Add(Text(label, check.Status));
            if (check.Status != "Healthy") problems.Add($"{label}: {check.Status}. {CoreProblem(name, check)}");
        }

        if (problems.Count > 0) return Section("core", "Core", Fail, string.Join(" ", problems), figures);
        bool vaultSkipped = checks.Any(c => c.Name == "vault" && c.Description == "No Vault configured");
        string reason = vaultSkipped
            ? "The database and Redis answer. No Vault is configured here."
            : "The database, Redis and Vault answer.";
        return Section("core", "Core", Ok, reason, figures);
    }

    private static string CoreLabel(string name) => name switch
    {
        "database" => "Database",
        "redis" => "Redis",
        "vault" => "Vault",
        _ => name,
    };

    /// <summary>What a check that isn't Healthy means. The tile names the check and its status first (RUN8 Phase 12:
    /// "Degraded" alone could be Vault or Redis), e.g. "Vault: Degraded. Vault is sealed: ...". Only the checks' own
    /// names, statuses and Vault's fixed description ("Vault is sealed"): never a secret or a connection string.</summary>
    private static string CoreProblem(string name, CoreCheckResult check) => name switch
    {
        "database" => "The database isn't responding normally. Most of the app won't work.",
        "redis" => "Sign-ins, bookings and rate limits are affected.",
        "vault" => $"{check.Description ?? "Vault is not healthy"}: every POK card payment fails until it is fixed.",
        _ => $"{name} is {check.Status}.",
    };

    // ---------------------------------------------------------------- Background jobs

    public static HealthSectionResponse Jobs(BackgroundJobSnapshot snapshot, IReadOnlyList<HealthRecurringJobResponse> recurring)
    {
        int late = recurring.Count(r => r.State == Warn);
        List<HealthFigureResponse> figures =
        [
            // RUN8 Phase 12: a capped read is a lower bound, so it says "500+", never a number that looks exact.
            snapshot.FailedSinceCapped
                ? Text("Failed (24 h)", $"{snapshot.FailedSince}+")
                : Count("Failed (24 h)", snapshot.FailedSince),
            Count("Processing", snapshot.Processing),
            Count("Enqueued", snapshot.Enqueued),
            Count("Scheduled", snapshot.Scheduled),
            Count("Recurring jobs late or failed", late),
            Count("Job servers", snapshot.Servers),
        ];

        if (snapshot.Servers == 0)
            return Section("jobs", "Background jobs", Fail, "No job server is running: reminders, emails and billing jobs don't run.", figures);
        if (late >= LateRecurringJobsForFail)
            return Section("jobs", "Background jobs", Fail, $"{late} recurring jobs are late or failed: the job server may be stuck.", figures);

        List<string> problems = [];
        if (snapshot.FailedSinceCapped) problems.Add($"{snapshot.FailedSince} or more background jobs failed in the last 24 hours.");
        else if (snapshot.FailedSince > 0) problems.Add($"{Plural(snapshot.FailedSince, "job")} failed in the last 24 hours.");
        if (late > 0) problems.Add($"{Plural(late, "recurring job")} {(late == 1 ? "is" : "are")} late or failed.");
        return problems.Count > 0
            ? Section("jobs", "Background jobs", Warn, string.Join(" ", problems), figures)
            : Section("jobs", "Background jobs", Ok, "No failed jobs in the last 24 hours; every recurring job ran on time.", figures);
    }

    public static HealthRecurringJobResponse RecurringJob(RecurringJobInfo job, DateTime nowUtc)
    {
        string state = Ok;
        string? reason = null;
        TimeSpan? interval = CronInterval(job.Cron);

        if (string.Equals(job.LastJobState, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            state = Warn;
            reason = "Its last run failed.";
        }
        else if (interval is not null && job.LastExecutionUtc is not null && nowUtc - job.LastExecutionUtc.Value > interval.Value * 2)
        {
            state = Warn;
            reason = "Late: no run for more than twice its interval.";
        }
        else if (interval is not null && job.LastExecutionUtc is null && job.CreatedAtUtc is not null
                 && nowUtc - job.CreatedAtUtc.Value > interval.Value * 2)
        {
            state = Warn;
            reason = "Has never run.";
        }

        return new HealthRecurringJobResponse(job.Id, job.LastJobState, job.LastExecutionUtc, job.NextExecutionUtc, state, reason);
    }

    /// <summary>
    /// The longest gap between two runs of a five-field cron (minute hour day-of-month month day-of-week), or null when
    /// it can't tell (then only a failed last run warns). Coarse on purpose: "twice its interval" needs the order of
    /// magnitude, not the exact next occurrence. Weekday-only jobs count their weekend gap (Friday to Monday: 3 days).
    /// </summary>
    public static TimeSpan? CronInterval(string? cron)
    {
        if (string.IsNullOrWhiteSpace(cron)) return null;
        string[] f = cron.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (f.Length != 5) return null;
        (string minute, string hour, string dom, string month, string dow) = (f[0], f[1], f[2], f[3], f[4]);
        if (month != "*") return null;

        int? minuteGap = MaxGap(minute, 60);
        if (minuteGap is null) return null;
        if (hour == "*") return TimeSpan.FromMinutes(IsSingle(minute) ? 60 : minuteGap.Value);
        if (!IsSingle(minute)) return null; // several minutes inside fixed hours: not used here

        int? hourGap = MaxGap(hour, 24);
        if (hourGap is null) return null;
        if (!IsSingle(hour)) return dom == "*" && dow == "*" ? TimeSpan.FromHours(hourGap.Value) : null;

        if (dom == "*" && dow == "*") return TimeSpan.FromDays(1);
        if (dom == "*")
        {
            int? dayGap = MaxGap(dow.Replace('7', '0'), 7);
            return dayGap is null ? null : TimeSpan.FromDays(dayGap.Value);
        }
        if (dow == "*" && IsSingle(dom)) return TimeSpan.FromDays(31);
        return null;
    }

    private static bool IsSingle(string field) => int.TryParse(field, out _);

    /// <summary>The longest circular gap between the values a field allows, over a cycle of <paramref name="cycle"/>.</summary>
    private static int? MaxGap(string field, int cycle)
    {
        SortedSet<int> values = [];
        foreach (string part in field.Split(','))
        {
            if (part == "*") return 1;
            if (part.StartsWith("*/", StringComparison.Ordinal))
            {
                if (!int.TryParse(part[2..], out int step) || step <= 0) return null;
                for (int v = 0; v < cycle; v += step) values.Add(v);
                continue;
            }
            string[] range = part.Split('-');
            if (range.Length == 2 && int.TryParse(range[0], out int from) && int.TryParse(range[1], out int to) && from <= to && to < cycle)
            {
                for (int v = from; v <= to; v++) values.Add(v);
                continue;
            }
            if (!int.TryParse(part, out int single) || single < 0 || single >= cycle) return null;
            values.Add(single);
        }
        if (values.Count == 0) return null;
        int[] sorted = values.ToArray();
        int max = cycle - sorted[^1] + sorted[0];
        for (int i = 1; i < sorted.Length; i++) max = Math.Max(max, sorted[i] - sorted[i - 1]);
        return max;
    }

    // ---------------------------------------------------------------- Studio subscriptions (Flow B)

    public static HealthSectionResponse Subscriptions(SubscriptionHealthInput input, DateTime nowUtc)
    {
        HealthRecurringJobResponse? reconciliation = input.Reconciliation is null ? null : RecurringJob(input.Reconciliation, nowUtc);
        List<HealthFigureResponse> figures =
        [
            Count("POK events received (24 h)", input.EventsReceived),
            Count("Events that failed to process (24 h)", input.EventsFailed),
            new("Last reconciliation run", null, input.Reconciliation?.LastExecutionUtc, input.Reconciliation is null ? "Not scheduled" : input.Reconciliation.LastJobState),
        ];
        foreach ((string status, int count) in input.PeriodEndChargesByStatus.OrderBy(p => p.Key, StringComparer.Ordinal))
            figures.Add(Count($"Period-end charges: {status}", count));
        figures.Add(Count("Refunds to pay", input.RefundsToPay));
        if (input.OldestRefundDueUtc is not null) figures.Add(new("Oldest refund due", null, input.OldestRefundDueUtc, null));

        bool refundOverdue = input.OldestRefundDueUtc is not null && input.OldestRefundDueUtc.Value < nowUtc;
        List<string> fails = [];
        if (input.EventsFailed >= FailedEventsForFail)
            fails.Add($"{input.EventsFailed} POK subscription events failed to process: subscriptions may be out of step with POK.");
        if (refundOverdue) fails.Add("A bank-transfer refund is past its due date.");
        if (fails.Count > 0) return Section("subscriptions", "Studio subscriptions", Fail, string.Join(" ", fails), figures);

        List<string> warns = [];
        if (input.EventsFailed > 0) warns.Add($"{Plural(input.EventsFailed, "POK subscription event")} failed to process.");
        if (reconciliation?.State == Warn) warns.Add($"The POK reconciliation job: {reconciliation.Reason}");
        int failedCharges = input.PeriodEndChargesByStatus.Where(p => p.Key is "Failed" or "Retrying").Sum(p => p.Value);
        if (failedCharges > 0) warns.Add($"{Plural(failedCharges, "period-end charge")} failed or {(failedCharges == 1 ? "is" : "are")} retrying.");
        if (warns.Count > 0) return Section("subscriptions", "Studio subscriptions", Warn, string.Join(" ", warns), figures);

        string reason = input.RefundsToPay > 0
            ? $"POK events are processed. {Plural(input.RefundsToPay, "refund")} to pay, none overdue."
            : "POK events are processed; no refund to pay.";
        return Section("subscriptions", "Studio subscriptions", Ok, reason, figures);
    }

    // ---------------------------------------------------------------- Client deposits (Flow A)

    public static HealthSectionResponse Deposits(DepositHealthInput input)
    {
        List<HealthFigureResponse> figures =
        [
            Count("Studios with POK connected", input.StudiosConnected),
            Count("Card deposits taken (24 h)", input.CardDepositsTaken),
            Count("Card deposits refunded (24 h)", input.CardDepositsRefunded),
            Count("Card payments failed (24 h)", input.CardPaymentsFailed),
        ];
        if (input.CardPaymentsFailed >= FailedCardPaymentsForWarn && input.CardPaymentsFailed > input.CardDepositsTaken)
            return Section("deposits", "Client deposits", Warn,
                $"{input.CardPaymentsFailed} card payments failed and {input.CardDepositsTaken} went through in the last 24 hours: check POK.", figures);
        return Section("deposits", "Client deposits", Ok,
            $"{Plural(input.CardDepositsTaken, "card deposit")} taken and {input.CardDepositsRefunded} refunded in the last 24 hours.", figures);
    }

    // ---------------------------------------------------------------- Studio webhooks

    public static HealthSectionResponse Webhooks(WebhookHealthInput input)
    {
        List<HealthFigureResponse> figures =
        [
            Count("Deliveries (24 h)", input.Attempts),
            Count("Failed deliveries (24 h)", input.Failed),
        ];
        if (input.Failed >= FailedWebhooksForFail && input.Failed * 2 >= input.Attempts)
            return Section("webhooks", "Studio webhooks", Fail,
                $"{input.Failed} of {input.Attempts} webhook deliveries failed in the last 24 hours.", figures);
        if (input.Failed > 0)
            return Section("webhooks", "Studio webhooks", Warn,
                $"{Plural(input.Failed, "webhook delivery", "webhook deliveries")} failed in the last 24 hours.", figures);
        return Section("webhooks", "Studio webhooks", Ok,
            input.Attempts == 0 ? "No webhook deliveries in the last 24 hours." : "No failed webhook deliveries in the last 24 hours.", figures);
    }

    // ---------------------------------------------------------------- Email and SMS

    public static HealthSectionResponse Messages(MessageHealthInput input)
    {
        List<HealthFigureResponse> figures =
        [
            Count("Emails sent (24 h)", input.EmailSent),
            Count("Emails failed (24 h)", input.EmailFailed),
            Count("SMS sent (24 h)", input.SmsSent),
            Count("SMS failed (24 h)", input.SmsFailed),
        ];
        List<string> fails = [];
        if (input.EmailFailed >= FailedMessagesForFail && input.EmailSent == 0)
            fails.Add($"No email went out and {input.EmailFailed} failed in the last 24 hours: the email provider may be down.");
        if (input.SmsFailed >= FailedMessagesForFail && input.SmsSent == 0)
            fails.Add($"No SMS went out and {input.SmsFailed} failed in the last 24 hours: the SMS provider may be down.");
        if (fails.Count > 0) return Section("messages", "Email and SMS", Fail, string.Join(" ", fails), figures);

        int failed = input.EmailFailed + input.SmsFailed;
        if (failed > 0)
            return Section("messages", "Email and SMS", Warn, $"{Plural(failed, "message")} failed in the last 24 hours.", figures);
        return Section("messages", "Email and SMS", Ok, "No failed email or SMS in the last 24 hours.", figures);
    }

    // ---------------------------------------------------------------- helpers

    public static HealthSectionResponse Unavailable(string key, string title, string what) =>
        Section(key, title, Fail, $"Couldn't read {what}. The page will try again on the next refresh.", []);

    private static HealthSectionResponse Section(string key, string title, string state, string reason, List<HealthFigureResponse> figures) =>
        new(key, title, state, reason, figures);

    private static HealthFigureResponse Count(string label, int count) => new(label, count, null, null);

    private static HealthFigureResponse Text(string label, string text) => new(label, null, null, text);

    private static string Plural(int n, string singular, string? plural = null) =>
        n == 1 ? $"1 {singular}" : $"{n} {plural ?? singular + "s"}";
}
