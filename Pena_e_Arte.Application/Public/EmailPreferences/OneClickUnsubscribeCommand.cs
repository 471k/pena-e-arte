using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Public.EmailPreferences;

/// <summary>
/// OPT2: the RFC 8058 one-click unsubscribe (<c>POST /api/v1/public/unsubscribe/{token}</c>) named in every campaign
/// email's <c>List-Unsubscribe</c> header. Mailbox providers (Gmail, Yahoo) call it from their own servers when the
/// reader clicks their Unsubscribe button. Turns campaign emails off (<c>Client.MarketingOptIn = false</c>) for the
/// token's client at the token's studio and does nothing else. Idempotent: a second call finds it off and succeeds.
/// <para><b>An expired link still unsubscribes.</b> Its signature proves it came from an email we sent, and the only
/// thing it can do is stop campaign email. A reader pressing Unsubscribe on an old email must not keep getting
/// campaigns. It can never turn anything on, and returns no data either way.</para>
/// <para>A client that is gone (deleted) is a quiet success too, so the endpoint can't be used to learn anything.</para>
/// </summary>
public record OneClickUnsubscribeCommand(string Token) : IRequest;

public class OneClickUnsubscribeHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IClientPreferenceLinkTokens tokens,
    TimeProvider clock,
    ILogger<OneClickUnsubscribeHandler> logger)
    : IRequestHandler<OneClickUnsubscribeCommand>
{
    public async Task Handle(OneClickUnsubscribeCommand command, CancellationToken ct)
    {
        ClientPreferenceLinkCheck link = PreferenceLinkAccess.Verify(tokens, command.Token, logger);

        Client? client = await PreferenceLinkAccess.FindClientAsync(db, tenant, link, ct);
        if (client is null)
        {
            logger.LogInformation(
                "One-click unsubscribe for client {ClientId} at studio {StudioId}: client not found, nothing to do",
                link.ClientId, link.StudioId);
            return;
        }

        if (client.MarketingOptIn)
        {
            client.MarketingOptIn = false;
            client.UpdatedAt = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation(
            "One-click unsubscribe: campaign emails off for client {ClientId} at studio {StudioId}",
            client.Id, link.StudioId);
    }
}

public class OneClickUnsubscribeValidator : AbstractValidator<OneClickUnsubscribeCommand>
{
    public OneClickUnsubscribeValidator()
    {
        RuleFor(x => x.Token).PreferenceLinkToken();
    }
}
