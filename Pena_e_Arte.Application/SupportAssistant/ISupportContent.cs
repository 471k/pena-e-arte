namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>What <c>support-kb/config/</c> says, as it was when the API was built. Only a person changes those files.</summary>
public interface ISupportContent
{
    /// <summary>The fixed replies by name (<c>replies.json</c>), {ProductName} already filled in.</summary>
    IReadOnlyDictionary<string, string> Replies { get; }
    SupportIntents Intents { get; }
    IReadOnlyList<SupportTopic> Topics { get; }

    /// <summary>Groups of words that mean the same to a person who asks (<c>synonyms.json</c>).</summary>
    IReadOnlyList<IReadOnlyList<string>> Synonyms { get; }

    /// <summary>The words of all published articles.</summary>
    SupportVocabulary Vocabulary { get; }
    IReadOnlyList<string> BlockedWords { get; }

    /// <summary><c>voice.md</c>, the whole of it.</summary>
    string Voice { get; }
}

/// <summary><c>intents.json</c>: messages that never need the model.</summary>
public sealed record SupportIntents(
    SupportPhraseGroup Identity, SupportPhraseGroup Handoff, IReadOnlyList<string> Yes, IReadOnlyList<SupportSmallTalk> SmallTalk);

/// <param name="Phrases">Match anywhere in a message, on word boundaries.</param>
/// <param name="WholeMessagePhrases">Match only when they are the whole message.</param>
public sealed record SupportPhraseGroup(IReadOnlyList<string> Phrases, IReadOnlyList<string> WholeMessagePhrases);

public sealed record SupportSmallTalk(string Reply, IReadOnlyList<string> Phrases);

/// <summary>One group of <c>sensitive-topics.json</c>.</summary>
/// <param name="TeamOnly">A request about it never goes to the studio (run 17).</param>
/// <param name="Except">Taken out of the message before this group is checked.</param>
public sealed record SupportTopic(string Name, string Reply, bool TeamOnly, IReadOnlyList<string> Phrases, IReadOnlyList<string> Except);
