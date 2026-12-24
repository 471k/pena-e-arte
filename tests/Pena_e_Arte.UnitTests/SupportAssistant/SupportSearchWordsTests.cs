using FluentAssertions;
using Pena_e_Arte.Application.SupportAssistant;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>What a message becomes for the search, and which section fits it best. With the real articles' words.</summary>
public class SupportSearchWordsTests
{
    private static readonly IReadOnlyList<IReadOnlyList<string>> Synonyms =
        Kb.Synonyms.Select(g => (IReadOnlyList<string>)g.Select(SupportText.Normalize).ToList()).ToList();

    private static IReadOnlyList<SupportSubject> SubjectsOf(string message) => SupportQuestion.Subjects(message, Synonyms, Kb.Vocabulary);

    [Theory]
    [InlineData("apointment", "appointment")] // a letter missing
    [InlineData("depositt", "deposit")] // one too many
    [InlineData("curency", "currency")]
    [InlineData("desing", "design")] // two swapped
    [InlineData("chnage", "change")]
    [InlineData("subscribtion", "subscription")]
    [InlineData("appointment", "appointment")]
    [InlineData("appointments", "appointments")]
    [InlineData("tattooist", "tattooist")] // only a synonym knows it
    [InlineData("portugal", "portugal")] // close to nothing
    [InlineData("hte", "hte")] // too short to guess
    [InlineData("abc123x", "abc123x")]
    public void ATypingMistake_BecomesTheWordThatWasMeant(string typed, string meant) => Kb.Vocabulary.Correct(typed).Should().Be(meant);

    [Fact]
    public void AMessageFullOfNonsense_IsNotComparedWordByWord()
    {
        // Ten corrections at most: the eleventh wrong word stays as it is.
        string[] typed = [.. Enumerable.Range(0, 10).Select(i => $"qzx{(char)('a' + i)}vv"), "apointment"];
        SubjectsOf(string.Join(' ', typed)).SelectMany(s => s.Words).Should().Contain("apointment").And.NotContain("appointment");
    }

    [Fact]
    public void ASubject_IsAWordWithItsForms_AndTheWordsThatMeanTheSame()
    {
        SupportSubject subject = SubjectsOf("How do I CANCEL?").Should().ContainSingle().Subject;
        subject.Words.Should().Contain("cancel").And.NotContain("how");
        subject.Synonyms.Should().Contain("cancellation").And.NotContain("off", "a term of several words isn't taken apart");
    }

    [Fact]
    public void ATermOfSeveralWords_IsOneSubject()
    {
        SupportSubject subject = SubjectsOf("can i take time off").Single(s => s.Words.Contains("time"));
        subject.Synonyms.Should().Contain(["holiday", "vacation"]);
        SubjectsOf("time off").Should().ContainSingle();
    }

    [Theory]
    [InlineData("")]
    [InlineData("how do i do that")]
    [InlineData("?!* +-~\"")]
    public void NothingToSearchFor_GivesNoSubject(string message) => SubjectsOf(message).Should().BeEmpty();

    [Fact]
    public void NothingInAMessage_IsAnOperatorOfTheSearch() =>
        SubjectsOf("+refund* -(deposit) \"card\" @3 ~cash <pay>").SelectMany(s => s.All)
            .Should().OnlyContain(w => w.All(char.IsLetterOrDigit)).And.Contain("refund");

    [Fact]
    public void TheArticleAboutIt_BeatsTheOneThatRepeatsTheWord()
    {
        SupportSection about = Section("Refund a client", text: "Open the payment and click Refund.");
        SupportSection repeats = Section("Reports", text: string.Join(' ', Enumerable.Repeat("Each refund stands in its month.", 15)));
        IReadOnlyList<SupportSubject> subjects = SubjectsOf("refund a client");

        SupportFit fit = SupportRelevance.Of(about, subjects, Kb.Vocabulary);
        SupportFit other = SupportRelevance.Of(repeats, subjects, Kb.Vocabulary);

        fit.Score.Should().BeGreaterThan(other.Score);
        fit.Share.Should().BeApproximately(1, 0.001);
        other.Share.Should().BeInRange(0.01, 0.99);
    }

    [Fact]
    public void AWordNoArticleKnows_LowersTheShare() =>
        SupportRelevance.Of(Section("Your tattoos", text: "Your tattoo history."), SubjectsOf("tattoo unicorns"), Kb.Vocabulary)
            .Share.Should().BeLessThan(0.5);
}
