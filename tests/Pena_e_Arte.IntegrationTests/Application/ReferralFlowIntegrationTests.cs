using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Referrals.Commands;
using Pena_e_Arte.Application.Referrals.Queries;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

[Collection("Database")]
public class ReferralFlowIntegrationTests(DatabaseFixture fixture)
{
    // ── GenerateReferralCode ────────────────────────────────────────────────────

    [Fact]
    public async Task GenerateReferralCode_NewStudio_PersistsCodeAndReturnsShareUrl()
    {
        Guid studioId = await SeedReferringStudio();

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        GenerateReferralCodeHandler handler = new(db, MakeTenant(studioId), NullLogger<GenerateReferralCodeHandler>.Instance);

        ReferralCodeResponse result =
            await handler.Handle(new GenerateReferralCodeCommand(studioId), default);

        result.Code.Should().HaveLength(8);
        result.IsActive.Should().BeTrue();
        result.ShareUrl.Should().Be($"https://tattooos.co/register?ref={result.Code}");

        ReferralCode? stored = await db.ReferralCodes
            .FirstOrDefaultAsync(r => r.Id == result.Id);
        stored.Should().NotBeNull();
        stored!.Code.Should().Be(result.Code);
    }

    // ── GetReferralCode ─────────────────────────────────────────────────────────

    [Fact]
    public async Task GetReferralCode_AfterGenerate_ReturnsActiveCode()
    {
        Guid studioId = await SeedReferringStudio();
        string code = await GenerateCode(studioId);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        GetReferralCodeHandler handler = new(db, MakeTenant(studioId));

        ReferralCodeResponse? result =
            await handler.Handle(new GetReferralCodeQuery(studioId), default);

        result.Should().NotBeNull();
        result!.Code.Should().Be(code);
    }

    [Fact]
    public async Task GetReferralCode_NoCodeGenerated_ReturnsNull()
    {
        Guid studioId = await SeedReferringStudio();

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        GetReferralCodeHandler handler = new(db, MakeTenant(studioId));

        ReferralCodeResponse? result =
            await handler.Handle(new GetReferralCodeQuery(studioId), default);

        result.Should().BeNull();
    }

    // ── Registering with a code ─────────────────────────────────────────────────
    // W9: the three "full referral flow" tests went with the Stripe coupons they exercised (the new studio's
    // first-month discount and the referrer's reward). This is what a valid code still does. RUN8 Phase 3 (REF2):
    // registering with a valid code records one redemption again (no discount, no reward), so the owner's
    // "Studios that joined" counts it; choosing Free later doesn't remove it.

