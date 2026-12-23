using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Helpers;

/// <summary>The linker as the app builds it, and accounts for it to read from a substituted identity service.</summary>
internal static class ConfirmedAccounts
{
    public static ClientRecordLinker Linker(IAppDbContext db, IIdentityService identity, TimeProvider? clock = null) =>
        new(db, identity, clock ?? TimeProvider.System, NullLogger<ClientRecordLinker>.Instance);

    /// <summary>A client account: its email, whether that is confirmed, and the studios it belongs to.</summary>
    public static void HasClientAccount(
        this IIdentityService identity, Guid userId, string email, bool confirmed, params Guid[] studioIds)
    {
        identity.GetUserEmailAsync(userId, Arg.Any<CancellationToken>()).Returns(email);
        identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(userId);
        identity.IsEmailConfirmedAsync(userId, Arg.Any<CancellationToken>()).Returns(confirmed);
        identity.GetUserRolesAsync(userId, Arg.Any<CancellationToken>()).Returns(["client"]);
        identity.GetTenantIdsAsync(userId, Arg.Any<CancellationToken>()).Returns(studioIds);
    }
}
