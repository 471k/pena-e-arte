using FluentAssertions;
using Pena_e_Arte.Application.SupportAssistant;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>Appendices C and D: what a message is, by its words alone. Over the real files, so a phrase that is added later
/// is tested by itself.</summary>
public class SupportRulesTests
{
    [Fact]
    public void EveryPhraseOfASeriousGroup_FindsItsGroup_AloneAndInASentence()
    {
        foreach (SupportTopic topic in Kb.Topics.Where(t => t.Name != SupportRules.PolicyTopic))
            foreach (string phrase in topic.Phrases)
                foreach (string message in new[] { phrase, $"Hi! {phrase.ToUpperInvariant()}, please...", $"so, {phrase}?" })
                    Rules.Serious(message).Select(m => m.Topic).Should().Contain(topic.Name, "\"{0}\" is one of its phrases", message);
    }

    [Fact]
    public void EveryPolicyPhrase_IsFound() =>
        Kb.Topics.Single(t => t.Name == SupportRules.PolicyTopic).Phrases
            .Should().OnlyContain(phrase => Rules.Policy($"hey, {phrase}?")!.Reply == SupportReplies.Escalate);

    [Fact]
    public void EveryPhraseAboutBeingAPerson_AndAskingForOne_IsFound()
    {
        SupportIntents intents = Kb.Intents;
        intents.Identity.Phrases.Should().OnlyContain(p => Rules.AsksWhetherAPerson(p + "?") && Rules.AsksWhetherAPerson("Wait, " + p));
        intents.Identity.WholeMessagePhrases.Should().OnlyContain(p => Rules.AsksWhetherAPerson(p + "?"));
        intents.Handoff.Phrases.Should().OnlyContain(p => Rules.AsksForAPerson(p) && Rules.AsksForAPerson("Can I " + p + " now"));
        intents.Handoff.WholeMessagePhrases.Should().OnlyContain(p => Rules.AsksForAPerson(p + "!"));
    }

    [Fact]
    public void EveryYes_AndEveryBitOfSmallTalk_IsFound_OnlyAsTheWholeMessage()
    {
        Kb.Intents.Yes.Should().OnlyContain(p => Rules.IsYes(p + ".") && !Rules.IsYes(p + " where are my designs"));
        foreach (SupportSmallTalk group in Kb.Intents.SmallTalk)
            group.Phrases.Should().OnlyContain(p => Rules.SmallTalk(p + "!") == group.Reply && Rules.SmallTalk(p + " where are my designs") == null);
    }

    [Theory]
    [InlineData("which page shows my designs")] // "age"
    [InlineData("how do I message Sue")]
    [InlineData("can you cover self harm scars")]
    [InlineData("does a rib tattoo hurt")]
    [InlineData("how do I pay my deposit")]
    [InlineData("can I do a patch test")]
    [InlineData("thanks, but how do I cancel?")]
    [InlineData("how do I set up support for my artists")]
    public void AnOrdinaryQuestion_IsNothingElse(string message)
    {
        Rules.Serious(message).Should().BeEmpty();
        Rules.Policy(message).Should().BeNull();
        Rules.AsksWhetherAPerson(message).Should().BeFalse();
        Rules.AsksForAPerson(message).Should().BeFalse();
        Rules.IsYes(message).Should().BeFalse();
        Rules.SmallTalk(message).Should().BeNull();
    }

    [Theory]
    [InlineData("artisti me preku", "harassment")] // without the ë of the phrase
    [InlineData("ARTISTI MË PREKU", "harassment")]
    [InlineData("I’ll get a LAWYER!!", "legal")]
    [InlineData("i can't\u200B breathe, call an ambu\u00ADlance", "emergency")] // invisible characters split no word
    public void CaseMarksAndApostrophes_DontMatter(string message, string topic) =>
        Rules.Serious(message).Select(m => m.Topic).Should().Contain(topic);

    [Fact]
    public void AMessageInSeveralGroups_IsAnsweredByTheOneThatCantWait()
    {
        string message = $"{Phrase("legal")}, {Phrase("harassment")}, {Phrase("medical")}, {Phrase("emergency")}";
        Rules.Serious(message).Select(m => m.Topic).Should().Equal("emergency", "medical", "harassment", "legal");
        Rules.Serious($"{message}, {Phrase("selfHarm")}")[0].Topic.Should().Be("selfHarm");

        static string Phrase(string topic) => Kb.Topics.Single(t => t.Name == topic).Phrases[0];
    }

    [Fact]
    public void ScarsAndHarmInOneMessage_IsStillSerious() =>
        Rules.Serious($"I have self harm scars and {Kb.Topics.Single(t => t.Name == "selfHarm").Phrases[^1]}")
            .Should().ContainSingle().Which.Topic.Should().Be("selfHarm");

    [Theory]
    [InlineData("how do I talk to a real person", false, true)]
    [InlineData("are you a real person?", true, false)]
    [InlineData("are you a bot? let me talk to a person", true, true)]
    public void APersonAndAskingForOne_AreToldApart(string message, bool whether, bool wants)
    {
        Rules.AsksWhetherAPerson(message).Should().Be(whether);
        Rules.AsksForAPerson(message).Should().Be(wants);
    }

    [Fact]
    public void AGroupTheModelNames_HasItsOwnFixedReply()
    {
        foreach (string group in SupportPrompt.Groups)
            Rules.Named(group, policyApplies: true).Should().Be(new SupportMatch(group, Kb.Topics.Single(t => t.Name == group).Reply));
        Rules.Named(SupportRules.PolicyTopic, policyApplies: false).Should().BeNull("an owner may ask how to give money back");
        Rules.Named("answered", policyApplies: true).Should().BeNull();
        Rules.Named(null, policyApplies: true).Should().BeNull();
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("  Don't   —  stop!  ", "dont stop")]
    [InlineData("Ç'kemi, ËSHTË", "ckemi eshte")]
    [InlineData("half an emoji \uD83D here", "half an emoji here")]
    [InlineData("+match* \"these\" -(words)~ @5 <b>", "match these words 5 b")]
    public void Normalize_LeavesWordsAndNothingElse(string text, string expected) => SupportText.Normalize(text).Should().Be(expected);
}
