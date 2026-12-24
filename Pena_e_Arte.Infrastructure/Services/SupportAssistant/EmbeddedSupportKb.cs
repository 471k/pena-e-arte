using System.Reflection;
using System.Text.Json;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary>
/// <c>support-kb/</c> as it was when this API was built: the files are embedded in the assembly
/// (<c>Pena_e_Arte.Infrastructure.csproj</c>), so the text the assistant answers from always belongs to the version of the
/// app that is running.
/// </summary>
public sealed class EmbeddedSupportKb : ISupportContent
{
    private const string Root = "support-kb/";
    private const string ProductName = "TattooOS";

    private static readonly Assembly Assembly = typeof(EmbeddedSupportKb).Assembly;

    /// <summary>Path in the repository (with / on every system) to the resource's own name.</summary>
    private static readonly IReadOnlyDictionary<string, string> Files = Assembly.GetManifestResourceNames()
        .Select(name => (Path: name.Replace('\\', '/'), Name: name))
        .Where(file => file.Path.StartsWith(Root, StringComparison.Ordinal))
        .ToDictionary(file => file.Path[Root.Length..], file => file.Name, StringComparer.Ordinal);

    public EmbeddedSupportKb()
    {
        Replies = ReadJson<Dictionary<string, string>>("config/replies.json")
            .ToDictionary(r => r.Key, r => r.Value.Replace("{ProductName}", ProductName, StringComparison.Ordinal), StringComparer.Ordinal);

        IntentsFile intents = ReadJson<IntentsFile>("config/intents.json");
        Intents = new SupportIntents(
            new SupportPhraseGroup(intents.Identity.Phrases, intents.Identity.WholeMessagePhrases ?? []),
            new SupportPhraseGroup(intents.Handoff.Phrases, intents.Handoff.WholeMessagePhrases ?? []),
            intents.Yes.Phrases,
            intents.SmallTalk.Groups.Select(g => new SupportSmallTalk(g.Reply, g.Phrases)).ToList());

        Topics = ReadJson<Dictionary<string, TopicFile>>("config/sensitive-topics.json")
            .Select(t => new SupportTopic(t.Key, t.Value.Reply, t.Value.TeamOnly, [.. t.Value.En, .. t.Value.Sq], t.Value.Except ?? []))
            .ToList();

        Synonyms = ReadJson<List<List<string>>>("config/synonyms.json");
        Vocabulary = new SupportVocabulary(
            ReadArticles().Select(f => SupportArticleFile.Parse(f.Path, f.Text))
                .Where(a => a.Status == SupportArticle.Published)
                .SelectMany(a => a.Sections.Select(s => SupportRelevance.WordsOf(a.Title, s.Heading, s.Blocks, string.Join(", ", a.Keywords)))),
            Synonyms);
        BlockedWords = ReadJson<List<string>>("config/blocked-words.json");
        Voice = Read("config/voice.md");
    }

    public IReadOnlyDictionary<string, string> Replies { get; }
    public SupportIntents Intents { get; }
    public IReadOnlyList<SupportTopic> Topics { get; }
    public IReadOnlyList<IReadOnlyList<string>> Synonyms { get; }
    public SupportVocabulary Vocabulary { get; }
    public IReadOnlyList<string> BlockedWords { get; }
    public string Voice { get; }

    /// <summary>Every article and FAQ: its path and its text, with \n between lines.</summary>
    public static IReadOnlyList<(string Path, string Text)> ReadArticles() =>
        Files.Keys.Where(path => path.StartsWith("en/", StringComparison.Ordinal) && path.EndsWith(".md", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(path => (path, Read(path)))
            .ToList();

    private static string Read(string path)
    {
        using Stream stream = (Files.TryGetValue(path, out string? name) ? Assembly.GetManifestResourceStream(name) : null)
            ?? throw new InvalidOperationException($"support-kb/{path} isn't embedded in this build.");
        using StreamReader reader = new(stream);
        // A checkout on Windows can have \r\n; the text and its hash must not depend on it.
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static T ReadJson<T>(string path) =>
        JsonSerializer.Deserialize<T>(Read(path), JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException($"support-kb/{path} is empty.");

    private sealed record IntentsFile(PhraseFile Identity, PhraseFile Handoff, PhraseFile Yes, SmallTalkFile SmallTalk);

    private sealed record PhraseFile(List<string> Phrases, List<string>? WholeMessagePhrases);

    private sealed record SmallTalkFile(List<SmallTalkGroupFile> Groups);

    private sealed record SmallTalkGroupFile(string Reply, List<string> Phrases);

    private sealed record TopicFile(string Reply, bool TeamOnly, List<string> En, List<string> Sq, List<string>? Except);
}
