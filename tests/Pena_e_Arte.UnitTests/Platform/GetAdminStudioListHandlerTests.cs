using FluentAssertions;
using FluentValidation.Results;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

/// <summary>
/// D08 part 2: the paged admin studio list's rules, per filter and per sort. The SQL translation of the same
/// rules is proven against real MySQL in PlatformStudioEndpointTests.
/// </summary>
public class GetAdminStudioListHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private Task<AdminStudioListResponse> List(GetAdminStudioListQuery query) =>
        new GetAdminStudioListHandler(_db).Handle(query, default);

    // ── Filters ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Active", "active")]
    [InlineData("Trialing", "trialing")]
    [InlineData("GracePeriod", "grace")]
    [InlineData("PastDue", "pastdue")]
    [InlineData("Cancelled", "cancelled")]
    [InlineData("NoSubscription", "nosub")]
    [InlineData("Suspended", "suspended")]
    public async Task StatusFilter_MatchesTheEffectiveStatus(string status, string expectedName)
    {
        await SeedOnePerStatus();

        AdminStudioListResponse result = await List(new GetAdminStudioListQuery(Status: status));

        result.Items.Select(i => i.Name).Should().Equal(expectedName);
        result.TotalCount.Should().Be(1);
        result.UnfilteredCount.Should().Be(7);
    }

    [Fact]
    public async Task StatusFilter_ASuspendedStudioIsNeverItsSubscriptionStatus()
    {
        Seed("suspended-active", isActive: false, SubscriptionStatus.Active);
        await _db.SaveChangesAsync();

        (await List(new GetAdminStudioListQuery(Status: "Active"))).Items.Should().BeEmpty();
        (await List(new GetAdminStudioListQuery(Status: "Suspended"))).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task PlanFilter_ByName_AndNoneMeansNoSubscriptionOrNoPlan()
    {
        Plan studioPlan = new() { Name = "Studio" };
        _db.Plans.Add(studioPlan);
        Seed("on-plan", true, SubscriptionStatus.Active, studioPlan);
        Seed("no-sub", true);
        Seed("no-plan", true, SubscriptionStatus.Trialing);
        await _db.SaveChangesAsync();

        (await List(new GetAdminStudioListQuery(Plan: "Studio"))).Items.Select(i => i.Name).Should().Equal("on-plan");
        (await List(new GetAdminStudioListQuery(Plan: "none"))).Items.Select(i => i.Name)
            .Should().BeEquivalentTo("no-sub", "no-plan");
        (await List(new GetAdminStudioListQuery(Plan: "Other"))).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Search_MatchesNameOrSlug_CaseInsensitively_AndTrimmed()
    {
        Seed("Needle Works", true, slug: "needle-works");
        Seed("Black Rose", true, slug: "br-tirana");
        Seed("Ink", true, slug: "ink");
        await _db.SaveChangesAsync();

        (await List(new GetAdminStudioListQuery(Search: "  NEEDLE "))).Items.Select(i => i.Name).Should().Equal("Needle Works");
        (await List(new GetAdminStudioListQuery(Search: "tirana"))).Items.Select(i => i.Name).Should().Equal("Black Rose");
        (await List(new GetAdminStudioListQuery(Search: "zzz"))).Items.Should().BeEmpty();
    }

    // ── Sorts ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task StatusSort_IsTheAtRiskFirstOrder_OneStudioPerStatus()
    {
        await SeedOnePerStatus();

        AdminStudioListResponse result = await List(new GetAdminStudioListQuery(PageSize: 100));

        // The old STATUS_SORT_ORDER: Suspended 0, PastDue 1, GracePeriod 2, Trialing 3, Active 4,
        // NoSubscription 5, Cancelled 6.
        result.Items.Select(i => i.Name).Should().Equal(
            "suspended", "pastdue", "grace", "trialing", "active", "nosub", "cancelled");
    }

    [Fact]
    public async Task StatusSort_BreaksTiesByName()
    {
        Seed("charlie", true, SubscriptionStatus.Active);
        Seed("alpha", true, SubscriptionStatus.Active);
        Seed("bravo", true, SubscriptionStatus.Active);
        await _db.SaveChangesAsync();

        (await List(new GetAdminStudioListQuery())).Items.Select(i => i.Name).Should().Equal("alpha", "bravo", "charlie");
    }

    [Fact]
    public async Task NameSort_IgnoresStatus()
    {
        await SeedOnePerStatus();

        AdminStudioListResponse result = await List(new GetAdminStudioListQuery(Sort: "name", PageSize: 100));

        result.Items.Select(i => i.Name).Should().BeInAscendingOrder();
        result.Items.Should().HaveCount(7);
    }

    // ── Paging and focus ───────────────────────────────────────────────────────

    [Fact]
    public async Task Paging_ServesTheRequestedPage_AndClampsAPageBeyondTheEnd()
    {
        await SeedNumbered(25);

        AdminStudioListResponse third = await List(new GetAdminStudioListQuery(Page: 3, PageSize: 10));
        third.Items.Select(i => i.Name).Should().Equal("s20", "s21", "s22", "s23", "s24");
        third.Page.Should().Be(3);
        third.TotalCount.Should().Be(25);

        AdminStudioListResponse beyond = await List(new GetAdminStudioListQuery(Page: 7, PageSize: 10));
        beyond.Page.Should().Be(3);
        beyond.Items.Should().HaveCount(5);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(9, 1)]
    [InlineData(10, 2)]
    [InlineData(19, 2)]
    [InlineData(20, 3)]
    public async Task Focus_WithoutAPage_ServesThePageHoldingTheStudio_AtAPageBoundary(int index, int expectedPage)
    {
        List<Studio> studios = await SeedNumbered(25);

        AdminStudioListResponse result = await List(new GetAdminStudioListQuery(PageSize: 10, Focus: studios[index].Id));

        result.Page.Should().Be(expectedPage);
        result.Items.Select(i => i.Id).Should().Contain(studios[index].Id);
    }

    [Fact]
    public async Task Focus_CountsEveryEarlierRankBeforeTheFocusedStudiosOwnRank()
    {
        // Ten past-due studios named after "m", then the focused active one named "a": rank, not name, comes first.
        for (int i = 0; i < 10; i++) Seed($"z{i:00}", true, SubscriptionStatus.PastDue);
        Studio focus = Seed("a-active", true, SubscriptionStatus.Active);
        await _db.SaveChangesAsync();

        (await List(new GetAdminStudioListQuery(PageSize: 10, Focus: focus.Id))).Page.Should().Be(2);
        (await List(new GetAdminStudioListQuery(Sort: "name", PageSize: 10, Focus: focus.Id))).Page.Should().Be(1);
    }

    [Fact]
    public async Task Focus_LeftOutByTheFilters_ServesPageOne_AndAnExplicitPageWins()
    {
        List<Studio> studios = await SeedNumbered(15);

        (await List(new GetAdminStudioListQuery(Status: "PastDue", Focus: studios[12].Id))).Page.Should().Be(1);
        (await List(new GetAdminStudioListQuery(Page: 1, PageSize: 10, Focus: studios[12].Id))).Page.Should().Be(1);
        (await List(new GetAdminStudioListQuery(PageSize: 10, Focus: studios[12].Id))).Page.Should().Be(2);
    }

    // ── Row shape ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Row_CarriesTheSubscriptionFieldsTheRowReads_AndNoSubscriptionReadsAsSuch()
    {
        Plan plan = new() { Name = "Solo" };
        _db.Plans.Add(plan);
        Studio withSub = Seed("with", true, SubscriptionStatus.Active, plan, cancelAtPeriodEnd: true);
        Seed("without", true);
        await _db.SaveChangesAsync();

        List<AdminStudioListItemResponse> items = (await List(new GetAdminStudioListQuery(Sort: "name"))).Items;

        AdminStudioListItemResponse with = items.Single(i => i.Name == "with");
        with.SubscriptionStatus.Should().Be("Active");
        with.PlanName.Should().Be("Solo");
        with.CancelAtPeriodEnd.Should().BeTrue();
        with.CurrentPeriodEnd.Should().NotBeNull();
        with.Slug.Should().Be(withSub.Slug);

        AdminStudioListItemResponse without = items.Single(i => i.Name == "without");
        without.SubscriptionStatus.Should().Be("NoSubscription");
        without.PlanName.Should().BeNull();
        without.SubscriptionTrialExpiresAt.Should().BeNull();
        without.CurrentPeriodEnd.Should().BeNull();
        without.CancelAtPeriodEnd.Should().BeFalse();
        without.PlanId.Should().BeNull();
        without.BilledBy.Should().BeNull();
    }

    // CASH-PLANS: "Record payment" stands on a row that pays by hand, "Activate" on Free and a trial, neither on a card plan.
    [Fact]
    public async Task Row_SaysWhichPlanItIsOnAndWhoBillsIt()
    {
        Plan solo = new() { Name = "Solo" };
        Plan free = new() { Name = "Free" };
        PokSubscriptionPlan pokPlan = new() { PlanId = solo.Id, PokMerchantId = "merchant-1", PokPlanId = "pok-plan-1", Currency = "EUR", Amount = 20m };
        _db.Plans.AddRange(solo, free);
        _db.PokSubscriptionPlans.Add(pokPlan);
        Seed("cash", true, SubscriptionStatus.Active, solo, change: s => s.BilledUnitAmount = 20m);
        Seed("card", true, SubscriptionStatus.Active, solo, change: s =>
        {
            s.BilledUnitAmount = 20m;
            s.BilledCurrency = "eur";
            s.PokSubscriptionId = "pok-1";
            s.PokMerchantId = "merchant-1";
            s.PokSubscriptionPlanId = pokPlan.Id;
        });
        Seed("free", true, SubscriptionStatus.Active, free, change: s => s.BilledUnitAmount = 0m);
        Seed("trial", true, SubscriptionStatus.Trialing);
        await _db.SaveChangesAsync();

        List<AdminStudioListItemResponse> items = (await List(new GetAdminStudioListQuery(Sort: "name"))).Items;

        items.Select(i => (i.Name, i.BilledBy, i.PlanId)).Should().BeEquivalentTo(new (string, string?, Guid?)[]
        {
            ("cash", "Cash", solo.Id), ("card", "Pok", solo.Id), ("free", null, free.Id), ("trial", null, null),
        });
    }

    // ── Validator ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Validator_RejectsAPageSizeOutsideOneToTheCeiling(int pageSize)
    {
        ValidationResult result = new GetAdminStudioListValidator().Validate(new GetAdminStudioListQuery(PageSize: pageSize));
        result.IsValid.Should().BeFalse();
        result.Errors.Single().ErrorMessage.Should().Contain("between 1 and 100");
    }

    [Fact]
    public void Validator_AcceptsTheDefaults_AndEveryFilterStatus()
    {
        GetAdminStudioListValidator validator = new();
        validator.Validate(new GetAdminStudioListQuery()).IsValid.Should().BeTrue();
        validator.Validate(new GetAdminStudioListQuery(PageSize: 100, Page: 5, Sort: "name")).IsValid.Should().BeTrue();
        foreach (string status in GetAdminStudioListQuery.FilterStatuses)
        {
            validator.Validate(new GetAdminStudioListQuery(Status: status)).IsValid.Should().BeTrue(status);
        }
    }

    [Theory]
    [InlineData("Unknown", null, 1)]
    [InlineData(null, "createdAt", 1)]
    [InlineData(null, null, 0)]
    public void Validator_RejectsAnUnknownStatusOrSort_AndPageZero(string? status, string? sort, int page)
    {
        new GetAdminStudioListValidator().Validate(new GetAdminStudioListQuery(Status: status, Sort: sort, Page: page))
            .IsValid.Should().BeFalse();
    }

    // ── Seeding ────────────────────────────────────────────────────────────────

    private async Task SeedOnePerStatus()
    {
        Seed("active", true, SubscriptionStatus.Active);
        Seed("trialing", true, SubscriptionStatus.Trialing);
        Seed("grace", true, SubscriptionStatus.GracePeriod);
        Seed("pastdue", true, SubscriptionStatus.PastDue);
        Seed("cancelled", true, SubscriptionStatus.Cancelled);
        Seed("nosub", true);
        Seed("suspended", false, SubscriptionStatus.Trialing);
        await _db.SaveChangesAsync();
    }

    private async Task<List<Studio>> SeedNumbered(int n)
    {
        List<Studio> studios = [];
        for (int i = 0; i < n; i++) studios.Add(Seed($"s{i:00}", true));
        await _db.SaveChangesAsync();
        return studios;
    }

    private Studio Seed(
        string name, bool isActive, SubscriptionStatus? status = null, Plan? plan = null,
        string? slug = null, bool cancelAtPeriodEnd = false, Action<Subscription>? change = null)
    {
        Studio studio = new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Slug = slug ?? name,
            City = "Tirana",
            IsActive = isActive,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        _db.Studios.Add(studio);
        if (status is SubscriptionStatus s)
        {
            Subscription subscription = new()
            {
                StudioId = studio.Id,
                PlanId = plan?.Id,
                Plan = plan,
                Status = s,
                CancelAtPeriodEnd = cancelAtPeriodEnd,
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
                GracePeriodEnd = DateTime.UtcNow.AddDays(30),
            };
            change?.Invoke(subscription);
            _db.Subscriptions.Add(subscription);
        }
        return studio;
    }
}
