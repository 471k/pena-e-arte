using System.Text.Json;
using FluentAssertions;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Constants;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>What the model is told, and that it, the code and <c>support-kb/config</c> mean the same groups. How well the model
/// keeps to it is measured by tests/Pena_e_Arte.SupportEval.</summary>
public class SupportPromptTests
{
    [Fact]
    public void TheGroups_AreTheOnesInTheFile() =>
        SupportPrompt.Groups.Should().BeEquivalentTo(Kb.Topics.Select(t => t.Name));

    [Fact]
    public void TheOutcomesOfTheSchema_AreTheOnesTheCodeKnows_AndEachIsExplained()
    {
        using JsonDocument schema = JsonDocument.Parse(SupportPrompt.AnswerSchema);
        List<string?> outcomes = [.. schema.RootElement.GetProperty("properties").GetProperty("outcome").GetProperty("enum").EnumerateArray().Select(e => e.GetString())];

        outcomes.Should().BeEquivalentTo(
            [SupportOutcomes.Answered, SupportOutcomes.NoAnswer, SupportOutcomes.Escalated, SupportPrompt.AsksWhoAnswers, .. SupportPrompt.Groups]);
        string rules = SupportPrompt.System(Kb);
        outcomes.Where(o => o != SupportOutcomes.Answered).Should().OnlyContain(o => rules.Contains($"\"{o}\""));
    }

    /// <summary>With "bold" and "link" on every piece, seven steps were cut off at the longest answer allowed.</summary>
    [Fact]
    public void OnlyTheTextOfASpan_IsRequired()
    {
        using JsonDocument schema = JsonDocument.Parse(SupportPrompt.AnswerSchema);
        JsonElement span = schema.RootElement.GetProperty("properties").GetProperty("blocks").GetProperty("items")
            .GetProperty("properties").GetProperty("items").GetProperty("items").GetProperty("items");

        span.GetProperty("required").EnumerateArray().Select(e => e.GetString()).Should().Equal("text");
        span.GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void AnAdmin_IsTold_WhichSectionsAreAboutTheirOwnPages_AndNobodyElseIs()
    {
        SupportSection own = Section("All studios", "/platform/studios") with { IsForAdmin = true };
        SupportSection studio = Section("Your studio's plan", "/billing");

        string admin = SupportPrompt.User([own, studio], [SupportAudiences.Admin], null, [], "which studios are on a trial");
        string owner = SupportPrompt.User([own, studio], [SupportAudiences.Owner], null, [], "which studios are on a trial");

        admin.Should().Contain("article=\"All studios\" part=\"Steps\" for=\"admin\"").And.Contain("article=\"Your studio's plan\" part=\"Steps\" route");
        owner.Should().NotContain("for=\"admin\"");
    }
}
