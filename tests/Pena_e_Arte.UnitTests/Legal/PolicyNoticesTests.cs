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
            "Our Privacy Policy changes on 5 January 2027. It now covers support requests and their pictures. We’ll also ask before using Meta’s ad cookies, and they stay off unless you allow them.");
    }

    [Fact]
    public void TheEmail_IsTheFiveParagraphs_AndNothingElse()
    {
        string text = EmailPlainText.FromHtml(PolicyNotices.EmailHtml(Date));

        text.ReplaceLineEndings("\n").Trim().Should().Be(string.Join("\n\n",
            "On 5 January 2027 we’re updating the TattooOS Privacy Policy. Two things are new.",
            "Support requests. The policy now says what happens to the messages and pictures you send from Help. If you write to your studio, the studio’s owner reads it. If you write to us, our team does. We keep a request for 24 months after it’s closed, and its pictures for 12.",
            "Meta’s cookies. We’ll ask visitors whether we may use Meta’s cookies to see if our ads bring studios to TattooOS. They stay off unless you allow them, and you can change your choice at any time under Cookie settings.",
            "If you allow them, Meta receives details of visits to our pages for studios, such as the page address, IP address and browser details. We do not send Meta your name, email or phone number.",
            "You don’t need to do anything. Questions? Write to support@tattooos.co."));
    }

    [Fact]
    public void OnlyTheTwoTopics_AreBold()
    {
        string html = PolicyNotices.EmailHtml(Date);

        System.Text.RegularExpressions.Regex.Matches(html, "<strong>(.*?)</strong>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value))
            .Should().Equal("Support requests.", "Meta’s cookies.");
        html.Should().NotContain("<h1").And.NotContain("<h2");
    }

    /// <summary>What it says about how long we keep a request is what the job does.</summary>
    [Fact]
    public void ThePeriodsInTheEmail_AreTheSettings()
    {
        RetentionOptions kept = new();
        kept.ClosedSupportRequests.Should().Be(2 * 365);
        kept.SupportRequestPictures.Should().Be(365);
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
    public void TheKey_IsNew_AndFitsItsColumn()
    {
        PolicyNotices.Key.Should().Be("privacy-2027-01");
        PolicyNotices.Key.Length.Should().BeLessThanOrEqualTo(Domain.Entities.PolicyNoticeReceipt.NoticeKeyMaxLength);
    }
}
