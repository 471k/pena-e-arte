namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>What a message asks about, for the search: its subjects, without the words that say nothing.</summary>
public static class SupportQuestion
{
    /// <summary>More wrong words than this aren't typing mistakes, and each one is compared with many others.</summary>
    private const int MaxCorrections = 10;

    /// <summary>Words that say nothing about the subject. MySQL has its own short list; these are the ones it leaves in.
    /// Compared without apostrophes, like everything here.</summary>
    private static readonly HashSet<string> Empty = new(StringComparer.Ordinal)
    {
        "a", "about", "all", "also", "am", "an", "and", "any", "are", "as", "at", "be", "been", "but", "by", "can", "cant",
        "could", "couldnt", "did", "didnt", "do", "does", "doesnt", "dont", "for", "from", "get", "give", "go", "got", "had",
        "has", "hasnt", "have", "havent", "hello", "help", "here", "hey", "hi", "how", "i", "if", "im", "in", "is", "isnt", "it",
        "its", "ive", "just", "let", "like", "me", "my", "need", "no", "not", "now", "of", "ok", "okay", "on", "one", "or", "our",
        "out", "please", "pls", "should", "so", "some", "tell", "than", "thanks", "that", "the", "their", "them", "then", "there",
        "they", "this", "to", "too", "us", "want", "was", "wasnt", "we", "were", "what", "whats", "when", "where", "which", "who",
        "why", "will", "with", "wont", "would", "yes", "you", "your",
    };

    /// <summary>The words that carry the question: 3 letters or more and not on the list above.</summary>
    public static IReadOnlyList<string> RealWords(string message) =>
        SupportText.Words(SupportText.Normalize(message)).Where(w => w.Length >= 3 && !Empty.Contains(w)).ToList();

    /// <summary>
    /// One entry for each thing the message names: a word in its forms with the words that mean the same, or a whole term
    /// ("time off") with its group. A word that no article knows is corrected first. Letters and digits only, so nothing in
    /// it can be an operator of the full-text search.
    /// </summary>
    /// <param name="synonyms">The groups, each term normalized.</param>
    public static IReadOnlyList<SupportSubject> Subjects(
        string message, IReadOnlyList<IReadOnlyList<string>> synonyms, SupportVocabulary vocabulary)
    {
        int corrections = 0;
        List<string> words = SupportText.Words(SupportText.Normalize(message))
            .Select(w => !Empty.Contains(w) && vocabulary.CanBeCorrected(w) && corrections++ < MaxCorrections ? vocabulary.Correct(w) : w)
            .ToList();
        string text = string.Join(' ', words);

        List<SupportSubject> subjects = [];
        HashSet<string> named = new(StringComparer.Ordinal);
        foreach (IReadOnlyList<string> group in synonyms)
        {
            string? term = group.FirstOrDefault(t =>
                t.Contains(' ') && (SupportText.Contains(text, t) || SupportText.Contains(text, t + "s")));
            if (term is null) continue;
            List<string> own = SupportText.Words(term).Where(w => !Empty.Contains(w)).ToList();
            named.UnionWith(own);
            subjects.Add(new SupportSubject(FormsOf(own), FormsOf(SingleWords(group))));
        }

        foreach (string word in words.Distinct(StringComparer.Ordinal).Where(w => w.Length >= 2 && !Empty.Contains(w) && !named.Contains(w)))
        {
            HashSet<string> forms = FormsOf([word]);
            subjects.Add(new SupportSubject(forms, FormsOf(synonyms.Where(group => group.Any(forms.Contains)).SelectMany(SingleWords))));
        }

        return subjects;
    }

    /// <summary>"down payment" isn't taken apart: "payment" alone means something else than "deposit".</summary>
    private static IEnumerable<string> SingleWords(IReadOnlyList<string> group) => group.Where(term => !term.Contains(' '));

    private static HashSet<string> FormsOf(IEnumerable<string> words) => words.SelectMany(SupportVocabulary.Forms).ToHashSet(StringComparer.Ordinal);
}

/// <param name="Words">What was typed, in its forms.</param>
/// <param name="Synonyms">Other words for it. They count a little less.</param>
public sealed record SupportSubject(IReadOnlySet<string> Words, IReadOnlySet<string> Synonyms)
{
    public IEnumerable<string> All => Words.Concat(Synonyms);
}
