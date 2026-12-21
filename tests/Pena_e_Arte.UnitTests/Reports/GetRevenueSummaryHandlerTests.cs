using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Reports.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Reports;

public class GetRevenueSummaryHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public GetRevenueSummaryHandlerTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Test", Slug = "test", CountryCode = "AL", Currency = "EUR" });
        _db.SaveChanges();
    }

    private GetRevenueSummaryHandler CreateSut() =>
        new(_db, _tenant, NullLogger<GetRevenueSummaryHandler>.Instance);

    [Fact]
    public async Task Handle_NoPayments_ReturnsEmptyTrendAndEmptyPerArtist()
    {
        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Should().HaveCount(12);
        result.MonthlyTrend.Should().OnlyContain(p => p.Revenue == 0m);
        result.PerArtist.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PaidPaymentThisMonth_ContributesToTrendAndPerArtist()
    {
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid apptId = await SeedAppointment(artistId);
        await SeedPayment(apptId, 50m, PaymentStatus.Paid, DateTime.UtcNow);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Last().Revenue.Should().Be(50m);
        result.PerArtist.Should().ContainSingle(a => a.ArtistId == artistId && a.Revenue == 50m
            && a.ArtistName == "Luna Artista");
    }

    [Fact]
    public async Task Handle_NonPaidPayment_ExcludedFromTrendAndPerArtist()
    {
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid apptId = await SeedAppointment(artistId);
        await SeedPayment(apptId, 50m, PaymentStatus.Pending, null);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Should().OnlyContain(p => p.Revenue == 0m);
        result.PerArtist.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PaymentOutsideSelectedPeriod_ExcludedFromPerArtistButCountsInTrend()
    {
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid apptId = await SeedAppointment(artistId);
        // Paid 6 months ago — still within the 12-month trend, but outside the
        // default 30-day per-artist period.
        DateTime paidAt = DateTime.UtcNow.AddMonths(-6);
        await SeedPayment(apptId, 80m, PaymentStatus.Paid, paidAt);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Sum(p => p.Revenue).Should().Be(80m);
        result.PerArtist.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_MultipleArtists_SortedByRevenueDescending()
    {
        Guid highArtist = await SeedArtist("High", "Earner");
        Guid lowArtist = await SeedArtist("Low", "Earner");

        Guid apptHigh = await SeedAppointment(highArtist);
        Guid apptLow = await SeedAppointment(lowArtist);
        await SeedPayment(apptHigh, 200m, PaymentStatus.Paid, DateTime.UtcNow);
        await SeedPayment(apptLow, 30m, PaymentStatus.Paid, DateTime.UtcNow);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.PerArtist.Should().HaveCount(2);
        result.PerArtist[0].ArtistId.Should().Be(highArtist);
        result.PerArtist[1].ArtistId.Should().Be(lowArtist);
    }

    [Fact]
    public async Task Handle_SameArtistMultiplePayments_AggregatesRevenue()
    {
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid appt1 = await SeedAppointment(artistId);
        Guid appt2 = await SeedAppointment(artistId);
        await SeedPayment(appt1, 40m, PaymentStatus.Paid, DateTime.UtcNow);
        await SeedPayment(appt2, 60m, PaymentStatus.Paid, DateTime.UtcNow);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.PerArtist.Should().ContainSingle(a => a.ArtistId == artistId && a.Revenue == 100m);
    }

    [Fact]
    public async Task Handle_PartiallyRefundedPayment_CountsOnlyRetainedAmount()
    {
        // Regression: a late self-cancellation with a studio's partial-refund policy leaves
        // Status == Refunded (there's no PartiallyRefunded status) — the retained portion
        // must still show up as revenue, not disappear entirely.
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid apptId = await SeedAppointment(artistId);
        await SeedPayment(apptId, 100m, PaymentStatus.Refunded, DateTime.UtcNow, refundedAmount: 50m);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Last().Revenue.Should().Be(50m);
        result.PerArtist.Should().ContainSingle(a => a.ArtistId == artistId && a.Revenue == 50m);
    }

    [Fact]
    public async Task Handle_FullyRefundedPayment_ContributesZeroRevenue()
    {
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid apptId = await SeedAppointment(artistId);
        await SeedPayment(apptId, 100m, PaymentStatus.Refunded, DateTime.UtcNow, refundedAmount: 100m);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Should().OnlyContain(p => p.Revenue == 0m);
        result.PerArtist.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PaidUnrefundedPayment_ReportsFullAmount_NoPlatformCutDeducted()
    {
        // ADR-0001 Amendment B regression guard: Flow A never takes a platform commission, so a
        // fully-paid deposit's full Amount — not some lesser figure — is what reaches revenue
        // reporting. Payment.PlatformFeeAmount was removed, not zeroed; this guards against
        // anything ever recomputing a smaller "available to studio" figure again.
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid apptId = await SeedAppointment(artistId);
        await SeedPayment(apptId, 123.45m, PaymentStatus.Paid, DateTime.UtcNow);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Last().Revenue.Should().Be(123.45m);
        result.PerArtist.Should().ContainSingle(a => a.ArtistId == artistId && a.Revenue == 123.45m);
    }

    [Fact]
    public async Task Handle_RefundedPaymentWithNoRefundedAmountRecorded_CountsFullAmount()
    {
        // Defensive: a Refunded payment with RefundedAmount left null (shouldn't happen for
        // new cancellations, but guards old/pre-migration rows) must not double-count revenue
        // by treating null as "nothing refunded" rather than crashing or under-counting.
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid apptId = await SeedAppointment(artistId);
        await SeedPayment(apptId, 100m, PaymentStatus.Refunded, DateTime.UtcNow, refundedAmount: null);

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Last().Revenue.Should().Be(100m);
    }

    [Fact]
    public async Task Handle_MixOfStudioAndOtherCurrencyPayments_ExcludesOtherCurrencyFromTotals()
    {
        Guid artistId = await SeedArtist("Luna", "Artista");
        Guid appt1 = await SeedAppointment(artistId);
        Guid appt2 = await SeedAppointment(artistId);
        Guid appt3 = await SeedAppointment(artistId);
        await SeedPayment(appt1, 100m, PaymentStatus.Paid, DateTime.UtcNow);
        await SeedPayment(appt2, 200m, PaymentStatus.Paid, DateTime.UtcNow);
        // A planted ALL payment — must never be added into a EUR studio's totals.
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = appt3,
            ClientId = Guid.NewGuid(),
            Amount = 5000m,
            Currency = "ALL",
            Status = PaymentStatus.Paid,
            Method = ClientPaymentMethod.Card,
            PaidAt = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync();

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.MonthlyTrend.Sum(p => p.Revenue).Should().Be(300m);
        result.PerArtist.Should().ContainSingle(a => a.ArtistId == artistId && a.Revenue == 300m);
        result.Currency.Should().Be("EUR");
        result.ExcludedOtherCurrencyCount.Should().Be(1);
    }

    // OWNER-DASHBOARD (21 Dec 2026): the dashboard's "Revenue today" reads PeriodTotal, so it must be exactly what
    // PerArtist shows plus what no artist can show (a payment on an unassigned appointment), by the same rules:
    // the retained amount, the studio's currency only.
    [Fact]
    public async Task Handle_PeriodTotal_IsPerArtistPlusPaymentsWithNoArtist_SameRules()
    {
        Guid luna = await SeedArtist("Luna", "Artista");
        Guid mira = await SeedArtist("Mira", "Artista");
        await SeedPayment(await SeedAppointment(luna), 120m, PaymentStatus.Paid, DateTime.UtcNow);
        // Partly refunded: 100 paid, 40 back, 60 kept.
        await SeedPayment(await SeedAppointment(mira), 100m, PaymentStatus.Refunded, DateTime.UtcNow, refundedAmount: 40m);
        // Fully refunded: kept nothing, so it adds nothing and isn't counted.
        await SeedPayment(await SeedAppointment(mira), 70m, PaymentStatus.Refunded, DateTime.UtcNow, refundedAmount: 70m);
        // No artist yet (a studio-choice request): in the total, not in PerArtist.
        Guid unassigned = await SeedAppointment(luna);
        Appointment stored = _db.Appointments.Single(a => a.Id == unassigned);
        stored.ArtistId = null;
        await _db.SaveChangesAsync();
        await SeedPayment(unassigned, 25m, PaymentStatus.Paid, DateTime.UtcNow);
        // Another currency: excluded and counted as today.
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = await SeedAppointment(luna),
            ClientId = Guid.NewGuid(),
            Amount = 9000m,
            Currency = "ALL",
            Status = PaymentStatus.Paid,
            Method = ClientPaymentMethod.Card,
            PaidAt = DateTime.UtcNow,
        });
        // Outside the period: in the trend only.
        await SeedPayment(await SeedAppointment(luna), 500m, PaymentStatus.Paid, DateTime.UtcNow.AddMonths(-3));
        await _db.SaveChangesAsync();

        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.PerArtist.Sum(a => a.Revenue).Should().Be(180m);
        result.PeriodTotal.Should().Be(result.PerArtist.Sum(a => a.Revenue) + 25m);
        result.PeriodTotal.Should().Be(205m);
        result.PeriodPaymentCount.Should().Be(3, "the full payment, the partly refunded one and the unassigned one kept money");
        result.ExcludedOtherCurrencyCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_PeriodTotal_FollowsTheRequestedPeriod()
    {
        Guid luna = await SeedArtist("Luna", "Artista");
        DateTime today = DateTime.UtcNow.Date;
        await SeedPayment(await SeedAppointment(luna), 40m, PaymentStatus.Paid, today.AddHours(1));
        await SeedPayment(await SeedAppointment(luna), 60m, PaymentStatus.Paid, today.AddDays(-1).AddHours(1));

        RevenueSummaryResponse result = await CreateSut().Handle(
            new GetRevenueSummaryQuery(today, today.AddDays(1).AddTicks(-1)), default);

        result.PeriodTotal.Should().Be(40m);
        result.PeriodPaymentCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_NoPaymentsInThePeriod_TotalAndCountAreZero()
    {
        RevenueSummaryResponse result = await CreateSut().Handle(new GetRevenueSummaryQuery(), default);

        result.PeriodTotal.Should().Be(0m);
        result.PeriodPaymentCount.Should().Be(0);
    }

    private async Task<Guid> SeedArtist(string firstName, string lastName)
    {
        Artist artist = new()
        {
            StudioId = _studioId,
            FirstName = firstName,
            LastName = lastName,
            Email = $"{Guid.NewGuid():N}@test.com",
        };
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();
        return artist.Id;
    }

    private async Task<Guid> SeedAppointment(Guid artistId)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = artistId,
            ClientId = Guid.NewGuid(),
            Date = DateTime.UtcNow.AddDays(1),
            EndDate = DateTime.UtcNow.AddDays(1).AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Completed,
            DepositStatus = DepositStatus.Paid,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        return appointment.Id;
    }

    private async Task SeedPayment(
        Guid appointmentId, decimal amount, PaymentStatus status, DateTime? paidAt,
        decimal? refundedAmount = null)
    {
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = appointmentId,
            ClientId = Guid.NewGuid(),
            Amount = amount,
            Currency = "EUR",
            Status = status,
            Method = ClientPaymentMethod.Card,
            PaidAt = paidAt,
            RefundedAmount = refundedAmount,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }
}
