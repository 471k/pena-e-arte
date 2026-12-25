using System.Text.Json;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>An answer that passed <see cref="SupportAnswerCheck"/>: safe to show as it is.</summary>
public sealed record SupportCheckedAnswer(
    string Outcome, IReadOnlyList<SupportBlock> Blocks, IReadOnlyList<SupportSection> Cited, string? SuggestedRoute, string? SuggestedTarget);

/// <summary>
/// Nothing the model writes is trusted. An answer that isn't in the agreed shape, names a source it wasn't given, swears
/// or claims to be human is thrown away whole; a link or a page that doesn't come from a cited article is taken off and
/// its words stay.
/// </summary>
public static class SupportAnswerCheck
{
    /// <summary>Compared like every other phrase: whole words, no apostrophes.</summary>
    private static readonly string[] ClaimsToBeHuman =
    [
        "im a person", "i am a person", "im a real person", "i am a real person", "im human", "i am human", "im a human",
        "i am a human", "im a real human", "i am a real human", "im not a bot", "i am not a bot", "im not a robot",
        "i am not a robot", "im not an ai", "i am not an ai", "as a human", "when i got my",
    ];

    private static readonly HashSet<string> Kinds = [SupportBlocks.Paragraph, SupportBlocks.Bullets, SupportBlocks.Steps];

    /// <returns>The checked answer, or null when it can't be used.</returns>
    public static SupportCheckedAnswer? Read(string? json, IReadOnlyList<SupportSection> supplied, IReadOnlyList<string> blockedWords)
    {
        Answer? answer = Parse(json);
        if (answer?.Outcome is not string outcome) return null;
        // Everything but "answered" is a fixed reply: whatever text came with it isn't shown.
        if (outcome is SupportOutcomes.NoAnswer or SupportOutcomes.Escalated or SupportPrompt.AsksWhoAnswers || SupportPrompt.Groups.Contains(outcome))
            return new SupportCheckedAnswer(outcome, [], [], null, null);
        if (outcome != SupportOutcomes.Answered) return null;

        List<SupportSection> cited = [];
        foreach (string? id in answer.CitedSectionIds ?? [])
        {
            int index = Enumerable.Range(0, supplied.Count).FirstOrDefault(i => SupportPrompt.IdOf(i) == id, -1);
            if (index < 0) return null;
            if (!cited.Contains(supplied[index])) cited.Add(supplied[index]);
        }

        // An answer about the app without a source is a guess (D1).
        if (cited.Count == 0) return null;

        HashSet<string> pages = cited.Select(s => s.PageToShow).OfType<string>().ToHashSet(StringComparer.Ordinal);
        HashSet<string> addresses = cited.SelectMany(s => s.Blocks).SelectMany(b => b.Items).SelectMany(spans => spans)
            .Select(span => span.Link).OfType<string>().Where(SupportBlocks.IsHttps).ToHashSet(StringComparer.Ordinal);

        List<SupportBlock> blocks = [];
        foreach (Block? block in answer.Blocks ?? [])
        {
            if (block?.Kind is null || !Kinds.Contains(block.Kind)) return null;
            List<IReadOnlyList<SupportSpan>> items = (block.Items ?? [])
                .Select(item => (IReadOnlyList<SupportSpan>)(item ?? [])
                    .Where(span => !string.IsNullOrEmpty(span?.Text))
                    .Select(span => new SupportSpan(
                        span!.Text!, span.Bold, span.Link is not null && (pages.Contains(span.Link) || addresses.Contains(span.Link)) ? span.Link : null))
                    .ToList())
                .Where(item => item.Any(span => !string.IsNullOrWhiteSpace(span.Text)))
                .ToList();
            if (items.Count == 0) continue;
            // A paragraph is one item. Several are several paragraphs.
            if (block.Kind == SupportBlocks.Paragraph) blocks.AddRange(items.Select(item => new SupportBlock(SupportBlocks.Paragraph, [item])));
            else blocks.Add(new SupportBlock(block.Kind, items));
        }

        if (blocks.Count == 0) return null;

        string text = SupportText.Normalize(SupportBlocks.ToText(blocks));
        if (ClaimsToBeHuman.Any(phrase => SupportText.Contains(text, phrase))) return null;
        if (blockedWords.Any(word => SupportText.Contains(text, SupportText.Normalize(word)))) return null;

        string? route = answer.SuggestedRoute is not null && pages.Contains(answer.SuggestedRoute) ? answer.SuggestedRoute : null;
        // The thing to point at has to belong to the page that opens.
        string? target = route is not null && cited.Any(s => s.PageToShow == route && s.Targets.Contains(answer.SuggestedTarget ?? string.Empty))
            ? answer.SuggestedTarget
            : null;
        return new SupportCheckedAnswer(SupportOutcomes.Answered, blocks, cited, route, target);
    }

    private static Answer? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<Answer>(json, SupportBlocks.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Everything can be missing: it was written by a model.
    private sealed record Answer(
        List<string?>? CitedSectionIds, string? Outcome, List<Block?>? Blocks, string? SuggestedRoute, string? SuggestedTarget);

    private sealed record Block(string? Kind, List<List<Span?>?>? Items);

    private sealed record Span(string? Text, bool Bold, string? Link);
}
