namespace Pena_e_Arte.Contracts.Responses;

/// <summary>How many accounts got their tries back. 0: nobody was left without one.</summary>
public record PolicyNoticeSentAgainResponse(int Accounts);
