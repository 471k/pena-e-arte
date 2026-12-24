using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// How well a section fits a question (BM25, for each subject of the question). MySQL's own score adds up every occurrence
/// of every word, so a long article that says "payment" ten times beats the one that is called "Refund a payment". Here a
/// subject counts once, however many of its words are there; repeating a word counts less and less, a long text counts
/// less, and a word in the title or the keywords counts more.
/// </summary>
public static class SupportRelevance
{
    // The usual values of BM25. Others moved the result by one or two questions in a hundred.
    private const double Repetition = 1.2;
    private const double Length = 0.75;
    private const double InTitle = 2;
    private const double InKeywords = 1;
    private const double AsSynonym = 0.75;

    /// <summary>All words of a section, the way <see cref="SupportVocabulary"/> counts them.</summary>
    public static IReadOnlyList<string> WordsOf(string title, string heading, IReadOnlyList<SupportBlock> blocks, string keywords) =>
        WordsIn($"{title} {heading} {SupportBlocks.ToText(blocks)} {keywords}");

    public static SupportFit Of(SupportSection section, IReadOnlyList<SupportSubject> subjects, SupportVocabulary vocabulary)
    {
        IReadOnlyList<string> words = WordsOf(section.Title, section.Heading, section.Blocks, section.Keywords);
        Dictionary<string, int> times = words.GroupBy(w => w, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        HashSet<string> title = [.. WordsIn(section.Title)];
        HashSet<string> keywords = [.. WordsIn(section.Keywords)];
        double length = Repetition * (1 - Length + Length * words.Count / vocabulary.AverageWords);

        double score = 0, answered = 0, asked = 0;
        foreach (SupportSubject subject in subjects)
        {
            double own = Best(subject.Words), other = Best(subject.Synonyms) * AsSynonym;
            // A word that stands in no article at all is the most telling one: it says that the question is about something else.
            double weight = subject.Words.Where(vocabulary.IsInArticles).DefaultIfEmpty(string.Empty).Max(vocabulary.WeightOf);
            score += Math.Max(own, other);
            asked += weight;
            answered += own > 0 ? weight : other > 0 ? weight * AsSynonym : 0;
        }

        double share = asked == 0 ? 0 : answered / asked;
        return new SupportFit(score * share, share);

        double Best(IReadOnlySet<string> candidates) => candidates
            .Where(times.ContainsKey)
            .Select(w => vocabulary.WeightOf(w) * (times[w] * (Repetition + 1) / (times[w] + length)
                + (title.Contains(w) ? InTitle : 0) + (keywords.Contains(w) ? InKeywords : 0)))
            .DefaultIfEmpty(0).Max();
    }

    /// <summary>Words of one letter are list numbers and leftovers.</summary>
    private static List<string> WordsIn(string text) => SupportText.Words(SupportText.Normalize(text)).Where(w => w.Length > 1).ToList();
}

/// <param name="Score">For the order among sections.</param>
/// <param name="Share">How much of the question the section speaks about, from 0 to 1. A rare word weighs more.</param>
public readonly record struct SupportFit(double Score, double Share);
