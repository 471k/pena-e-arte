using FluentAssertions;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Billing;

public class CashPlanEmailsTests
{
    [Fact]
    public void The_email_before_the_end_says_when_and_that_paying_early_costs_nothing()
    {
        CashPlanEmails.EndsSoonSubject("Solo", "19 January 2027").Should().Be("Your Solo month ends on 19 January 2027");
        CashPlanEmails.EndsSoonBody("Tinta Alma", "Solo", "19 January 2027", cardBilling: true).Should()
            .Contain("Hi Tinta Alma team,").And
            .Contain("Your paid month on Solo ends on 19 January 2027. To stay on it, pay the next month in cash or by bank " +
                     "transfer (reply to this email and we'll tell you how), or switch to card billing once this month has " +
                     "ended. If you've already paid, reply and we'll record it. The next month starts when this one ends, so " +
                     "you lose no days by paying early.").And
            .Contain("https://app.tattooos.co/billing\"").And.Contain("Open Billing");
        CashPlanEmails.EndsSoonBody("Tinta Alma", "Solo", "19 January 2027", cardBilling: false).Should()
            .Contain("(reply to this email and we'll tell you how). If you've already paid").And.NotContain("card billing");
    }

    [Fact]
    public void The_first_email_says_until_when_and_how_to_stay()
    {
        CashPlanEmails.MonthEndedSubject("Solo").Should().Be("Your Solo month has ended");
        CashPlanEmails.MonthEndedBody("Tinta Alma", "Solo", "19 January 2027", "27 January 2027", cardBilling: true).Should()
            .Contain("Hi Tinta Alma team,").And
            .Contain("Your paid month on Solo ended on 19 January 2027. Your studio keeps Solo until 27 January 2027. To stay " +
                     "on it, pay the next month in cash or by bank transfer (reply to this email and we'll tell you how), or " +
                     "switch to card billing. If you've already paid, reply and we'll record it. After 27 January 2027 your " +
                     "studio moves to the Free plan. Nothing is deleted.").And
            .Contain("https://app.tattooos.co/billing\"").And.Contain("Open Billing");
    }

    [Fact]
    public void The_second_email_repeats_the_choices()
    {
        CashPlanEmails.ReminderSubject("Solo", "27 January 2027").Should().Be("Solo ends on 27 January 2027");
        CashPlanEmails.ReminderBody("Tinta Alma", "Solo", "19 January 2027", "27 January 2027", cardBilling: false).Should()
            .Contain("We haven't recorded a payment since 19 January 2027. Your studio keeps Solo until 27 January 2027.").And
            .Contain("(reply to this email and we'll tell you how). If you've already paid").And
            .NotContain("card billing", "this studio can't pay by card");
    }

    [Theory]
    [InlineData(BillingProvider.Pok, "ALL", true)]
    [InlineData(BillingProvider.Pok, "eur", true)]
    [InlineData(BillingProvider.Pok, "USD", false)]
    [InlineData(BillingProvider.None, "ALL", false)]
    public void Card_billing_is_named_only_where_the_studio_can_use_it(BillingProvider provider, string currency, bool can) =>
        CashPlanEmails.CanPayByCard(provider, currency).Should().Be(can);

    [Fact]
    public void The_last_email_says_what_stops_when_the_studio_uses_more_than_Free_holds()
    {
        string body = CashPlanEmails.MovedToFreeBody("Tinta Alma", "Studio", Usage(artists: 3, appointments: 24, storageOver: true, sms: 0));

        body.Should()
            .Contain("We didn't record a payment, so your studio moved to the Free plan today. Clients, bookings and files are " +
                     "all there; the Free plan's limits apply.").And
            .Contain("You can go back to Studio at any time.").And
            .Contain("https://app.tattooos.co/billing/subscribe").And.Contain("Choose a plan");
        System.Net.WebUtility.HtmlDecode(body).Should()
            .Contain("Your artists all stay, but you can't add another one: the plan has 1 artist seat.").And
            .Contain("Your team can't add more appointments this month, because the plan includes 20 a month. Clients can still send booking requests.").And
            .Contain("Clients can still book with photos, but you can't upload new files until you free space or upgrade.").And
            .Contain("Messages to clients go by email, not by SMS.");
    }

    [Fact]
    public void A_studio_within_the_limits_is_told_of_nothing_that_stops()
    {
        CashPlanEmails.WhatStops(Usage(artists: 1, appointments: 19, storageOver: false, sms: 50)).Should().BeEmpty();
        CashPlanEmails.WhatStops(null).Should().BeEmpty("the usage couldn't be read");
        CashPlanEmails.MovedToFreeBody("Tinta Alma", "Solo", null).Should()
            .Contain("the Free plan's limits apply. You can go back to Solo at any time.");
    }

    [Fact]
    public void Names_are_encoded_and_no_email_names_an_amount()
    {
        string[] bodies =
        [
            CashPlanEmails.EndsSoonBody("A & <b>B</b>", "So<lo", "1 May 2027", true),
            CashPlanEmails.MonthEndedBody("A & <b>B</b>", "So<lo", "1 May 2027", "8 May 2027", true),
            CashPlanEmails.ReminderBody("A & <b>B</b>", "So<lo", "1 May 2027", "8 May 2027", true),
            CashPlanEmails.MovedToFreeBody("A & <b>B</b>", "So<lo", null),
        ];

        bodies.Should().AllSatisfy(b => b.Should()
            .Contain("A &amp; &lt;b&gt;B&lt;/b&gt;").And.Contain("So&lt;lo").And.NotContain("<b>B").And
            .NotContainAny("EUR", "ALL ", "€", "Lek"));
    }

    private static PlanUsageSnapshot Usage(double artists, double appointments, bool storageOver, int sms) => new(
        "Free",
        new PlanUsageDimension(artists, 1),
        new PlanUsageDimension(appointments, 20),
        new PlanUsageDimension(0, sms),
        new PlanUsageDimension(storageOver ? 3 : 0, 1),
        new PlanUsageDimension(1, 1),
        StorageOverCap: storageOver);
}
