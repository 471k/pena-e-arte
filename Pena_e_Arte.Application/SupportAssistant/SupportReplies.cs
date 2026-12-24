namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>The fixed replies' texts (Appendix B). A reply always says exactly what <c>replies.json</c> has.</summary>
public static class SupportReplies
{
    public const string Greeting = "greeting";
    public const string NoAnswer = "noAnswer";
    public const string Handoff = "handoff";
    public const string Error = "error";
    public const string Identity = "identity";
    public const string ShowMe = "showMe";
    public const string Escalate = "tier2Escalate";
    private const string StudioOffer = "studioOffer";

    /// <param name="offerStudio">Whether {StudioOffer} becomes the question about telling the studio.</param>
    public static string Text(ISupportContent content, string name, bool offerStudio = false) =>
        content.Replies[name]
            .Replace("{StudioOffer}", offerStudio ? content.Replies[StudioOffer] : string.Empty, StringComparison.Ordinal)
            .Replace("  ", " ", StringComparison.Ordinal)
            .Trim();
}
