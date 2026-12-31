namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>AUTH-SECOND-STEP: encrypts the key of somebody's authenticator app at rest, as
/// <see cref="IPersonalNumberProtector"/> does for a personal number, under a purpose of its own.</summary>
public interface IAppKeyProtector
{
    string Protect(byte[] key);

    byte[] Unprotect(string protectedKey);
}
