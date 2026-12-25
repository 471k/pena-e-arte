using FluentAssertions;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.UnitTests.Legal;

// PRIVACY-NOTICE §5.3: Marketing's and Legal's words, compared character by character. Nothing is added to them.
public class PolicyNoticesTests
{
    private static readonly DateOnly Date = new(2027, 1, 5);

    [Fact]
    public void TheSubjectAndTheTextInTheApp()
    {
        PolicyNotices.Subject(Date).Should().Be("Our Privacy Policy changes on 5 January 2027");
        PolicyNotices.InApp(Date).Should().Be(
            "Our Privacy Policy changes on 5 January 2027. We’ll ask before using Meta’s ad cookies, and they stay off unless you allow them.");
    }

    [Fact]
    public void TheEmail_IsTheFourParagraphs_AndNothingElse()
    {
        string text = EmailPlainText.FromHtml(PolicyNotices.EmailHtml(Date));

        text.ReplaceLineEndings("\n").Trim().Should().Be(string.Join("\n\n",
            "On 5 January 2027 we’re updating the TattooOS Privacy Policy.",
            "What changes: we’ll ask visitors whether we may use Meta’s cookies to see if our ads bring studios to TattooOS. They stay off unless you allow them, and you can change your choice at any time under Cookie settings.",
            "If you allow them, Meta receives details of visits to our pages for studios, such as the page address, IP address and browser details. We do not send Meta your name, email or phone number.",
            "You don’t need to do anything. Questions? Write to support@tattooos.co."));
    }

    [Fact]
    public void TheEmail_HasNoLinkAndNoButton()
    {
        PolicyNotices.EmailHtml(Date).Should().NotContain("<a").And.NotContain("href").And.NotContain("{date}");
    }

    [Fact]
    public void TheDate_IsEnglish_WhateverTheServersLanguage()
    {
        System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sq-AL");
            PolicyNotices.Subject(new DateOnly(2027, 3, 1)).Should().EndWith("1 March 2027");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void TheKey_FitsItsColumn()
    {
        PolicyNotices.Key.Length.Should().BeLessThanOrEqualTo(Domain.Entities.PolicyNoticeReceipt.NoticeKeyMaxLength);
    }
}
