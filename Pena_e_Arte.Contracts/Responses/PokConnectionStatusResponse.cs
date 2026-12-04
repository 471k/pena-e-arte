namespace Pena_e_Arte.Contracts.Responses;

/// <summary>Never carries keyId/keySecret — only whether a connection exists and its merchantId
/// (a routing value, not a secret), for the owner-facing "Connect POK" settings card. When connected, it also says what
/// "Disconnect POK" would affect (counts only, all 0 when not connected): card payments still in progress (which
/// block it), paid card payments POK can still refund, and saved client cards that would be removed.</summary>
public record PokConnectionStatusResponse(
    bool Connected,
    string? MerchantId,
    int PaymentsInProgress = 0,
    int RefundableCardPayments = 0,
    int SavedClientCards = 0);
