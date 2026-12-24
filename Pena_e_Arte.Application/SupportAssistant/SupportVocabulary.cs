namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// Every word of the articles and how many sections it stands in. Says how much a word tells ("studio" hardly anything,
/// "currency" a lot) and which word someone meant who typed "apointment".
/// </summary>
public sealed class SupportVocabulary
{
    private const int ShortestCorrected = 5;
    private const int LongWord = 8;

    private readonly Dictionary<string, int> _sectionsWith = new(StringComparer.Ordinal);
    private readonly ILookup<char, string> _byFirstLetter;
    private readonly int _sections;

    /// <param name="sections">The words of each section, see <see cref="SupportRelevance.WordsOf"/>.</param>
    /// <param name="synonyms">Known too, so that "tattooist" isn't corrected into "tattoos".</param>
    public SupportVocabulary(IEnumerable<IReadOnlyList<string>> sections, IEnumerable<IReadOnlyList<string>> synonyms)
    {
        int words = 0;
        foreach (IReadOnlyList<string> section in sections)
        {
            _sections++;
            words += section.Count;
            foreach (string word in section.Distinct(StringComparer.Ordinal))
                _sectionsWith[word] = _sectionsWith.GetValueOrDefault(word) + 1;
        }

        AverageWords = _sections == 0 ? 1 : (double)words / _sections;
        foreach (string word in synonyms.SelectMany(group => group).SelectMany(term => SupportText.Words(SupportText.Normalize(term))))
            _sectionsWith.TryAdd(word, 0);
        _byFirstLetter = _sectionsWith.Keys.Where(w => w.Length >= 4).ToLookup(w => w[0]);
    }

    /// <summary>The average length of a section, in words.</summary>
    public double AverageWords { get; }

    /// <summary>How much a word tells: the rarer in the articles, the more. A word no article has tells the most.</summary>
    public double WeightOf(string word)
    {
        int with = _sectionsWith.GetValueOrDefault(word);
        return Math.Log(1 + (_sections - with + 0.5) / (with + 0.5));
    }

    public bool IsInArticles(string word) => _sectionsWith.GetValueOrDefault(word) > 0;

    /// <summary>The word itself if it is known in any form. Otherwise the closest known one with the same first letter: one
    /// letter wrong, missing, too many or swapped with its neighbour, two in a long word. Otherwise the word itself.</summary>
    public string Correct(string word)
    {
        if (!CanBeCorrected(word)) return word;

        int allowed = word.Length < LongWord ? 1 : 2;
        return _byFirstLetter[word[0]]
            .Where(known => Math.Abs(known.Length - word.Length) <= allowed)
            .Select(known => (Word: known, Steps: Distance(word, known)))
            .Where(x => x.Steps <= allowed)
            .OrderBy(x => x.Steps).ThenByDescending(x => _sectionsWith[x.Word]).ThenBy(x => x.Word, StringComparer.Ordinal)
            .Select(x => x.Word)
            .FirstOrDefault(word);
    }

    public bool CanBeCorrected(string word) =>
        word.Length >= ShortestCorrected && !word.Any(char.IsDigit) && !Forms(word).Any(_sectionsWith.ContainsKey);

    /// <summary>A word and its near forms. The index holds words as they are written, so "cancelling" would miss "cancel"
    /// and "forms" would miss "form". A form that isn't a word finds nothing and does no harm.</summary>
    public static IEnumerable<string> Forms(string word)
    {
        yield return word;
        if (word.Length < 4 || char.IsDigit(word[^1])) yield break;
        if (word.EndsWith("ies", StringComparison.Ordinal)) yield return word[..^3] + "y";
        else if (word.EndsWith("ing", StringComparison.Ordinal) && word.Length > 5)
        {
            yield return word[..^3];
            yield return word[..^3] + "e";
            if (word[^4] == word[^5]) yield return word[..^4]; // cancelling, submitting
        }
        else if (word.EndsWith("ed", StringComparison.Ordinal) && word.Length > 4)
        {
            yield return word[..^2];
            yield return word[..^1];
            if (word[^3] == word[^4]) yield return word[..^3];
        }
        else if (word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)) yield return word[..^1];
        else if (word.EndsWith('y')) yield return word[..^1] + "ies";
        else yield return word + "s";
    }

    /// <summary>Letters to change, add, leave out or swap with their neighbour to get from one word to the other.</summary>
    private static int Distance(string a, string b)
    {
        int[,] steps = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) steps[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) steps[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int best = Math.Min(Math.Min(steps[i - 1, j], steps[i, j - 1]) + 1, steps[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) best = Math.Min(best, steps[i - 2, j - 2] + 1);
                steps[i, j] = best;
            }

        return steps[a.Length, b.Length];
    }
}
