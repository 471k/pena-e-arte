namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// RUN17 (D2): encrypts the owner's personal number for <see cref="Entities.StudioBillingDetails"/> at rest. Data
/// Protection over the app's shared key ring, with a purpose of its own, so nothing else's protector can read it and
/// it can't read anything else's. The plain value never leaves the handler that wrote it or the admin invoice list.
/// </summary>
public interface IPersonalNumberProtector
{
    string Protect(string personalNumber);

    string Unprotect(string protectedPersonalNumber);
}
