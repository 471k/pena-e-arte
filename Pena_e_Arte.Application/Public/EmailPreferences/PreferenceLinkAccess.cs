using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Public.EmailPreferences;

/// <summary>
/// OPT2 (9 Dec 2026): what the three anonymous preference-link handlers share.
/// <para><b>Verification.</b> The token's signature is the only authorisation (no session). A token that doesn't
/// verify is a 400 (<see cref="PreferenceLinkInvalidException"/>), logged without anything from the token.</para>
/// <para><b>Tenant.</b> Taken from the verified token and set with <c>SetTenant</c> (the waitlist claim and guest
/// checkout precedent), so the Client read goes through the normal tenant filter: a token for one studio can never
/// reach a client of another, and no <c>IgnoreQueryFilters</c> is involved. The client id and studio id are also
/// both matched explicitly.</para>
/// </summary>
internal static class PreferenceLinkAccess
{
    /// <summary>The longest token the endpoints accept. A real one is about 150 characters.</summary>
    public const int MaxTokenLength = 512;

    public static ClientPreferenceLinkCheck Verify(IClientPreferenceLinkTokens tokens, string token, ILogger logger)
    {
        ClientPreferenceLinkCheck check = tokens.Read(token);
        if (check.Status == ClientPreferenceLinkStatus.Invalid)
        {
            logger.LogInformation("Preference link rejected: the signature did not verify");
            throw new PreferenceLinkInvalidException();
        }

        return check;
    }

    /// <summary>The token's client, read under the token's studio. Null when the client is gone (deleted).</summary>
    public static Task<Client?> FindClientAsync(
        IAppDbContext db, ICurrentTenant tenant, ClientPreferenceLinkCheck link, CancellationToken ct)
    {
        tenant.SetTenant(link.StudioId);
        return db.Clients.FirstOrDefaultAsync(c => c.Id == link.ClientId && c.StudioId == link.StudioId, ct);
    }

    /// <summary>The validators' shape check: present and not absurdly long. The handler verifies the signature, so a
    /// token with any byte changed is a 400 from the handler rather than a validation error.</summary>
    public static IRuleBuilderOptions<T, string> PreferenceLinkToken<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(MaxTokenLength);
}
