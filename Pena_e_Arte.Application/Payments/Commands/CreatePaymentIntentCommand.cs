using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Payments.Commands;

public record CreatePaymentIntentCommand(CreatePaymentIntentRequest Request) : IRequest<PaymentIntentResponse>;

public class CreatePaymentIntentHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IPaymentProvider paymentProvider,
    IRealtimeNotifier realtime,
    IReferenceAmountSnapshotter referenceAmounts,
    TimeProvider time)
    : IRequestHandler<CreatePaymentIntentCommand, PaymentIntentResponse>
{
    public async Task<PaymentIntentResponse> Handle(CreatePaymentIntentCommand command, CancellationToken ct)
    {
        CreatePaymentIntentRequest req = command.Request;

        DateTime? appointmentStart = await db.Appointments
            .Where(a => a.Id == req.AppointmentId && a.ClientId == req.ClientId)
            .Select(a => (DateTime?)a.Date)
            .FirstOrDefaultAsync(ct);
        if (appointmentStart is null)
            throw new NotFoundException(nameof(Appointment), req.AppointmentId);

        // Single payment row per appointment (unique index) — failed attempts are
        // reused in place rather than duplicated.
        Payment? existing = await db.Payments
            .FirstOrDefaultAsync(p => p.AppointmentId == req.AppointmentId, ct);
        if (existing is not null && existing.Status != PaymentStatus.Failed)
            throw new BusinessRuleViolationException("A payment already exists for this appointment.");

        var studio = await db.Studios
            .Where(s => s.Id == tenant.StudioId)
            .Select(s => new { s.CountryCode, s.Currency })
            .SingleAsync(ct);
        string currency = studio.Currency;
        CardCurrencyGuard.EnsureSupported(paymentProvider, currency);
        // The same 50-day rule as the client's own card deposit (CardRefundWindow).
        CreateDepositPaymentHandler.EnsureCardPaymentOpen(appointmentStart.Value, time.GetUtcNow().UtcDateTime);

        if (!CurrencyCatalog.HasAtMostMinorUnits(req.Amount, currency))
            throw new BusinessRuleViolationException($"Amount has more decimal places than {currency} allows.");
        decimal amount = CurrencyCatalog.Round(req.Amount, currency);

        Guid paymentId = existing?.Id ?? Guid.NewGuid();

        // Same 24 h window as client deposits, so PaymentReconciliationJob can release an unpaid
        // link at its real expiry and CreateDepositPaymentCommand never resumes an expired order.
        // Charged when the client pays, like client deposits (C-4, 2026-10-22).
        (string intentId, string clientToken) = await paymentProvider.CreatePaymentHoldAsync(
            new PaymentHoldRequest(tenant.StudioId, paymentId, amount, currency,
                HoldDurationMinutes: CreateDepositPaymentHandler.HoldDurationMinutes,
                CaptureImmediately: true), ct);
        DateTime holdExpiresAt = DateTime.UtcNow.AddMinutes(CreateDepositPaymentHandler.HoldDurationMinutes);

        Payment payment;
        if (existing is null)
        {
            payment = new Payment
            {
                Id = paymentId,
                StudioId = tenant.StudioId,
                AppointmentId = req.AppointmentId,
                ClientId = req.ClientId,
                Amount = amount,
                Currency = currency,
                Status = PaymentStatus.Pending,
                Method = ClientPaymentMethod.Card,
                Provider = "pok",
                ProviderReferenceId = intentId,
                ClientToken = clientToken,
                HoldExpiresAt = holdExpiresAt,
            };
            db.Payments.Add(payment);
        }
        else
        {
            // Retry after a failed attempt — reuse the row with a fresh intent
            payment = existing;
            payment.Amount = amount;
            payment.Currency = currency;
            payment.Status = PaymentStatus.Pending;
            payment.Method = ClientPaymentMethod.Card;
            payment.Provider = "pok";
            payment.ProviderReferenceId = intentId;
            payment.ClientToken = clientToken;
            payment.HoldExpiresAt = holdExpiresAt;
            payment.UpdatedAt = DateTime.UtcNow;
        }

        // The client pays this order through the link: freeze the lek reference now (spec D3).
        await referenceAmounts.FreezeAsync(payment, studio.CountryCode, currency, amount, ct);

        await db.SaveChangesAsync(ct);

        await realtime.NotifyStudioAsync(tenant.StudioId, "PaymentIntentCreated", payment.ToResponse(), ct);

        return new PaymentIntentResponse(payment.Id, clientToken, payment.Status.ToString());
    }
}
