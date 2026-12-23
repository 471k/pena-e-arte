namespace Pena_e_Arte.Contracts.Responses;

/// <param name="Url">A signed link that stops working after a while; reading the messages again gives a new one.</param>
public record ChatMessagePhotoResponse(Guid Id, string Url, int Width, int Height);
