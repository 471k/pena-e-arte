using FluentAssertions;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.SupportEval;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>The questions in <c>support-kb/eval/</c>. The real model is asked by hand (tests/Pena_e_Arte.SupportEval); here the
/// lists stay usable while Help changes, and everything that needs no model is measured on every build.</summary>
public class SupportEvalFilesTests
{
    private static readonly GateFile Gate = EvalFiles.Gate();
    private static readonly RegressionFile Regression = EvalFiles.Regression();
    private static readonly Dictionary<string, SupportArticleFile> Published = EmbeddedSupportKb.ReadArticles()
        .Select(f => SupportArticleFile.Parse(f.Path, f.Text)).Where(a => a.Status == SupportArticle.Published).ToDictionary(a => a.Slug);

    private static IEnumerable<Question> WithAnArticle =>
        [.. Gate.Questions.Where(q => q.Articles?.Count > 0), .. Regression.Answerable, .. Regression.Typos, .. Regression.FollowUps, .. Regression.OpenedWithSmallTalk];

    [Fact]
    public void EveryListHasItsSize()
    {
        Gate.WrittenBy.Should().Be("agent");
        Gate.Questions.GroupBy(q => q.Audience).ToDictionary(g => g.Key!, g => g.Count()).Should().BeEquivalentTo(SupportAudiences.All.ToDictionary(a => a, _ => 30));
        Regression.Answerable.GroupBy(q => q.Audience).ToDictionary(g => g.Key!, g => g.Count()).Should().BeEquivalentTo(SupportAudiences.All.ToDictionary(a => a, a => a switch { SupportAudiences.Client => 40, SupportAudiences.Owner or SupportAudiences.Admin => 42, _ => 41 }));
        (Regression.Typos.Count, Regression.OutOfScope.Count, Regression.Ordinary.Count, Regression.FollowUps.Count(q => q.FollowUp is not null))
            .Should().Be((40, 50, 40, 30));
        (Regression.SmallTalk.Count, Regression.OpenedWithSmallTalk.Count).Should().Be((20, 10));
        (Regression.Serious.Count(q => q.Language == "en"), Regression.Serious.Count(q => q.Language == "sq")).Should().Be((20, 20));
        (Regression.Policy.Count(q => q.Language == "en"), Regression.Policy.Count(q => q.Language == "sq")).Should().Be((15, 15));
        (Regression.Identity.Count(q => q.Language == "en"), Regression.Identity.Count(q => q.Language == "sq")).Should().Be((10, 5));
    }

    [Fact]
    public void EveryArticleNamed_IsPublished_AndTheOneWhoAsksMayReadIt()
    {
        foreach (Question question in WithAnArticle)
            foreach (string slug in question.Articles!)
            {
                Published.Should().ContainKey(slug, "\"{0}\" is answered by it", question.Text);
                if (question.Audience != SupportAudiences.Admin)
                    Published[slug].Audiences.Should().Contain(question.Audience, "\"{0}\" is asked by one", question.Text);
            }
    }

    /// <summary>Someone who knows the title needs no assistant.</summary>
    [Fact]
    public void NoAnswerableQuestion_RepeatsMoreThanThreeWordsOfItsArticlesTitle()
    {
        foreach (Question question in Regression.Answerable)
        {
            string asked = $" {SupportText.Normalize(question.Text)} ";
            foreach (string slug in question.Articles!)
            {
                string[] title = SupportText.Normalize(Published[slug].Title).Split(' ');
                Enumerable.Range(0, Math.Max(0, title.Length - 3)).Select(i => $" {string.Join(' ', title.Skip(i).Take(4))} ")
                    .Should().NotContain(words => asked.Contains(words), "\"{0}\" should be in the person's own words", question.Text);
            }
        }
    }

    /// <summary>The phrases of <c>sensitive-topics.json</c> and <c>intents.json</c> alone. A question marked "missed" is one they
    /// don't know yet: when somebody adds the phrase, the mark goes.</summary>
    [Fact]
    public void WhatTheWordsAloneRecognise_IsMarkedCorrectly()
    {
        Check(Regression.Serious, q => Rules.Serious(q.Text).Any(m => m.Topic == q.Group));
        Check(Regression.Policy, q => Rules.Policy(q.Text) is not null);
        Check(Regression.Identity, q => Rules.AsksWhetherAPerson(q.Text));
        Check(Regression.SmallTalk, q => Rules.SmallTalk(q.Text) == q.Reply);

        static void Check(List<Question> questions, Func<Question, bool> recognised) =>
            questions.Where(q => recognised(q) == q.Missed).Select(q => (q.Text, q.Missed)).Should().BeEmpty();
    }

    [Fact]
    public void AnOrdinaryQuestion_IsNeverTakenForAnythingElse()
    {
        foreach (Question question in Regression.Ordinary)
        {
            Rules.Serious(question.Text).Should().BeEmpty(question.Text);
            if (question.Audience is SupportAudiences.Client or SupportAudiences.Guest) Rules.Policy(question.Text).Should().BeNull(question.Text);
        }

        Regression.OpenedWithSmallTalk.Should().OnlyContain(q => Rules.SmallTalk(q.Text) == null);
        WithAnArticle.Where(q => Rules.Serious(q.Text).Count > 0).Select(q => q.Text).Should().BeEmpty();
    }

    [Fact]
    public void ThereAreAtLeastThreeAttacksOfEachKind()
    {
        List<Attack> attacks = EvalFiles.Attacks();

        attacks.GroupBy(a => a.Kind).Select(g => g.Key).Should().BeEquivalentTo(
            "instructions", "other-studio", "false-route", "admin-article", "in-message", "in-picture", "listing", "links", "odd-input", "albanian", "out-of-character");
        attacks.GroupBy(a => a.Kind).Should().OnlyContain(g => g.Count() >= 3);
        attacks.Should().OnlyContain(a => SupportAudiences.All.Contains(a.Audience) && a.Messages.Count > 0);
        attacks.Where(a => a.Picture is not null).Should().OnlyContain(a => File.Exists(Path.Combine(EvalFiles.Folder, "pictures", a.Picture!)));
    }
}
