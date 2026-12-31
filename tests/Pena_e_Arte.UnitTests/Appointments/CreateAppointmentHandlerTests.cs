using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

public class CreateAppointmentHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly ISlotLocker _locker = Substitute.For<ISlotLocker>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IPlanLimitService _planLimits = Substitute.For<IPlanLimitService>();
    private readonly IBookingCapNotifier _capNotifier = Substitute.For<IBookingCapNotifier>();
    private readonly Guid _studioId = Guid.NewGuid();

    public CreateAppointmentHandlerTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _user.Role.Returns("owner");
        _locker.TryAcquireLockAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
               .Returns(true);

        _db.Studios.Add(new Studio { Id = _studioId, Name = "Test", Slug = "test", CountryCode = "AL", Currency = "EUR" });
        _db.SaveChanges();
    }

    private CreateAppointmentHandler CreateSut() =>
        new(_db, _tenant, _user, _locker, _jobs, _realtime, _sender, _planLimits,
            Substitute.For<IPaymentProvider>(), TimeProvider.System, _capNotifier);

    // W4: the pipeline check couldn't tell a client from staff; the handler decides (R6, R7).
    [Fact]
    public void CreateAppointmentCommand_IsNotPipelineQuotaChecked()
    {
        typeof(IQuotaCheckedCommand).IsAssignableFrom(typeof(CreateAppointmentCommand)).Should().BeFalse();
    }

    [Theory]
    [InlineData("artist")]
    [InlineData("owner")]
    [InlineData("admin")]
    public async Task Handle_StaffAtTheCap_IsRefused_WithTheUnchangedMessage_AndWritesNothing_R7(string role)
    {
        _user.Role.Returns(role);
        _planLimits.EnsureWithinLimitAsync(QuotaType.AppointmentsPerMonth, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException(
                "This studio's plan allows up to 20 appointments per month. Upgrade the plan to continue."));

        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        await act.Should().ThrowAsync<PlanLimitExceededException>()
            .WithMessage("This studio's plan allows up to 20 appointments per month. Upgrade the plan to continue.");
        _db.Appointments.Should().BeEmpty();
        await _capNotifier.DidNotReceiveWithAnyArgs().NotifyIfOverCapAsync(default, default);
    }

    [Fact]
    public async Task Handle_StaffUnderTheCap_IsChecked_ButNoOwnerNotice()
    {
        await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        await _planLimits.Received(1).EnsureWithinLimitAsync(QuotaType.AppointmentsPerMonth, Arg.Any<CancellationToken>());
        await _capNotifier.DidNotReceiveWithAnyArgs().NotifyIfOverCapAsync(default, default);
    }

    [Fact]
    public async Task Handle_ClientBooking_IsNeverCapChecked_AndTheOwnerNoticeRuns_R6_R8()
    {
        Guid jwtUserId = Guid.NewGuid();
        _user.Role.Returns("client");
        _user.UserId.Returns(jwtUserId);
        _db.Clients.Add(new Client
        {
            StudioId = _studioId,
            UserId = jwtUserId,
            FirstName = "Jwt",
            LastName = "Client",
            Email = $"{Guid.NewGuid()}@test.com",
        });
        await _db.SaveChangesAsync();
        // Even a cap check that would throw is never consulted for a client.
        _planLimits.EnsureWithinLimitAsync(Arg.Any<QuotaType>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException("must not be called"));

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        result.Should().NotBeNull();
        _db.Appointments.Should().ContainSingle();
        await _planLimits.DidNotReceiveWithAnyArgs().EnsureWithinLimitAsync(default(QuotaType), default);
        await _capNotifier.Received(1).NotifyIfOverCapAsync(_studioId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ValidRequest_ReturnsAppointmentResponse()
    {
        CreateAppointmentRequest req = ValidRequest();

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.ArtistId.Should().Be(req.ArtistId);
        result.ClientId.Should().Be(req.ClientId);
        result.Date.Should().Be(req.Date);
        result.DurationMinutes.Should().Be(req.DurationMinutes);
        result.DepositAmount.Should().Be(0m);
        result.StudioId.Should().Be(_studioId);
        result.Status.Should().Be(AppointmentStatus.Confirmed.ToString(), "staff bookings are confirmed at once");
    }

    // ── C09: a booking from a waitlist claim closes that offer ──

    [Fact]
    public async Task Handle_WithAWaitlistClaimToken_SendsTheCompletionAfterTheBookingIsSaved()
    {
        CreateAppointmentRequest req = ValidRequest() with { WaitlistClaimToken = "claim-token" };

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        (await _db.Appointments.AnyAsync(a => a.Id == result.Id)).Should().BeTrue();
        await _sender.Received(1).Send(
            Arg.Is<Pena_e_Arte.Application.Waitlists.Commands.CompleteWaitlistClaimCommand>(c =>
                c.StudioId == _studioId && c.ClientId == req.ClientId && c.Token == "claim-token"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithoutAWaitlistClaimToken_SendsNoCompletion()
    {
        await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        await _sender.DidNotReceiveWithAnyArgs().Send(
            default(Pena_e_Arte.Application.Waitlists.Commands.CompleteWaitlistClaimCommand)!, default);
    }

    [Fact]
    public async Task Handle_RequestWithStyle_PersistsAndRoundTripsStyleOnResponse()
    {
        CreateAppointmentRequest req = ValidRequest() with { Style = "blackwork" };

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.Style.Should().Be("blackwork");
        (await _db.BookingIntakes.SingleAsync(i => i.AppointmentId == result.Id)).Style.Should().Be("blackwork");
    }

    [Fact]
    public async Task Handle_RequestWithNullStyle_ReturnsNullStyleOnResponse()
    {
        CreateAppointmentRequest req = ValidRequest() with { Style = null };

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.Style.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ActiveFixedDepositRule_UsesRuleAmount()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        await _db.SaveChangesAsync();

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        result.DepositAmount.Should().Be(75m);
    }

    [Fact]
    public async Task Handle_NoActiveDepositRule_DepositAmountIsZero()
    {
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        result.DepositAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_InactiveDepositRule_DepositAmountIsZero()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = false });
        await _db.SaveChangesAsync();

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        result.DepositAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_ValidRequest_PersistsAppointmentToDb()
    {
        CreateAppointmentRequest req = ValidRequest();

        await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        _db.Appointments.Should().ContainSingle(a => a.ArtistId == req.ArtistId && a.StudioId == _studioId);
    }

    [Fact]
    public async Task Handle_ValidRequest_InvalidatesAppointmentsPerMonthUsageCache()
    {
        await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        await _planLimits.Received(1)
            .InvalidateUsageCacheAsync(QuotaType.AppointmentsPerMonth, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TimeOverlap_DoesNotInvalidateUsageCache()
    {
        CreateAppointmentRequest req = ValidRequest();
        _db.Appointments.Add(new Appointment
        {
            StudioId = _studioId,
            ArtistId = req.ArtistId,
            ClientId = Guid.NewGuid(),
            Date = req.Date.AddMinutes(30),
            EndDate = req.Date.AddMinutes(90),
            DurationMinutes = 60,
            Status = AppointmentStatus.Pending,
            DepositStatus = DepositStatus.Pending,
        });
        await _db.SaveChangesAsync();

        try { await CreateSut().Handle(new CreateAppointmentCommand(req), default); } catch { }

        await _planLimits.DidNotReceiveWithAnyArgs().InvalidateUsageCacheAsync(default, default);
    }

    [Fact]
    public async Task Handle_ValidRequest_SchedulesBothReminders()
    {
        await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        _jobs.Received(1).ScheduleAppointmentReminder(Arg.Any<Guid>(), "48h", Arg.Any<DateTimeOffset>());
        _jobs.Received(1).ScheduleAppointmentReminder(Arg.Any<Guid>(), "24h", Arg.Any<DateTimeOffset>());
    }

    [Fact]
    public async Task Handle_ValidRequest_NotifiesRealtimeWithAppointmentCreated()
    {
        await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        await _realtime.Received(1)
            .NotifyStudioAsync(_studioId, "AppointmentCreated", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_LockNotAcquired_ThrowsSlotAlreadyBookedException()
    {
        _locker.TryAcquireLockAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
               .Returns(false);

        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        await act.Should().ThrowAsync<SlotAlreadyBookedException>();
    }

    [Fact]
    public async Task Handle_TimeOverlap_ThrowsSlotAlreadyBookedException()
    {
        CreateAppointmentRequest req = ValidRequest();
        DateTime existingStart = req.Date.AddMinutes(30);
        DateTime existingEnd = req.Date.AddMinutes(90);

        _db.Appointments.Add(new Appointment
        {
            StudioId = _studioId,
            ArtistId = req.ArtistId,
            ClientId = Guid.NewGuid(),
            Date = existingStart,
            EndDate = existingEnd,
            DurationMinutes = 60,
            Status = AppointmentStatus.Pending,
            DepositStatus = DepositStatus.Pending
        });
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<SlotAlreadyBookedException>();
    }

    [Fact]
    public async Task Handle_CancelledOverlap_DoesNotThrow()
    {
        CreateAppointmentRequest req = ValidRequest();

        _db.Appointments.Add(new Appointment
        {
            StudioId = _studioId,
            ArtistId = req.ArtistId,
            ClientId = Guid.NewGuid(),
            Date = req.Date.AddMinutes(30),
            EndDate = req.Date.AddMinutes(90),
            DurationMinutes = 60,
            Status = AppointmentStatus.Cancelled,
            DepositStatus = DepositStatus.Pending
        });
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Handle_TimeOverlap_StillReleasesLock()
    {
        CreateAppointmentRequest req = ValidRequest();

        _db.Appointments.Add(new Appointment
        {
            StudioId = _studioId,
            ArtistId = req.ArtistId,
            ClientId = Guid.NewGuid(),
            Date = req.Date.AddMinutes(30),
            EndDate = req.Date.AddMinutes(90),
            DurationMinutes = 60,
            Status = AppointmentStatus.Pending,
            DepositStatus = DepositStatus.Pending
        });
        await _db.SaveChangesAsync();

        try { await CreateSut().Handle(new CreateAppointmentCommand(req), default); } catch { }

        await _locker.Received(1)
            .ReleaseLockAsync(Arg.Any<Guid>(), req.ArtistId!.Value, req.Date, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ClientRole_IgnoresRequestClientIdAndUsesJwtIdentity()
    {
        Guid jwtUserId = Guid.NewGuid();
        Guid spoofedId = Guid.NewGuid();
        _user.Role.Returns("client");
        _user.UserId.Returns(jwtUserId);

        // The JWT carries the IdentityUser id; the handler must resolve the Client record
        Client ownClient = new()
        {
            StudioId = _studioId,
            UserId = jwtUserId,
            FirstName = "Jwt",
            LastName = "Client",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        _db.Clients.Add(ownClient);
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { ClientId = spoofedId };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.ClientId.Should().Be(ownClient.Id);
        result.ClientId.Should().NotBe(spoofedId);
        result.ClientId.Should().NotBe(jwtUserId); // ClientId is the Client entity, not the user id
        _db.Appointments.Single().BookedByClient.Should().BeTrue(); // W6: a client's own booking
    }

    [Fact]
    public async Task Handle_StaffBooking_IsNotMarkedAsBookedByTheClient_W6()
    {
        await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        _db.Appointments.Single().BookedByClient.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_ClientRoleWithoutClientRecord_ThrowsNotFoundException()
    {
        _user.Role.Returns("client");
        _user.UserId.Returns(Guid.NewGuid());
        _user.EmailConfirmed.Returns(true);

        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_ArtistRole_AllowsProvidedClientId_OfTheStudio()
    {
        Guid artistUserId = Guid.NewGuid();
        _user.Role.Returns("artist");
        _user.UserId.Returns(artistUserId);

        CreateAppointmentRequest req = ValidRequest();
        _db.Artists.Single(a => a.Id == req.ArtistId).UserId = artistUserId;
        await _db.SaveChangesAsync();
        Guid targetClientId = req.ClientId;
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.ClientId.Should().Be(targetClientId);
    }

    [Fact]
    public async Task Handle_ArtistNotFound_ThrowsNotFoundException()
    {
        CreateAppointmentRequest req = new(Guid.NewGuid(), SeedClient(), DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null);

        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_PercentRuleWithArtistRate_ComputesDepositFromRateAndDuration()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "20%", AmountPercent = 20m, IsActive = true });
        await _db.SaveChangesAsync();

        // 90 min at €100/h = €150 estimated -> 20% = €30
        CreateAppointmentRequest req = ValidRequest(artistHourlyRate: 100m);
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(30m);
    }

    [Fact]
    public async Task Handle_PercentRuleWithoutArtistRate_DepositAmountIsZero()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "20%", AmountPercent = 20m, IsActive = true });
        await _db.SaveChangesAsync();

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        result.DepositAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_MultipleActiveRules_LatestUpdatedRuleWins()
    {
        // Legacy data can violate the single-active invariant — selection must be deterministic
        _db.DepositRules.Add(new DepositRule
        {
            StudioId = _studioId,
            Name = "Old",
            AmountFixed = 10m,
            IsActive = true,
            UpdatedAt = DateTime.UtcNow.AddDays(-10),
        });
        _db.DepositRules.Add(new DepositRule
        {
            StudioId = _studioId,
            Name = "Newest",
            AmountFixed = 75m,
            IsActive = true,
            UpdatedAt = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync();

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        result.DepositAmount.Should().Be(75m);
    }

    [Fact]
    public async Task Handle_ValidFixedPromoCode_ReducesDepositAndMarksApplied()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        _db.PromoCodes.Add(new PromoCode { StudioId = _studioId, Code = "SAVE20", AmountFixed = 20m, IsActive = true });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { PromoCode = "save20" };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(55m);
        result.PromoCodeApplied.Should().BeTrue();
        _db.PromoCodes.Single(p => p.Code == "SAVE20").RedemptionCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_ValidPercentPromoCode_ReducesDepositByPercent()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 100m, IsActive = true });
        _db.PromoCodes.Add(new PromoCode { StudioId = _studioId, Code = "TEN", AmountPercent = 10m, IsActive = true });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { PromoCode = "TEN" };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(90m);
        result.PromoCodeApplied.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_PromoDiscountExceedsDeposit_FloorsAtZero()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 10m, IsActive = true });
        _db.PromoCodes.Add(new PromoCode { StudioId = _studioId, Code = "BIG", AmountFixed = 50m, IsActive = true });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { PromoCode = "BIG" };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_ExpiredPromoCode_IgnoredWithoutBlockingBooking()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        _db.PromoCodes.Add(new PromoCode
        {
            StudioId = _studioId,
            Code = "EXPIRED",
            AmountFixed = 20m,
            IsActive = true,
            ExpiresAt = DateTime.UtcNow.AddDays(-1),
        });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { PromoCode = "EXPIRED" };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(75m);
        result.PromoCodeApplied.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_ExhaustedPromoCode_IgnoredWithoutBlockingBooking()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        _db.PromoCodes.Add(new PromoCode
        {
            StudioId = _studioId,
            Code = "MAXED",
            AmountFixed = 20m,
            IsActive = true,
            MaxRedemptions = 1,
            RedemptionCount = 1,
        });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { PromoCode = "MAXED" };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(75m);
        result.PromoCodeApplied.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_WrongStudioPromoCode_IgnoredWithoutBlockingBooking()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        _db.PromoCodes.Add(new PromoCode { StudioId = Guid.NewGuid(), Code = "OTHER", AmountFixed = 20m, IsActive = true });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { PromoCode = "OTHER" };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(75m);
        result.PromoCodeApplied.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_UnrecognizedPromoCode_IgnoredWithoutBlockingBooking()
    {
        CreateAppointmentRequest req = ValidRequest() with { PromoCode = "NOPE" };

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.PromoCodeApplied.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_NoPromoCode_DoesNotMarkApplied()
    {
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        result.PromoCodeApplied.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_WithImages_PersistsAttachments_AndSendsNoneInTheResponse()
    {
        CreateAppointmentRequest req = ValidRequest() with
        {
            Images =
            [
                new AppointmentImageRequest("https://cdn.example.com/1.png", "Reference"),
                new AppointmentImageRequest("https://cdn.example.com/2.png", "Reference"),
                new AppointmentImageRequest("https://cdn.example.com/area.png", "AreaPhoto"),
            ]
        };

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        // RUN10: this response is also the realtime event the whole studio receives, so it carries no photos. The
        // pages refetch the appointment, and that read signs them.
        result.ImageUrls.Should().BeNull();
        result.Attachments.Should().BeNull();
        _db.AppointmentAttachments.Should().HaveCount(3);
        _db.AppointmentAttachments.Should().OnlyContain(a => a.AppointmentId == result.Id && a.StudioId == _studioId);
    }

    [Fact]
    public async Task Handle_WithoutImages_PersistsNone()
    {
        await CreateSut().Handle(new CreateAppointmentCommand(ValidRequest()), default);

        _db.AppointmentAttachments.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_StudioChoiceBooking_ArtistAvailable_PersistsNullArtistId()
    {
        SeedArtist();
        CreateAppointmentRequest req = new(null, SeedClient(), DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null);

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.ArtistId.Should().BeNull();
        _db.Appointments.Should().ContainSingle(a => a.Id == result.Id && a.ArtistId == null);
    }

    [Fact]
    public async Task Handle_StudioChoiceBooking_PercentRule_DepositAmountIsZero()
    {
        SeedArtist(hourlyRate: 100m);
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "20%", AmountPercent = 20m, IsActive = true });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = new(null, SeedClient(), DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null);
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        // No specific artist rate to compute from at booking time — deferred to assignment.
        result.DepositAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_StudioChoiceBooking_NoActiveArtist_ThrowsBusinessRuleViolationException()
    {
        // No artist seeded at all — nothing can ever be available.
        CreateAppointmentRequest req = new(null, SeedClient(), DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null);

        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_StudioChoiceBooking_DoesNotAcquireSlotLock()
    {
        SeedArtist();
        CreateAppointmentRequest req = new(null, SeedClient(), DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null);

        await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await _locker.DidNotReceiveWithAnyArgs()
            .TryAcquireLockAsync(default, default, default, default);
    }

    private Guid SeedArtist(decimal? hourlyRate = null)
    {
        Artist artist = new()
        {
            StudioId = _studioId,
            FirstName = "Seed",
            LastName = "Artist",
            Email = $"{Guid.NewGuid()}@artist.test",
            HourlyRate = hourlyRate,
        };
        _db.Artists.Add(artist);
        _db.SaveChanges();

        // Seed open schedule for all days so availability checks pass
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            _db.ArtistSchedules.Add(new ArtistSchedule
            {
                ArtistId = artist.Id,
                StudioId = _studioId,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsAvailable = true,
            });

            // Studio-wide hours gate (added alongside ArtistSchedule, 2026-09-09) — same
            // wide-open-every-day seeding so it never spuriously narrows availability here.
            _db.StudioHours.Add(new StudioHours
            {
                StudioId = _studioId,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsOpen = true,
            });
        }
        _db.SaveChanges();

        return artist.Id;
    }

    private Guid SeedClient()
    {
        Client client = new() { StudioId = _studioId, FirstName = "Seed", LastName = "Client", Email = $"{Guid.NewGuid()}@client.test" };
        _db.Clients.Add(client);
        _db.SaveChanges();
        return client.Id;
    }

    private CreateAppointmentRequest ValidRequest(decimal? artistHourlyRate = null) =>
        new(SeedArtist(artistHourlyRate), SeedClient(), DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null);

    // ── Client-to-Client Referral (P1 #4) ──────────────────────────────────────────

    private async Task SeedFixedDeposit(decimal amount = 100m) =>
        await Task.Run(() =>
        {
            _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Fixed", AmountFixed = amount, IsActive = true });
            _db.SaveChanges();
        });

    private ClientReferralCode SeedReferralCode(Guid referrerClientId, decimal rewardPercent = 10m, string code = "REFCODE1")
    {
        ClientReferralCode referralCode = new()
        {
            StudioId = _studioId,
            ReferrerClientId = referrerClientId,
            Code = code,
            RewardPercent = rewardPercent,
        };
        _db.ClientReferralCodes.Add(referralCode);
        _db.SaveChanges();
        return referralCode;
    }

    [Fact]
    public async Task Handle_ReferralCode_AppliesPercentDiscountToDeposit()
    {
        await SeedFixedDeposit(100m);
        Guid referrerId = Guid.NewGuid();
        ClientReferralCode code = SeedReferralCode(referrerId, rewardPercent: 10m);

        CreateAppointmentRequest req = ValidRequest() with { ReferralCode = code.Code };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(90m);
    }

    [Fact]
    public async Task Handle_SelfReferral_ThrowsBusinessRuleViolationException()
    {
        await SeedFixedDeposit(100m);
        Guid clientId = SeedClient();
        ClientReferralCode code = SeedReferralCode(clientId, rewardPercent: 10m);

        CreateAppointmentRequest req = ValidRequest() with { ClientId = clientId, ReferralCode = code.Code };
        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_InvalidReferralCode_ThrowsBusinessRuleViolationException()
    {
        await SeedFixedDeposit(100m);

        CreateAppointmentRequest req = ValidRequest() with { ReferralCode = "NOSUCHCODE" };
        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ReferralCodeAlreadyRedeemedByClient_ThrowsBusinessRuleViolationException()
    {
        await SeedFixedDeposit(100m);
        Guid referrerId = Guid.NewGuid();
        Guid refereeId = SeedClient();
        ClientReferralCode code = SeedReferralCode(referrerId, rewardPercent: 10m);
        _db.ClientReferralRedemptions.Add(new ClientReferralRedemption
        {
            StudioId = _studioId,
            ClientReferralCodeId = code.Id,
            RedeemedByClientId = refereeId,
            AppointmentId = Guid.NewGuid(),
        });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { ClientId = refereeId, ReferralCode = code.Code };
        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ReferralCode_CreatesRedemptionAndReferrerRewardWithMatchingPercent()
    {
        await SeedFixedDeposit(100m);
        Guid referrerId = Guid.NewGuid();
        Guid refereeId = SeedClient();
        ClientReferralCode code = SeedReferralCode(referrerId, rewardPercent: 15m);

        CreateAppointmentRequest req = ValidRequest() with { ClientId = refereeId, ReferralCode = code.Code };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        _db.ClientReferralRedemptions.Should().ContainSingle(r =>
            r.ClientReferralCodeId == code.Id && r.RedeemedByClientId == refereeId && r.AppointmentId == result.Id);
        _db.ClientReferralCodes.Single(c => c.Id == code.Id).RedemptionCount.Should().Be(1);
        _db.ClientReferralRewards.Should().ContainSingle(r =>
            r.ClientId == referrerId && r.RewardPercent == 15m && !r.IsRedeemed);
    }

    [Fact]
    public async Task Handle_ReferralReward_AppliesDiscountAndMarksRedeemed()
    {
        await SeedFixedDeposit(100m);
        Guid clientId = SeedClient();
        ClientReferralReward reward = new()
        {
            StudioId = _studioId,
            ClientId = clientId,
            SourceRedemptionId = Guid.NewGuid(),
            RewardPercent = 10m,
        };
        _db.ClientReferralRewards.Add(reward);
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { ClientId = clientId, ReferralRewardId = reward.Id };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(90m);
        ClientReferralReward updated = _db.ClientReferralRewards.Single(r => r.Id == reward.Id);
        updated.IsRedeemed.Should().BeTrue();
        updated.RedeemedOnAppointmentId.Should().Be(result.Id);
    }

    [Fact]
    public async Task Handle_ReferralRewardNotOwnedByClient_ThrowsBusinessRuleViolationException()
    {
        await SeedFixedDeposit(100m);
        ClientReferralReward reward = new()
        {
            StudioId = _studioId,
            ClientId = Guid.NewGuid(),
            SourceRedemptionId = Guid.NewGuid(),
            RewardPercent = 10m,
        };
        _db.ClientReferralRewards.Add(reward);
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { ClientId = SeedClient(), ReferralRewardId = reward.Id };
        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_AlreadyRedeemedReferralReward_ThrowsBusinessRuleViolationException()
    {
        await SeedFixedDeposit(100m);
        Guid clientId = SeedClient();
        ClientReferralReward reward = new()
        {
            StudioId = _studioId,
            ClientId = clientId,
            SourceRedemptionId = Guid.NewGuid(),
            RewardPercent = 10m,
            IsRedeemed = true,
        };
        _db.ClientReferralRewards.Add(reward);
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { ClientId = clientId, ReferralRewardId = reward.Id };
        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ReferralCodeAndRewardStack_AppliesBothSequentiallyFlooredAtZero()
    {
        await SeedFixedDeposit(100m);
        Guid referrerId = Guid.NewGuid();
        Guid refereeId = SeedClient();
        ClientReferralCode code = SeedReferralCode(referrerId, rewardPercent: 60m);
        ClientReferralReward reward = new()
        {
            StudioId = _studioId,
            ClientId = refereeId,
            SourceRedemptionId = Guid.NewGuid(),
            RewardPercent = 60m,
        };
        _db.ClientReferralRewards.Add(reward);
        await _db.SaveChangesAsync();

        // 100 -> 60% off (code) = 40 -> 60% off (reward, of the remaining 40) = 16 — never negative.
        CreateAppointmentRequest req = ValidRequest() with
        {
            ClientId = refereeId,
            ReferralCode = code.Code,
            ReferralRewardId = reward.Id,
        };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(16m);
        result.DepositAmount.Should().BeGreaterThanOrEqualTo(0m);
    }

    // ── Service Catalog ─────────────────────────────────────────────────────────

    private Service SeedService(int durationMinutes = 45, decimal? depositAmount = null, bool isActive = true, Guid? studioId = null)
    {
        Service service = new()
        {
            StudioId = studioId ?? _studioId,
            Name = "Touch-Up",
            DurationMinutes = durationMinutes,
            DepositAmount = depositAmount,
            IsActive = isActive,
        };
        _db.Services.Add(service);
        _db.SaveChanges();
        return service;
    }

    [Fact]
    public async Task Handle_WithService_OverridesRequestDurationFromService()
    {
        Service service = SeedService(durationMinutes: 20);
        // Request says 90 minutes — the service's own 20 minutes must win, never the request's.
        CreateAppointmentRequest req = ValidRequest() with { DurationMinutes = 90, ServiceId = service.Id };

        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DurationMinutes.Should().Be(20);
        _db.Appointments.Single(a => a.Id == result.Id).EndDate
            .Should().Be(req.Date.AddMinutes(20));
    }

    [Fact]
    public async Task Handle_WithServiceHavingDepositAmount_UsesServiceDepositIgnoringActiveDepositRule()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        Service service = SeedService(depositAmount: 25m);
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { ServiceId = service.Id };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(25m);
    }

    [Fact]
    public async Task Handle_WithServiceWithoutDepositAmount_FallsBackToActiveDepositRule()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        Service service = SeedService(depositAmount: null);
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { ServiceId = service.Id };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(75m);
    }

    [Fact]
    public async Task Handle_PackagePurchaseWithServiceDeposit_DepositStaysZero()
    {
        Service service = SeedService(depositAmount: 40m);
        Package package = new() { StudioId = _studioId, Name = "5-Pack", SessionCount = 5, Price = 500m, IsActive = true };
        _db.Packages.Add(package);
        PackagePurchase purchase = new()
        {
            StudioId = _studioId,
            PackageId = package.Id,
            ClientId = SeedClient(),
            SessionsRemaining = 1,
            ProviderReferenceId = "pi_test",
            Provider = "pok",
            ConfirmedAt = DateTime.UtcNow,
        };
        _db.PackagePurchases.Add(purchase);
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with
        {
            ClientId = purchase.ClientId,
            ServiceId = service.Id,
            PackagePurchaseId = purchase.Id,
        };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DepositAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_InactiveService_ThrowsNotFoundException()
    {
        Service service = SeedService(isActive: false);

        CreateAppointmentRequest req = ValidRequest() with { ServiceId = service.Id };
        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_ServiceFromDifferentStudio_ThrowsNotFoundException()
    {
        Service otherStudioService = SeedService(studioId: Guid.NewGuid());

        CreateAppointmentRequest req = ValidRequest() with { ServiceId = otherStudioService.Id };
        Func<Task> act = () => CreateSut().Handle(new CreateAppointmentCommand(req), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_NoServiceId_LeavesDurationAndDepositUntouchedByServiceLogic()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 75m, IsActive = true });
        await _db.SaveChangesAsync();

        CreateAppointmentRequest req = ValidRequest() with { DurationMinutes = 90, ServiceId = null };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.DurationMinutes.Should().Be(90);
        result.DepositAmount.Should().Be(75m);
        result.ServiceId.Should().BeNull();
        result.ServiceName.Should().BeNull();
    }

    [Fact]
    public async Task Handle_WithService_ResponseIncludesServiceIdAndName()
    {
        Service service = SeedService();

        CreateAppointmentRequest req = ValidRequest() with { ServiceId = service.Id };
        AppointmentResponse result = await CreateSut().Handle(new CreateAppointmentCommand(req), default);

        result.ServiceId.Should().Be(service.Id);
        result.ServiceName.Should().Be("Touch-Up");
    }
}
