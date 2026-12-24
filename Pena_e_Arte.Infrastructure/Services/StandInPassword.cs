using Microsoft.AspNetCore.Identity;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// A password hash nobody's password matches, made once per process with the app's own hasher from random text. Sign-in
/// checks the typed password against it when there is no account password to check, so that every answer takes the same
/// work. A singleton.
/// </summary>
public sealed class StandInPassword
{
    private string? _hash;

    public string Hash(IPasswordHasher<IdentityUser> hasher) =>
        LazyInitializer.EnsureInitialized(ref _hash, () => hasher.HashPassword(new IdentityUser(), $"{Guid.NewGuid():N}{Guid.NewGuid():N}"));
}
