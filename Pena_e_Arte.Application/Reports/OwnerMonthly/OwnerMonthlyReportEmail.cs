using System.Globalization;
using System.Net;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Reports.OwnerMonthly;

/// <summary>W6: the owner's monthly summary email. Studio name only, never a client's; amounts in the studio currency
/// (whole lek for ALL, through <see cref="MoneyText"/>).</summary>
public static class OwnerMonthlyReportEmail
{
    public static string MonthLabel(DateOnly month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    public static string Subject(DateOnly month) => $"Your TattooOS summary for {MonthLabel(month)}";

    public static string Amount(decimal amount, string currency)
    {
        // Lek is shown whole, as TattooOS shows lek everywhere (the catalogue's ISO minor units say 2).
        if (string.Equals(currency?.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
            return $"{Math.Round(amount, 0, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture)} ALL";

        try
        {
            return MoneyText.Format(amount, currency);
        }
        catch (ArgumentException)
        {
            // A legacy studio with no currency set: the number alone rather than no email.
            return amount.ToString("N2", CultureInfo.InvariantCulture);
        }
    }

    public static string Body(string studioName, OwnerMonthlyReport r, string reportsUrl)
    {
        string kept = r.DepositsKeptCount == 1 ? "1 deposit kept" : $"{r.DepositsKeptCount} deposits kept";
        string otherCurrency = r.DepositsOtherCurrencyCount > 0
            ? $" ({r.DepositsOtherCurrencyCount} in another currency not included)"
            : string.Empty;
        return $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
              <h2>Your summary for {MonthLabel(r.Month)}</h2>
              <p>Hi {WebUtility.HtmlEncode(studioName)} team, here is what TattooOS recorded last month.</p>
              <ul>
                <li><strong>{kept}</strong> when clients didn't show up or cancelled late: {Amount(r.DepositsKeptAmount, r.Currency)}{otherCurrency}</li>
                <li><strong>{r.AfterHoursBookingsCount}</strong> bookings made by clients while the studio was closed</li>
                <li><strong>{r.RemindersSentSms + r.RemindersSentEmail}</strong> reminders sent ({r.RemindersSentSms} by text, {r.RemindersSentEmail} by email)</li>
              </ul>
              <p style="margin:2em 0">
                <a href="{reportsUrl}"
                   style="background:#1a1a1a;color:#fff;padding:12px 24px;text-decoration:none;border-radius:4px">
                  See it in Reports →
                </a>
              </p>
              <p style="font-size:0.85em;color:#666">Recorded numbers only, no estimates. What each number counts is under
              "Monthly summary" in Help. You can turn this email off in Settings, Notifications.</p>
              <hr/>
              <p style="font-size:0.85em;color:#666">TattooOS — Studio Management Platform</p>
            </body>
            </html>
            """;
    }
}
