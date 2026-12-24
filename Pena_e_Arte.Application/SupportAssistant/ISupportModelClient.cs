namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>Asks the model one question. It never throws for a failed call: <see cref="SupportModelReply.Arrived"/> says
/// whether there is something to pay for.</summary>
public interface ISupportModelClient
{
    Task<SupportModelReply> AskAsync(string system, string user);
}

/// <param name="Arrived">The provider answered. It is paid for, whatever is in it.</param>
/// <param name="Text">What it wrote; null when it stopped early or declined.</param>
public sealed record SupportModelReply(bool Arrived, string? Text, SupportTokens Tokens)
{
    public static readonly SupportModelReply Failed = new(false, null, SupportTokens.None);
}
