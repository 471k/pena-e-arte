namespace Pena_e_Arte.Domain.Entities;

public class Plan
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Marketing/display figure for "Save X% annually" copy and the admin editor's
    /// suggested-yearly-price helper — NOT itself a price. Real prices live on
    /// PlanPrice, one row per interval this tier actually offers. See architecture.md
    /// Decisions Log — "Plan/PlanPrice split".
    /// </summary>
    public int YearlyDiscountPercent { get; set; } = 17;
    public bool AllowBrandingRemoval { get; set; } = false;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Plan feature/usage limits. Null means unlimited (no PlanLimitBehavior check for
    /// that dimension). See docs/claude/architecture.md Decisions Log — "Plan usage limits".
    /// </summary>
    public int? MaxArtists { get; set; }
    public int? MaxAppointmentsPerMonth { get; set; }
    /// <summary>Retired in W3: not enforced; kept for history and admin API compatibility. The core tiers set it
    /// to null; SMS are metered by <see cref="MaxSmsPerMonth"/> instead.</summary>
    public int? MaxNotificationsPerMonth { get; set; }
    public int? MaxStorageGb { get; set; }
    public int? MaxLocations { get; set; }

    /// <summary>SMS a studio may send per calendar month; null = unlimited. When used up, messages go by email
    /// instead; never blocks an action (W3, D7). Counted on successful SMS NotificationLog rows since the UTC month
    /// start (ISmsAllowance).</summary>
    public int? MaxSmsPerMonth { get; set; }
    public bool AllowApiAccess { get; set; } = false;
    public bool PrioritySupport { get; set; } = false;

    /// <summary>Gates SendCampaignCommand — enforced: SendCampaignHandler throws
    /// BusinessRuleViolationException when false. Default false — must be explicitly
    /// granted per plan. AllowApiAccess gates the read-only API keys and webhooks feature
    /// (also real and enforced); PrioritySupport has no implementation and stays hidden
    /// from UI/Help. See architecture.md Decisions Log "AllowApiAccess/PrioritySupport
    /// verification".</summary>
    public bool AllowMarketingCampaigns { get; set; } = false;

    /// <summary>Campaign emails a studio may send per calendar month (UTC). CMP3 (RUN6): null = none (fail closed;
    /// it meant unlimited before), and the plan validators require a value when campaigns are on. A campaign larger
    /// than what is left is refused whole, before any email goes out (CMP1, ICampaignEmailAllowance). Only read
    /// when <see cref="AllowMarketingCampaigns"/> is true: that gate is checked first, so 0 on a plan without
    /// campaigns changes nothing.</summary>
    public int? MaxCampaignEmailsPerMonth { get; set; }

    public ICollection<PlanPrice> Prices { get; set; } = [];
    public ICollection<Subscription> Subscriptions { get; set; } = [];
}
