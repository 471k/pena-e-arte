using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Payments.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

public class CancelAppointmentHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly IPaymentProvider _stripe = Substitute.For<IPaymentProvider>();
    private readonly Guid _studioId = Guid.NewGuid();

    public CancelAppointmentHandlerTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _currentUser.Role.Returns("artist");
    }

    private CancelAppointmentHandler CreateSut() =>
        new(_db, _tenant, _currentUser, _realtime, _sender, _jobs, _stripe,
            NullLogger<CancelAppointmentHandler>.Instance, TimeProvider.System);

    [Fact]
    public async Task Handle_PendingAppointment_SetsStatusToCancelled()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Cancelled);
    }

    [Fact]
    public async Task Handle_ValidCancel_NotifiesRealtime()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _realtime.Received(1)
            .NotifyStudioAsync(_studioId, "AppointmentCancelled", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_AppointmentNotFound_ThrowsNotFoundException()
    {
        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(Guid.NewGuid()), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_CompletedAppointment_ThrowsBusinessRuleViolationException()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Completed);

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*cannot be cancelled*");
    }

    [Fact]
    public async Task Handle_CompletedAppointment_DoesNotChangeStatus()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Completed);

        try { await CreateSut().Handle(new CancelAppointmentCommand(id), default); } catch { }

        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Completed);
    }

    [Fact]
    public async Task Handle_AlreadyCancelledAppointment_IsNoOp()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Cancelled);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _sender.DidNotReceive()
            .Send(Arg.Any<SendAppointmentCancellationCommand>(), Arg.Any<CancellationToken>());
        await _realtime.DidNotReceive()
            .NotifyStudioAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    // ── Declining a booking request (28 Oct 2026) ──────────────────────────────

    [Fact]
    public async Task Handle_StaffDeclinesARequest_CancelsItWithTheDeclinedReason()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);

        await CreateSut().Handle(new CancelAppointmentCommand(id, CancellationReason.StudioDeclined), default);

        Appointment appointment = _db.Appointments.Single(a => a.Id == id);
        appointment.Status.Should().Be(AppointmentStatus.Cancelled);
        appointment.CancellationReason.Should().Be(CancellationReason.StudioDeclined);
        await _sender.Received(1).Send(
            Arg.Is<SendAppointmentCancellationCommand>(c => c.AppointmentId == id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_StaffDeclinesAConfirmedAppointment_Throws()
    {
        // A booking the studio already accepted is cancelled, not declined.
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed);

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id, CancellationReason.StudioDeclined), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Confirmed);
    }

    [Fact]
    public async Task Handle_ValidCancel_DispatchesCancellationEmail()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _sender.Received(1)
            .Send(Arg.Is<SendAppointmentCancellationCommand>(c => c.AppointmentId == id),
                Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CompletedAppointment_DoesNotDispatchCancellationEmail()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Completed);

        try { await CreateSut().Handle(new CancelAppointmentCommand(id), default); } catch { }

        await _sender.DidNotReceive()
            .Send(Arg.Any<SendAppointmentCancellationCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_PaidCardPayment_RefundsViaStripe()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed);
        await SeedPayment(id, PaymentStatus.Paid, ClientPaymentMethod.Card, "pi_123");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).RefundAsync(_studioId, "pi_123", 50m, "EUR", Arg.Any<CancellationToken>());
        _db.Payments.Single(p => p.AppointmentId == id).Status.Should().Be(PaymentStatus.Refunded);
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
    }

    [Fact]
    public async Task Handle_HeldCardPayment_StudioCancel_ReleasesHoldInsteadOfRefund()
    {
        // A held deposit (Captured = authorised, never captured) has nothing to refund: the hold
        // is released instead (Finding 4 of the POK release gate).
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed);
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_456");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).CancelAsync(_studioId, "pi_456", Arg.Any<CancellationToken>());
        await _stripe.DidNotReceive().RefundAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<decimal>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Payment payment = _db.Payments.Single(p => p.AppointmentId == id);
        payment.Status.Should().Be(PaymentStatus.Refunded);
        payment.RefundedAmount.Should().Be(payment.Amount);
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
    }

    [Theory]
    [InlineData(PaymentProviderStatus.Canceled)]
    [InlineData(null)]
    public async Task Handle_HeldCardPayment_StudioCancel_ReleaseRefusedButHoldGone_StillCancels(
        PaymentProviderStatus? providerStatus)
    {
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed);
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_gone");
        _stripe.CancelAsync(_studioId, "pi_gone", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceUnavailableException("POK request failed (400)."));
        _stripe.GetStatusAsync(_studioId, "pi_gone", Arg.Any<CancellationToken>()).Returns(providerStatus);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Cancelled);
        Payment payment = _db.Payments.Single(p => p.AppointmentId == id);
        payment.Status.Should().Be(PaymentStatus.Refunded);
        payment.RefundedAmount.Should().Be(payment.Amount);
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
    }

    [Theory]
    [InlineData(PaymentProviderStatus.Captured)]
    [InlineData(PaymentProviderStatus.Authorized)]
    public async Task Handle_HeldCardPayment_StudioCancel_ReleaseRefusedHoldStillThere_Throws(
        PaymentProviderStatus providerStatus)
    {
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed);
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_still_there");
        _stripe.CancelAsync(_studioId, "pi_still_there", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceUnavailableException("POK request failed (400)."));
        _stripe.GetStatusAsync(_studioId, "pi_still_there", Arg.Any<CancellationToken>())
            .Returns(providerStatus);

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        _db.Appointments.AsNoTracking().Single(a => a.Id == id).Status.Should().NotBe(AppointmentStatus.Cancelled);
    }

    [Fact]
    public async Task Handle_PendingCardIntent_DoesNotCallStripeOrMarkRefunded()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);
        await SeedPayment(id, PaymentStatus.Pending, ClientPaymentMethod.Card, "pi_789");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.DidNotReceive().RefundAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<decimal>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Pending);
    }

    [Fact]
    public async Task Handle_CashPendingPayment_MarksRefundedWithoutStripeCall()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);
        await SeedPayment(id, PaymentStatus.CashPending, ClientPaymentMethod.Cash, null);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.DidNotReceive().RefundAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<decimal>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _db.Payments.Single(p => p.AppointmentId == id).Status.Should().Be(PaymentStatus.Refunded);
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
    }

    [Fact]
    public async Task Handle_ValidCancel_CancelsReminderJobsAfterSave()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending, DateTime.UtcNow.AddDays(1), "job-48", "job-24");
        _jobs.When(j => j.CancelAppointmentJobs("job-48", "job-24")).Do(_ =>
            _db.Appointments.AsNoTracking().Single(a => a.Id == id).Status
                .Should().Be(AppointmentStatus.Cancelled));   // already saved when the jobs are cancelled

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        _jobs.Received(1).CancelAppointmentJobs("job-48", "job-24");
    }

    // ── Client self-cancel ───────────────────────────────────────────────────

    private Guid SeedClientAsCurrentUser()
    {
        Guid userId = Guid.NewGuid();
        Client client = new() { StudioId = _studioId, UserId = userId, FirstName = "A", LastName = "B", Email = "a@b.com" };
        _db.Clients.Add(client);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        _currentUser.Role.Returns("client");
        _currentUser.UserId.Returns(userId);
        return client.Id;
    }

    private async Task<Guid> SeedAppointmentForClient(
        AppointmentStatus status, Guid clientId, DateTime date, decimal depositAmount = 50m)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = Guid.NewGuid(),
            ClientId = clientId,
            Date = date,
            EndDate = date.AddHours(2),
            DurationMinutes = 120,
            Status = status,
            DepositStatus = DepositStatus.Pending,
            DepositAmount = depositAmount
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }

    [Fact]
    public async Task Handle_ClientCancelsOwnAppointment_Succeeds()
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Pending, clientId, DateTime.UtcNow.AddDays(5));

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Cancelled);
        _db.Appointments.Single(a => a.Id == id).CancellationReason.Should().Be(CancellationReason.ClientCancelled);
    }

    // 25 Dec 2026: an appointment from September still offered "Cancel appointment", and cancelling it kept the deposit.
    [Theory]
    [InlineData(AppointmentStatus.Pending, 0)]
    [InlineData(AppointmentStatus.Confirmed, 0)]
    [InlineData(AppointmentStatus.Confirmed, 90)]
    public async Task Handle_ClientCancelsAnAppointmentThatHasStarted_IsRefused_AndNothingChanges(
        AppointmentStatus status, int daysAgo)
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(status, clientId, DateTime.UtcNow.AddDays(-daysAgo).AddSeconds(-1));
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = id,
            ClientId = clientId,
            Amount = 50m,
            Currency = "EUR",
            Status = PaymentStatus.Paid,
            Method = ClientPaymentMethod.Card,
            ProviderReferenceId = "order_1",
            PaidAt = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("This appointment has already started. Contact the studio.");
        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(status);
        _db.Payments.Single(p => p.AppointmentId == id).Status.Should().Be(PaymentStatus.Paid);
        _stripe.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData("artist")]
    [InlineData("owner")]
    public async Task Handle_StaffCancelAnAppointmentThatHasStarted_AsBefore(string role)
    {
        _currentUser.Role.Returns(role);
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, Guid.NewGuid(), DateTime.UtcNow.AddDays(-1));

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Cancelled);
    }

    [Fact]
    public async Task Handle_ClientCancelsAnotherClientsAppointment_ThrowsNotFoundException()
    {
        SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Pending, Guid.NewGuid(), DateTime.UtcNow.AddDays(5));

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await act.Should().ThrowAsync<NotFoundException>();
        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Pending);
    }

    [Fact]
    public async Task Handle_ClientCancelsCompletedAppointment_ThrowsBusinessRuleViolationException()
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Completed, clientId, DateTime.UtcNow.AddDays(-1));

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ClientCancelsNoShowAppointment_ThrowsBusinessRuleViolationException()
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.NoShow, clientId, DateTime.UtcNow.AddDays(-1));

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ClientCancelsOutsideNoticeWindow_RefundsFully()
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddDays(5));
        await SeedPayment(id, PaymentStatus.Paid, ClientPaymentMethod.Card, "pi_client_1");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).RefundAsync(_studioId, "pi_client_1", 50m, "EUR", Arg.Any<CancellationToken>());
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);

        // The client is told about the money: in the cancellation email and with the
        // "Refund processed" email + SMS an owner refund sends (C-11, 28 Oct 2026).
        Guid paymentId = _db.Payments.Single(p => p.AppointmentId == id).Id;
        await _sender.Received(1).Send(
            Arg.Is<SendAppointmentCancellationCommand>(c => c.AppointmentId == id && c.RefundedAmount == 50m && !c.DepositForfeited),
            Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(
            Arg.Is<SendPaymentRefundedNotificationCommand>(c => c.PaymentId == paymentId && c.RefundAmount == 50m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ClientCancelsInsideNoticeWindow_ForfeitsDepositByDefault()
    {
        Guid clientId = SeedClientAsCurrentUser();
        // Only 2 hours' notice — inside the 24h platform default window, no DepositRule configured.
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));
        await SeedPayment(id, PaymentStatus.Paid, ClientPaymentMethod.Card, "pi_client_2");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.DidNotReceive().RefundAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<decimal>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Forfeited);
        _db.Payments.Single(p => p.AppointmentId == id).Status.Should().Be(PaymentStatus.Paid);

        await _sender.Received(1).Send(
            Arg.Is<SendAppointmentCancellationCommand>(c => c.AppointmentId == id && c.RefundedAmount == null && c.DepositForfeited),
            Arg.Any<CancellationToken>());
        await _sender.DidNotReceive().Send(
            Arg.Any<SendPaymentRefundedNotificationCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ClientCancelsCashPendingDepositInsideNoticeWindow_NeverForfeits()
    {
        // CashPending means nothing has actually been collected yet (the client only
        // declared intent to pay cash) — so even a studio configured for 0% late-cancel
        // refund has nothing to forfeit here. This is intentional, not a policy bypass:
        // it mirrors how an unauthorized/never-captured card payment is also a no-op.
        Guid clientId = SeedClientAsCurrentUser();
        _db.DepositRules.Add(new DepositRule
        {
            StudioId = _studioId,
            Name = "Strict",
            AmountFixed = 50m,
            IsActive = true,
            CancellationWindowHours = 24,
            RefundPercentOnLateCancel = 0,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));
        await SeedPayment(id, PaymentStatus.CashPending, ClientPaymentMethod.Cash, null);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
        _db.Payments.Single(p => p.AppointmentId == id).Status.Should().Be(PaymentStatus.Refunded);
    }

    [Fact]
    public async Task Handle_ClientCancelsInsideNoticeWindow_PartialRefundPerDepositRule()
    {
        Guid clientId = SeedClientAsCurrentUser();
        _db.DepositRules.Add(new DepositRule
        {
            StudioId = _studioId,
            Name = "Lenient",
            AmountFixed = 50m,
            IsActive = true,
            CancellationWindowHours = 24,
            RefundPercentOnLateCancel = 50,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));
        await SeedPayment(id, PaymentStatus.Paid, ClientPaymentMethod.Card, "pi_client_3");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).RefundAsync(_studioId, "pi_client_3", 25m, "EUR", Arg.Any<CancellationToken>());
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
        // Regression: revenue reporting distinguishes a partial refund from a full one via
        // RefundedAmount — 50% of a 50 deposit retains 25 for the studio, not 0.
        _db.Payments.Single(p => p.AppointmentId == id).RefundedAmount.Should().Be(25m);

        await _sender.Received(1).Send(
            Arg.Is<SendAppointmentCancellationCommand>(c => c.AppointmentId == id && c.RefundedAmount == 25m),
            Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(
            Arg.Is<SendPaymentRefundedNotificationCommand>(c => c.RefundAmount == 25m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ClientCancelsOutsideNoticeWindow_SetsRefundedAmountToFullPaymentAmount()
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddDays(5), depositAmount: 80m);
        await SeedPayment(id, PaymentStatus.Paid, ClientPaymentMethod.Card, "pi_client_full", amount: 80m);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        _db.Payments.Single(p => p.AppointmentId == id).RefundedAmount.Should().Be(80m);
    }

    [Fact]
    public async Task Handle_StaffCancelsInsideNoticeWindow_StillRefundsFully()
    {
        // Regression: staff-initiated cancel must be completely unaffected by the client
        // notice-window/refund-percent branch, even for an appointment that's imminent.
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed, DateTime.UtcNow.AddHours(1));
        await SeedPayment(id, PaymentStatus.Paid, ClientPaymentMethod.Card, "pi_staff_1");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).RefundAsync(_studioId, "pi_staff_1", 50m, "EUR", Arg.Any<CancellationToken>());
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
        _db.Payments.Single(p => p.AppointmentId == id).RefundedAmount.Should().Be(50m);
    }

    // ── Client self-cancel of a HELD deposit (B3) ────────────────────────────

    public static TheoryData<Exception> CaptureFailures => new()
    {
        new ServiceUnavailableException("POK request failed (409)."),
        new NotFoundException("PokOrder", "order-x"),
        new PaymentProviderNotConnectedException("Reconnect POK."),
        new HttpRequestException(),
        new TaskCanceledException(), // a client timeout; the test's own token is never cancelled
    };

    [Fact]
    public async Task Handle_HeldCardPayment_ClientLateCancelZeroPercent_CapturesFullDeposit()
    {
        Guid clientId = SeedClientAsCurrentUser();
        // 2 hours' notice, no DepositRule: the platform default is 0% refund inside 24 h.
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_held_forfeit");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).CaptureAsync(_studioId, "pi_held_forfeit", Arg.Any<CancellationToken>());
        Payment payment = _db.Payments.Single(p => p.AppointmentId == id);
        payment.Status.Should().Be(PaymentStatus.Paid);
        payment.PaidAt.Should().NotBeNull();
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Forfeited);
    }

    [Theory]
    [MemberData(nameof(CaptureFailures))]
    public async Task Handle_HeldCardPayment_ClientLateCancelZeroPercent_CaptureFails_StillCancels(Exception failure)
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_forfeit_fails");
        _stripe.CaptureAsync(_studioId, "pi_forfeit_fails", Arg.Any<CancellationToken>()).ThrowsAsync(failure);

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await act.Should().NotThrowAsync();
        _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Cancelled);
        _db.Payments.Single(p => p.AppointmentId == id).Status.Should().Be(PaymentStatus.Captured);
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Forfeited);
    }

    [Fact]
    public async Task Handle_HeldCardPayment_ClientLateCancelFiftyPercent_CapturesHalf()
    {
        Guid clientId = SeedClientAsCurrentUser();
        await SeedLateCancelRule(50);
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_held_half");

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).CaptureAsync(_studioId, "pi_held_half", 25m, "EUR", Arg.Any<CancellationToken>());
        await _stripe.DidNotReceive().RefundAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<decimal>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Payment payment = _db.Payments.Single(p => p.AppointmentId == id);
        payment.Status.Should().Be(PaymentStatus.Refunded);
        payment.RefundedAmount.Should().Be(25m);
        payment.PaidAt.Should().NotBeNull();
        _db.Appointments.Single(a => a.Id == id).DepositStatus.Should().Be(DepositStatus.Refunded);
    }

    [Fact]
    public async Task Handle_HeldCardPayment_ClientLateCancelFiftyPercent_CaptureFails_Throws()
    {
        Guid clientId = SeedClientAsCurrentUser();
        await SeedLateCancelRule(50);
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_half_fails");
        _stripe.CaptureAsync(_studioId, "pi_half_fails", 25m, "EUR", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceUnavailableException("POK request failed (409)."));

        Func<Task> act = () => CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        // The tracked entity was mutated in memory, but nothing reached the store.
        _db.Appointments.AsNoTracking().Single(a => a.Id == id).Status.Should().NotBe(AppointmentStatus.Cancelled);
        _jobs.DidNotReceiveWithAnyArgs().CancelAppointmentJobs(default, default);
    }

    [Fact]
    public async Task Handle_HeldCardPayment_PartialSplitRoundsLikeThePaidBranch()
    {
        // 50% of 10.25 EUR = 5.125: the refund share is rounded first (AwayFromZero -> 5.13), so
        // the studio keeps 5.12. Catches a missing or misplaced rounding step.
        Guid clientId = SeedClientAsCurrentUser();
        await SeedLateCancelRule(50);
        Guid id = await SeedAppointmentForClient(
            AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2), depositAmount: 10.25m);
        await SeedPayment(id, PaymentStatus.Captured, ClientPaymentMethod.Card, "pi_held_round", amount: 10.25m);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).CaptureAsync(_studioId, "pi_held_round", 5.12m, "EUR", Arg.Any<CancellationToken>());
        _db.Payments.Single(p => p.AppointmentId == id).RefundedAmount.Should().Be(5.13m);
    }

    [Fact]
    public async Task Handle_ChargedDeposit_PartialRefundIsAShareOfWhatWasCharged_NotOfTheAppointmentDeposit()
    {
        // 3 Nov 2026 (Phi): the base is payment.Amount (50 charged), not appointment.DepositAmount
        // (40 here) — 50% refunds 25. Before, it refunded 20 of the 50 the client actually paid.
        Guid clientId = SeedClientAsCurrentUser();
        await SeedLateCancelRule(50);
        Guid id = await SeedAppointmentForClient(
            AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2), depositAmount: 40m);
        await SeedPayment(id, PaymentStatus.Paid, ClientPaymentMethod.Card, "pi_base", amount: 50m);

        await CreateSut().Handle(new CancelAppointmentCommand(id), default);

        await _stripe.Received(1).RefundAsync(_studioId, "pi_base", 25m, "EUR", Arg.Any<CancellationToken>());
        _db.Payments.Single(p => p.AppointmentId == id).RefundedAmount.Should().Be(25m);
    }

    private async Task SeedLateCancelRule(int refundPercent)
    {
        _db.DepositRules.Add(new DepositRule
        {
            StudioId = _studioId,
            Name = "Late cancel",
            AmountFixed = 50m,
            IsActive = true,
            CancellationWindowHours = 24,
            RefundPercentOnLateCancel = refundPercent,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task<Guid> SeedAppointment(AppointmentStatus status) =>
        await SeedAppointment(status, DateTime.UtcNow.AddDays(1));

    private async Task<Guid> SeedAppointment(
        AppointmentStatus status, DateTime date, string? reminderJobId48h = null, string? reminderJobId24h = null)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            Date = date,
            EndDate = date.AddHours(2),
            DurationMinutes = 120,
            Status = status,
            DepositStatus = DepositStatus.Pending,
            ReminderJobId48h = reminderJobId48h,
            ReminderJobId24h = reminderJobId24h,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }

    private async Task SeedPayment(
        Guid appointmentId, PaymentStatus status, ClientPaymentMethod method, string? stripeIntentId,
        decimal amount = 50m, string currency = "EUR")
    {
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = appointmentId,
            ClientId = Guid.NewGuid(),
            Amount = amount,
            Currency = currency,
            Status = status,
            Method = method,
            ProviderReferenceId = stripeIntentId,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }
}
