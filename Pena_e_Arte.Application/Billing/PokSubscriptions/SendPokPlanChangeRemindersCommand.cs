using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// W1 S4c (S4-4): hourly, from <c>PokSubscriptionReconciliationJob</c>, reminds owners of a scheduled POK plan change (a
/// downgrade or yearly → monthly): once when 6-7 days are left ("in a week") and once in the last day ("tomorrow"). The
/// day itself is the "ready, confirm with your card" email the drop to Free sends (<see cref="PokSubscriptionSync"/>).
/// Each reminder's subject carries the end date, and one already logged for the studio is never sent again, so an hourly
/// run sends each one once. A run that misses a whole window (a day of downtime) skips that reminder.
/// <para>Platform scope: <see cref="Subscription"/> carries no tenant query filter.</para>
/// </summary>
public record SendPokPlanChangeRemindersCommand : IRequest<int>;

public class SendPokPlanChangeRemindersValidator : AbstractValidator<SendPokPlanChangeRemindersCommand>
{
    // No input.
}

public class SendPokPlanChangeRemindersHandler(
    IAppDbContext db,
    INotificationService notifications,
    TimeProvider clock,
    ILogger<SendPokPlanChangeRemindersHandler> logger)
    : IRequestHandler<SendPokPlanChangeRemindersCommand, int>
{
    public async Task<int> Handle(SendPokPlanChangeRemindersCommand command, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime weekAhead = now.AddDays(7);
        List<Subscription> scheduled = await db.Subscriptions
            .Include(s => s.Studio)
            .Include(s => s.Plan)
            .Where(s => s.CancelAtPeriodEnd && s.PendingPlanId != null && s.PokSubscriptionId != null
                && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.PastDue)
                && s.CurrentPeriodEnd > now && s.CurrentPeriodEnd <= weekAhead)
            .ToListAsync(ct);

        int sent = 0;
        foreach (Subscription subscription in scheduled)
        {
            TimeSpan left = subscription.CurrentPeriodEnd - now;
            bool tomorrow = left <= TimeSpan.FromDays(1);
            if (!tomorrow && left <= TimeSpan.FromDays(6))
                continue; // between the two reminders

            string newPlan = PokBillingEmails.PlanLabel(
                PokPlanCatalog.TierName(subscription.PendingPlanId!.Value) ?? "new",
                subscription.PendingBillingInterval ?? BillingInterval.Monthly);
            string subject = PokBillingEmails.PlanChangeReminderSubject(newPlan, subscription.CurrentPeriodEnd, tomorrow);
            if (await db.NotificationLogs.AnyAsync(n => n.StudioId == subscription.StudioId && n.Subject == subject, ct))
                continue;

            await PokBillingEmails.SendAsync(db, notifications, subscription.Studio, subject,
                PokBillingEmails.PlanChangeReminderBody(subscription.Studio.Name, subscription.Plan?.Name ?? "current",
                    newPlan, subscription.CurrentPeriodEnd),
                now, logger, tomorrow ? "plan-change-reminder-1d" : "plan-change-reminder-7d", ct);
            await db.SaveChangesAsync(ct);
            sent++;
        }

        if (sent > 0)
            logger.LogInformation("POK plan-change reminders: {Sent} sent", sent);
        return sent;
    }
}
