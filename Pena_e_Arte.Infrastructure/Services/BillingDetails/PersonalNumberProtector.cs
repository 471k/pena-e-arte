using Microsoft.AspNetCore.DataProtection;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.BillingDetails;

/// <summary>
/// RUN17 (D2): the owner's personal number, encrypted at rest with Data Protection over the app's shared key ring
/// (DataProtectionExtensions: one ring for every replica, kept in the database), under a purpose of its own. No new
/// secret is provisioned. Data Protection keeps retired keys for reading, so a number saved before a key rotation
/// still reads. Known limit, on the board (PN-KEYRING): the ring itself is not encrypted with a key held outside the
/// database, so a full database copy would hold both the ciphertext and the key.
/// </summary>
public sealed class PersonalNumberProtector(IDataProtectionProvider provider) : IPersonalNumberProtector
{
    /// <summary>Changing this string makes every stored personal number unreadable. Never change it.</summary>
    public const string Purpose = "TattooOS.BillingDetails.PersonalNumber.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string personalNumber) => _protector.Protect(personalNumber);

    public string Unprotect(string protectedPersonalNumber) => _protector.Unprotect(protectedPersonalNumber);
}
