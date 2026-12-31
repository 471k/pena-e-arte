using Microsoft.AspNetCore.DataProtection;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.TwoStep;

/// <summary>AUTH-SECOND-STEP: the authenticator app's key, encrypted at rest over the app's shared key ring, like
/// <see cref="BillingDetails.PersonalNumberProtector"/>. <see cref="DataProtection.KeyRingRotation"/> knows both.</summary>
public sealed class AppKeyProtector(IDataProtectionProvider provider) : IAppKeyProtector
{
    /// <summary>Changing this string makes every stored app key unreadable, and those people need a recovery code.
    /// Never change it.</summary>
    public const string Purpose = "TattooOS.TwoStepSignIn.AppKey.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(byte[] key) => _protector.Protect(Convert.ToBase64String(key));

    public byte[] Unprotect(string protectedKey) => Convert.FromBase64String(_protector.Unprotect(protectedKey));
}
