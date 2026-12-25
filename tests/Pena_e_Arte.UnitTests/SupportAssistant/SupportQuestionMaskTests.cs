using FluentAssertions;
using Pena_e_Arte.Application.SupportAssistant;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>What the figures page may show of a question.</summary>
public class SupportQuestionMaskTests
{
    [Theory]
    [InlineData("write to mira.k+ink@example.test please", "write to [email] please")]
    [InlineData("call +355 69 123 4567 or 069-123-4567", "call [number] or [number]")]
    [InlineData("my code is 123456", "my code is [number]")]
    [InlineData("card (4111) 1111.1111/1111", "card ([number]")]
    [InlineData("see https://studio.example/x?token=abc and www.example.test", "see [link] and [link]")]
    [InlineData("open studio.example/reset?token=abc", "open [link]")]
    [InlineData("I'm @ink.soul_22 on there", "I'm [account] on there")]
    [InlineData("a\n\n  b\tc", "a b c")]
    public void WhatPointsToAPerson_IsTakenOut(string text, string shown) => SupportQuestionMask.Apply(text).Should().Be(shown);

    [Theory]
    [InlineData("can I book 2 sessions of 3 hours on 14 March?")]
    [InlineData("why is the deposit 1000 and not 1200?")]
    [InlineData("what's the difference between client and artist and/or owner")]
    [InlineData("si ta ndryshoj orën e takimit?")]
    public void AnOrdinaryQuestion_StaysAsItIs(string text) => SupportQuestionMask.Apply(text).Should().Be(text);

    [Fact]
    public void ALongOne_IsCut_AndNeverInTheMiddleOfAnEmoji()
    {
        SupportQuestionMask.Apply(new string('a', 500)).Should().HaveLength(SupportQuestionMask.MaxLength).And.EndWith("a…");
        SupportQuestionMask.Apply(new string('a', SupportQuestionMask.MaxLength)).Should().NotContain("…");
        string shown = SupportQuestionMask.Apply(new string('a', SupportQuestionMask.MaxLength - 2) + "🙂🙂🙂");
        shown.Should().EndWith("a…");
        shown.Any(char.IsSurrogate).Should().BeFalse();
    }

    [Fact]
    public void AnAddressWhereTheTextIsCut_DoesntShowInPart()
    {
        // Links become one word each, so what is shown comes from far back in the text.
        string text = string.Concat(Enumerable.Repeat("https://studio.example/" + new string('x', 70) + " ", 6)) + new string('w', 25) + " mira@example.test";
        SupportQuestionMask.Apply(text).Should().NotContain("mira");
    }

    // The text comes from anyone, so no pattern may take long on a text made to be slow.
    [Fact]
    public void ATextMadeToBeSlow_IsStillQuick()
    {
        string[] slow = [new string('a', 2000), new string('1', 1000) + new string('(', 1000), string.Concat(Enumerable.Repeat("a.", 1000)), string.Concat(Enumerable.Repeat("a@", 1000))];
        foreach (string text in slow) FluentActions.Invoking(() => SupportQuestionMask.Apply(text)).Should().NotThrow();
    }
}
