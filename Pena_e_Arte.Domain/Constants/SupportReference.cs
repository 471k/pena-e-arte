namespace Pena_e_Arte.Domain.Constants;

/// <summary>What a support request is called in emails and on screen: "SR-" and the first eight characters of its id.
/// The frontend shows the same text (supportReference in feedback.types.ts); it names a request, it never opens one.</summary>
public static class SupportReference
{
    public static string For(Guid requestId) => $"SR-{requestId.ToString("N")[..8].ToUpperInvariant()}";
}
