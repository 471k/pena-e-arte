using System.Net;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// CASH-PLANS (23 Dec 2026): what the owner of a studio reads when a month paid in cash or by bank transfer ends and no
/// payment is recorded: three days before (CASH-MONTH-REMINDER, 25 Dec 2026), when it has ended, three days later, and
/// when the studio moved to Free. English, in the layout every billing email has, the dates in the studio's own time zone, and no amounts of money: a payment may have
/// been made already and only not recorded yet. Values put into the HTML are encoded.
/// </summary>
// TODO(marketing): the final words of all four.
public static class CashPlanEmails
{
    public static string EndsSoonSubject(string planName, string endsOn) => $"Your {planName} month ends on {endsOn}";

    /// <summary>Card billing "once this month has ended": while a paid month runs, the checkout refuses the change
    /// (CreatePokSubscriptionCheckoutHandler), because POK charges at once and the days left would be paid twice.</summary>
    public static string EndsSoonBody(string studioName, string planName, string endsOn, bool cardBilling) => PokBillingEmails.Wrap(
        $"Your {Encode(planName)} month ends on {Encode(endsOn)}",
        studioName,
        $"Your paid month on {Encode(planName)} ends on {Encode(endsOn)}. To stay on it, {PayByHand}" +
        (cardBilling ? ", or switch to card billing once this month has ended" : string.Empty) + ". " +
        "If you've already paid, reply and we'll record it. The next month starts when this one ends, so you lose no days " +
        "by paying early.",
        PokBillingEmails.BillingUrl, "Open Billing");

    public static string MonthEndedSubject(string planName) => $"Your {planName} month has ended";

    /// <param name="cardBilling">Whether this studio can pay by card at all (<see cref="CanPayByCard"/>); the choice is
    /// left out where it can't.</param>
    public static string MonthEndedBody(
        string studioName, string planName, string endedOn, string staysUntil, bool cardBilling) => PokBillingEmails.Wrap(
        $"Your {Encode(planName)} month has ended",
        studioName,
        $"Your paid month on {Encode(planName)} ended on {Encode(endedOn)}. " + HowToStay(planName, staysUntil, cardBilling),
        PokBillingEmails.BillingUrl, "Open Billing");

    public static string ReminderSubject(string planName, string staysUntil) => $"{planName} ends on {staysUntil}";

    public static string ReminderBody(
        string studioName, string planName, string endedOn, string staysUntil, bool cardBilling) => PokBillingEmails.Wrap(
        $"{Encode(planName)} ends on {Encode(staysUntil)}",
        studioName,
        $"We haven't recorded a payment since {Encode(endedOn)}. " + HowToStay(planName, staysUntil, cardBilling),
        PokBillingEmails.BillingUrl, "Open Billing");

    public const string MovedToFreeSubject = "Your studio is on the Free plan";

    /// <param name="usage">The studio's use of the Free plan it is on now; null leaves out what stops.</param>
    public static string MovedToFreeBody(string studioName, string previousPlan, PlanUsageSnapshot? usage)
    {
        string whatStops = string.Concat(WhatStops(usage).Select(s => " " + Encode(s)));
        return PokBillingEmails.Wrap(
            MovedToFreeSubject,
            studioName,
            "We didn't record a payment, so your studio moved to the Free plan today. Clients, bookings and files are all " +
            $"there; the Free plan's limits apply.{whatStops} You can go back to {Encode(previousPlan)} at any time.",
            PokBillingEmails.SubscribeUrl, "Choose a plan");
    }

    /// <summary>
    /// What a studio that already uses more than its new plan holds can't do any more, said as the app says it (the Plan
    /// usage card, the storage banner, Help). Only what the code refuses: nobody and nothing is removed.
    /// </summary>
    public static IReadOnlyList<string> WhatStops(PlanUsageSnapshot? usage)
    {
        List<string> stops = [];
        if (usage is null)
            return stops;

        if (usage.Artists.Max is { } artists && usage.Artists.Current > artists)
            stops.Add($"Your artists all stay, but you can't add another one: the plan has {artists} artist {(artists == 1 ? "seat" : "seats")}.");
        if (usage.AppointmentsPerMonth.Max is { } appointments && usage.AppointmentsPerMonth.Current >= appointments)
            stops.Add($"Your team can't add more appointments this month, because the plan includes {appointments} a month. Clients can still send booking requests.");
        if (usage.StorageOverCap)
            stops.Add("Clients can still book with photos, but you can't upload new files until you free space or upgrade.");
        if (usage.SmsPerMonth.Max == 0)
            stops.Add("Messages to clients go by email, not by SMS.");
        return stops;
    }

    /// <summary>Card billing exists here and takes this studio's currency.</summary>
    public static bool CanPayByCard(BillingProvider provider, string? studioCurrency) =>
        provider == BillingProvider.Pok && PokCurrencies.ForStudio(studioCurrency) is not null;

    private const string PayByHand =
        "pay the next month in cash or by bank transfer (reply to this email and we'll tell you how)";

    private static string HowToStay(string planName, string staysUntil, bool cardBilling) =>
        $"Your studio keeps {Encode(planName)} until {Encode(staysUntil)}. To stay on it, {PayByHand}" +
        (cardBilling ? ", or switch to card billing" : string.Empty) + ". " +
        $"If you've already paid, reply and we'll record it. After {Encode(staysUntil)} your studio moves to the Free plan. " +
        "Nothing is deleted.";

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
