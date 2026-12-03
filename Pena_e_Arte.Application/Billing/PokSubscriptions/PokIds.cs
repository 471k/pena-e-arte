namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// POK merchant and object ids are shown, logged and stored in docs only as an 8-character prefix (Phi's rule,
/// 3 Dec 2026): enough to recognise one, never the whole value.
/// </summary>
public static class PokIds
{
    public const int PrefixLength = 8;

    public static string Prefix(string id) =>
        id.Length <= PrefixLength ? id : id[..PrefixLength] + "…";

    public static string? PrefixOrNull(string? id) => id is null ? null : Prefix(id);
}
