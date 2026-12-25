namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// What a message is, decided by words alone and before anything is counted or sent: the serious groups, "are you a
/// person?", "let me talk to someone", yes, small talk. The phrases belong to Phi (<c>support-kb/config/</c>); this class
/// only compares them, by the rules in <see cref="SupportText"/>.
/// </summary>
public sealed class SupportRules
{
    /// <summary>The group that applies only to clients and visitors (P16).</summary>
    public const string PolicyTopic = "policy";

    /// <summary>Which serious group answers when a message matches several: the one that can't wait. "Bleeding a lot" and
    /// "I'll get a lawyer" in one message gets the emergency number.</summary>
    private static readonly string[] MostUrgentFirst = ["selfHarm", "emergency", "medical", "harassment", "legal"];

    private readonly IReadOnlyList<Topic> _serious;
    private readonly Topic? _policy;
    private readonly string[] _identity;
    private readonly HashSet<string> _identityWhole;
    private readonly string[] _handoff;
    private readonly HashSet<string> _handoffWhole;
    private readonly HashSet<string> _yes;
    private readonly Dictionary<string, string> _smallTalk = new(StringComparer.Ordinal);

    public SupportRules(ISupportContent content)
    {
        List<Topic> topics = content.Topics
            .Select(t => new Topic(t.Name, t.Reply, t.TeamOnly, Normalized(t.Phrases), Normalized(t.Except)))
            .ToList();
        _policy = topics.SingleOrDefault(t => t.Name == PolicyTopic);
        // A group with a name this list doesn't know still counts: it comes last instead of being forgotten.
        _serious = topics.Where(t => t.Name != PolicyTopic)
            .OrderBy(t => Array.IndexOf(MostUrgentFirst, t.Name) is int at and >= 0 ? at : MostUrgentFirst.Length)
            .ToList();

        _identity = Normalized(content.Intents.Identity.Phrases);
        _identityWhole = [.. Normalized(content.Intents.Identity.WholeMessagePhrases)];
        _handoff = Normalized(content.Intents.Handoff.Phrases);
        _handoffWhole = [.. Normalized(content.Intents.Handoff.WholeMessagePhrases)];
        _yes = [.. Normalized(content.Intents.Yes)];
        foreach (SupportSmallTalk group in content.Intents.SmallTalk)
            foreach (string phrase in Normalized(group.Phrases))
                _smallTalk.TryAdd(phrase, group.Reply);
    }

    /// <summary>The serious groups a message matches, the one that answers first. Empty for an ordinary message.</summary>
    public IReadOnlyList<SupportMatch> Serious(string message)
    {
        string text = SupportText.Normalize(message);
        return _serious.Where(t => t.Matches(text)).Select(t => new SupportMatch(t.Name, t.Reply)).ToList();
    }

    /// <summary>Harassment, self-harm or something legal: a request about it goes to the TattooOS team and never to the studio
    /// (P6), whoever was picked. One such group is enough, also when a more urgent one answers in the chat.</summary>
    public bool IsTeamOnly(string message)
    {
        string text = SupportText.Normalize(message);
        return _serious.Any(t => t.TeamOnly && t.Matches(text));
    }

    /// <summary>The same for a group stored with a chat's message. One the file no longer has counts as team only.</summary>
    public bool IsTeamOnlyTopic(string name) =>
        name != PolicyTopic && (_serious.FirstOrDefault(t => t.Name == name)?.TeamOnly ?? true);

    /// <summary>Refunds, deposits and age (P16). The caller decides whether it applies to this person.</summary>
    public SupportMatch? Policy(string message) =>
        _policy is not null && _policy.Matches(SupportText.Normalize(message)) ? new SupportMatch(_policy.Name, _policy.Reply) : null;

    /// <summary>The group the model named in place of an answer (<see cref="SupportPrompt.Groups"/>). Null when it isn't one, or
    /// when it is "policy" and doesn't apply to this person.</summary>
    public SupportMatch? Named(string? group, bool policyApplies)
    {
        Topic? topic = group == PolicyTopic ? policyApplies ? _policy : null : _serious.FirstOrDefault(t => t.Name == group);
        return topic is null ? null : new SupportMatch(topic.Name, topic.Reply);
    }

    public bool AsksWhetherAPerson(string message) => Matches(SupportText.Normalize(message), _identity, _identityWhole);

    public bool AsksForAPerson(string message) => Matches(SupportText.Normalize(message), _handoff, _handoffWhole);

    public bool IsYes(string message) => _yes.Contains(SupportText.Normalize(message));

    /// <summary>The name of the reply to a message that is nothing but small talk; null for everything else.</summary>
    public string? SmallTalk(string message) => _smallTalk.GetValueOrDefault(SupportText.Normalize(message));

    private static bool Matches(string text, string[] anywhere, HashSet<string> whole) =>
        whole.Contains(text) || Array.Exists(anywhere, phrase => SupportText.Contains(text, phrase));

    private static string[] Normalized(IEnumerable<string> phrases) =>
        phrases.Select(SupportText.Normalize).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

    private sealed record Topic(string Name, string Reply, bool TeamOnly, string[] Phrases, string[] Except)
    {
        public bool Matches(string text)
        {
            foreach (string phrase in Except) text = SupportText.Without(text, phrase);
            return Array.Exists(Phrases, phrase => SupportText.Contains(text, phrase));
        }
    }
}

public sealed record SupportMatch(string Topic, string Reply);