    [Fact]
    public async Task RegisterWithCode_StoresThePendingCode_ChoosingFreeClearsIt_AndRecordsOneRedemption()
    {
        Guid referringStudioId = await SeedReferringStudio();
        string code = await GenerateCode(referringStudioId);

        RegisterStudioOwnerHandler registerHandler = OwnerSignUp.Handler(
            fixture.CreateDbContext(Guid.Empty),
            Substitute.For<IJobScheduler>(),
            Substitute.For<ISender>(),
            TimeProvider.System,
            NullLogger<RegisterStudioOwnerHandler>.Instance);
        string newSlug = ("ref-" + Guid.NewGuid().ToString("N"))[..20];
        StudioResponse newStudio = await registerHandler.Handle(
            OwnerSignUp.Command(new RegisterStudioRequest(
                Name: "New Referred Studio",
                Slug: newSlug,
                City: "Lisboa",
                Latitude: 38.7,
                Longitude: -9.1,
                OwnerEmail: $"{newSlug}@test.com",
                Nipt: UniqueTestNipt(),
                AddressLine1: "123 Test Street",
                CountryCode: "AL",
                ReferralCode: code)),
            default);

        Guid codeId;
        await using (AppDbContext afterRegister = fixture.CreateDbContext(Guid.Empty))
        {
            codeId = (await afterRegister.ReferralCodes.SingleAsync(r => r.Code == code)).Id;
            (await afterRegister.Studios.SingleAsync(s => s.Id == newStudio.Id)).PendingReferralCodeId.Should().Be(codeId);
        }

        Guid freePlanId;
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            Plan free = new() { Name = "Free" };
            free.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });
            seed.Plans.Add(free);
            await seed.SaveChangesAsync();
            freePlanId = free.Id;
        }
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            await new CreateSubscriptionHandler(db, MakeTenant(newStudio.Id))
                .Handle(new CreateSubscriptionCommand(new CreateSubscriptionRequest(freePlanId, "Monthly")), default);
        }

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.Studios.SingleAsync(s => s.Id == newStudio.Id)).PendingReferralCodeId.Should().BeNull();
        ReferralRedemption redemption = await verify.ReferralRedemptions.SingleAsync(r => r.ReferralCodeId == codeId);
        redemption.NewStudioId.Should().Be(newStudio.Id);
        redemption.DiscountApplied.Should().BeFalse("POK has no coupon: the referred studio's benefit is the longer trial");
        (await verify.ReferralCodes.SingleAsync(r => r.Id == codeId)).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task RegisterWithInvalidCode_ThrowsBusinessRuleViolationException()
    {
        RegisterStudioOwnerHandler handler = OwnerSignUp.Handler(
            fixture.CreateDbContext(Guid.Empty),
            Substitute.For<IJobScheduler>(),
            Substitute.For<ISender>(),
            TimeProvider.System,
            NullLogger<RegisterStudioOwnerHandler>.Instance);

        string newSlug = ("bad-" + Guid.NewGuid().ToString("N"))[..20];
        Func<Task> act = () => handler.Handle(
            OwnerSignUp.Command(new RegisterStudioRequest(
                Name: "Bad Code Studio",
                Slug: newSlug,
                City: "Porto",
                Latitude: 41.1,
                Longitude: -8.6,
                OwnerEmail: $"{newSlug}@test.com",
                Nipt: UniqueTestNipt(),
                AddressLine1: "123 Test Street",
                CountryCode: "AL",
                ReferralCode: "BADCODE1")),
            default);

        await act.Should().ThrowAsync<Pena_e_Arte.Domain.Exceptions.BusinessRuleViolationException>()
            .WithMessage("*invalid*");
    }

    // REF1 (D13): a valid referral code gives 30 more trial days, and the grace period starts after them.
    [Theory]
    [InlineData(true, 44)]
    [InlineData(false, 14)]
    public async Task Register_StoresTheTrialAndGraceDates_WithAndWithoutAReferralCode(bool withCode, int trialDays)
    {
        DateTime now = new(2026, 12, 8, 10, 30, 0, DateTimeKind.Utc);
        string? code = withCode ? await GenerateCode(await SeedReferringStudio()) : null;

        RegisterStudioOwnerHandler handler = OwnerSignUp.Handler(
            fixture.CreateDbContext(Guid.Empty),
            Substitute.For<IJobScheduler>(),
            Substitute.For<ISender>(),
            new TestClock(now),
            NullLogger<RegisterStudioOwnerHandler>.Instance);

        string newSlug = ("trial-" + Guid.NewGuid().ToString("N"))[..20];
        StudioResponse newStudio = await handler.Handle(
            OwnerSignUp.Command(new RegisterStudioRequest(
                Name: "Trial Length Studio",
                Slug: newSlug,
                City: "Tirana",
                Latitude: 41.3,
                Longitude: 19.8,
                OwnerEmail: $"{newSlug}@test.com",
                Nipt: UniqueTestNipt(),
                AddressLine1: "123 Test Street",
                CountryCode: "AL",
                ReferralCode: code)),
            default);

        await using AppDbContext verifyDb = fixture.CreateDbContext(Guid.Empty);
        Studio stored = await verifyDb.Studios.SingleAsync(s => s.Id == newStudio.Id);
        Subscription subscription = await verifyDb.Subscriptions.SingleAsync(s => s.StudioId == newStudio.Id);

        DateTime trialEnd = now.AddDays(trialDays);
        stored.TrialExpiresAt.Should().Be(trialEnd);
        stored.PendingReferralCodeId.HasValue.Should().Be(withCode);
        subscription.Status.Should().Be(SubscriptionStatus.Trialing);
        subscription.TrialExpiresAt.Should().Be(trialEnd);
        subscription.CurrentPeriodEnd.Should().Be(trialEnd);
        subscription.GracePeriodEnd.Should().Be(trialEnd.AddDays(7));
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────

    private async Task<Guid> SeedReferringStudio()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = "Referring Studio",
            Slug = ("ref-src-" + Guid.NewGuid().ToString("N"))[..20],
            City = "Porto",
            OwnerEmail = $"ref{Guid.NewGuid():N}@test.com",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        db.Studios.Add(studio);
        await db.SaveChangesAsync();
        return studio.Id;
    }

    private async Task<string> GenerateCode(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        GenerateReferralCodeHandler handler = new(db, MakeTenant(studioId), NullLogger<GenerateReferralCodeHandler>.Instance);
        ReferralCodeResponse result = await handler.Handle(new GenerateReferralCodeCommand(studioId), default);
        return result.Code;
    }

    private static ICurrentTenant MakeTenant(Guid studioId)
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(studioId);
        return tenant;
    }

    private static string UniqueTestNipt() => $"L{(uint)Guid.NewGuid().GetHashCode() % 100000000:D8}A";
}
