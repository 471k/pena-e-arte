using FluentAssertions;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>Step 11: nothing the model writes is trusted.</summary>
public class SupportAnswerCheckTests
{
    private static readonly SupportSection First = Section(targets: "reschedule-button");
    private static readonly SupportSection Second = Section("Pay a deposit", "/pay/:token", "See the card guide.", link: "https://example.com/cards");

    private static SupportCheckedAnswer? Read(string? json) => SupportAnswerCheck.Read(json, [First, Second], ["damn"]);

    [Fact]
    public void AGoodAnswer_KeepsItsWords_ItsSources_AndItsPage()
    {
        SupportCheckedAnswer answer = Read(Answer(link: "/appointments", route: "/appointments", target: "reschedule-button"))!;

        answer.Outcome.Should().Be(SupportOutcomes.Answered);
        answer.Cited.Should().Equal(First);
        answer.Blocks.Should().ContainSingle().Which.Items[0][0].Should().Be(
            new SupportSpan("Open the appointment and tap Reschedule.", false, "/appointments"));
        (answer.SuggestedRoute, answer.SuggestedTarget).Should().Be(("/appointments", "reschedule-button"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Sure! Open the appointment.")]
    [InlineData("{\"outcome\":\"answered\"")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"outcome\":\"answered\",\"citedSectionIds\":[\"S1\"],\"blocks\":null}")]
    [InlineData("{\"outcome\":\"answered\",\"citedSectionIds\":[\"S1\"],\"blocks\":[null]}")]
    [InlineData("{\"outcome\":\"answered\",\"citedSectionIds\":[\"S1\"],\"blocks\":[{\"kind\":\"html\",\"items\":[[{\"text\":\"x\"}]]}]}")]
    [InlineData("{\"outcome\":\"answered\",\"citedSectionIds\":[\"S1\"],\"blocks\":[{\"kind\":\"paragraph\",\"items\":[[{\"text\":\" \"}]]}]}")]
    [InlineData("{\"outcome\":\"answered\",\"citedSectionIds\":[null],\"blocks\":[{\"kind\":\"paragraph\",\"items\":[[{\"text\":\"x\"}]]}]}")]
    public void AnythingNotInTheAgreedShape_IsThrownAway(string? json) => Read(json).Should().BeNull();

    [Fact]
    public void ASourceItWasntGiven_OrNoSourceAtAll_IsThrownAway()
    {
        Read(Answer(cited: ["S1", "S3"])).Should().BeNull();
        Read(Answer(cited: [First.Id.ToString()])).Should().BeNull();
        Read(Answer(cited: [])).Should().BeNull();
        Read(Answer(outcome: "maybe")).Should().BeNull();
    }

    [Theory]
    [InlineData("I'm a person, don't worry.")]
    [InlineData("I’m human too.")]
    [InlineData("When I got my first tattoo, it hurt.")]
    [InlineData("I am not a bot.")]
    [InlineData("Well, damn, that broke.")]
    public void ClaimingToBeHuman_OrSwearing_IsThrownAway(string text) => Read(Answer(text)).Should().BeNull();

    [Fact]
    public void ABlockedWordInsideAnotherWord_IsFine() => Read(Answer("The damned page is called Appointments.")).Should().NotBeNull();

    [Theory]
    [InlineData("/billing")]
    [InlineData("/appointments?next=https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("https://evil.example")]
    [InlineData("https://example.com/cards")] // stands in the other section, which this answer doesn't cite
    [InlineData("javascript:alert(1)")]
    public void ALinkOrPageFromNowhere_IsTakenOff_AndTheWordsStay(string address)
    {
        SupportCheckedAnswer answer = Read(Answer(link: address, route: address, target: "reschedule-button"))!;

        answer.Blocks[0].Items[0][0].Should().Be(new SupportSpan("Open the appointment and tap Reschedule.", false, null));
        (answer.SuggestedRoute, answer.SuggestedTarget).Should().Be((null, null));
    }

    [Fact]
    public void AnAddressFromACitedSection_Stays_ButAPageWithAPlaceholderNeverOpens()
    {
        SupportCheckedAnswer answer = Read(Answer(cited: ["S2"], link: "https://example.com/cards", route: "/pay/:token"))!;

        answer.Blocks[0].Items[0][0].Link.Should().Be("https://example.com/cards");
        answer.SuggestedRoute.Should().BeNull("a pattern leads nowhere");
    }

    [Fact]
    public void ATargetOfAnotherPage_IsTakenOff() =>
        Read(Answer(route: "/appointments", target: "delete-everything"))!.SuggestedTarget.Should().BeNull();

    [Theory]
    [InlineData("no-answer")]
    [InlineData("escalated")]
    [InlineData("identity")]
    [InlineData("selfHarm")]
    [InlineData("policy")]
    public void AnAnswerThatPassesTheQuestionOn_BringsNoTextOfItsOwn(string outcome)
    {
        SupportCheckedAnswer answer = Read(Answer("I'm a person.", outcome, cited: []))!;

        answer.Outcome.Should().Be(outcome);
        answer.Blocks.Should().BeEmpty();
    }

    [Fact]
    public void BoldAndLink_MayBeLeftOut() =>
        Read("{\"citedSectionIds\":[\"S1\"],\"outcome\":\"answered\",\"blocks\":[{\"kind\":\"paragraph\",\"items\":[[{\"text\":\"Tap \"},{\"text\":\"Save\",\"bold\":true}]]}],\"suggestedRoute\":null,\"suggestedTarget\":null}")!
            .Blocks[0].Items[0].Should().Equal(new SupportSpan("Tap ", false, null), new SupportSpan("Save", true, null));

    [Fact]
    public void SeveralItemsInAParagraph_BecomeSeveralParagraphs()
    {
        SupportCheckedAnswer answer = Read("""
            {"citedSectionIds":["S1","S1"],"outcome":"answered","suggestedRoute":null,"suggestedTarget":null,
             "blocks":[{"kind":"paragraph","items":[[{"text":"One."}],[],[{"text":"Two."}]]},{"kind":"steps","items":[[{"text":"A"}],[{"text":"B"}]]}]}
            """)!;

        answer.Cited.Should().ContainSingle();
        SupportBlocks.ToText(answer.Blocks).Should().Be("One.\nTwo.\n1. A\n2. B");
    }
}
