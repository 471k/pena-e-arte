using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Services.DataProtection;

/// <summary>How the key ring is kept on this host, decided once at startup.</summary>
public enum KeyRingEncryptionMode
{
    /// <summary>New keys are encrypted with DataProtection:KeyEncryptionKey.</summary>
    Encrypted,
    /// <summary>Development or tests: no key configured, keys stored as Data Protection writes them.</summary>
    NotConfigured,
    /// <summary>A Production/Staging host explicitly allowed to start without the key (staged rollout).</summary>
    AllowedUnencrypted,
}

/// <summary>What the startup step found and did. Counts only: no key ids, no key material.</summary>
public sealed record KeyRingStatus(
    int Keys,
    int EncryptedKeys,
    int UnencryptedKeys,
    bool CreatedEncryptedDefaultKey,
    int PersonalNumbersReprotected,
    int PersonalNumbersUnreadable,
    int UnencryptedKeysDeleted,
    int AppKeysReprotected,
    int AppKeysUnreadable);

/// <summary>
/// RUN18 (PN-KEYRING, D3/D4). <see cref="EnsureMode"/> is the fail-closed guard; <see cref="EnsureEncryptedDefaultAsync"/>
/// is the rotation run by every API pod at startup: the default key must be an encrypted one, so it creates an encrypted
/// key activated now when the newest active key is not (first start with the key, or an old pod that generated a plain
/// key during a rollout), then re-protects any personal number and any authenticator key still under a plain key. Old plain keys stay and keep
/// reading the links they protected (rotation, not a wipe) until <c>DeleteUnencryptedKeysAfterUtc</c> has passed.
/// </summary>
public static class KeyRingRotation
{
    /// <summary>Production and Staging refuse to start without the key unless explicitly allowed; a set key must be valid.</summary>
    public static KeyRingEncryptionMode EnsureMode(IServiceProvider services)
    {
        KeyRingEncryptionOptions options = services.GetRequiredService<IOptions<KeyRingEncryptionOptions>>().Value;
        if (options.HasKey)
        {
            options.DecodeKey();
            return KeyRingEncryptionMode.Encrypted;
        }

        IHostEnvironment environment = services.GetRequiredService<IHostEnvironment>();
        if (!environment.IsProduction() && !environment.IsStaging())
            return KeyRingEncryptionMode.NotConfigured;
        if (options.AllowUnencryptedKeyRing)
            return KeyRingEncryptionMode.AllowedUnencrypted;

        throw new InvalidOperationException(
            "DataProtection:KeyEncryptionKey is not set. Production and Staging refuse to start with an unencrypted " +
            "Data Protection key ring: a database copy would hold both the protected personal numbers and the keys " +
            "that open them. Provide the key through tattooos-api-secrets (see docs/infra/secrets-rotation-runbook.md).");
    }

    public static async Task<KeyRingStatus?> EnsureEncryptedDefaultAsync(IServiceProvider services, CancellationToken ct = default)
    {
        KeyRingEncryptionOptions options = services.GetRequiredService<IOptions<KeyRingEncryptionOptions>>().Value;
        if (!options.HasKey)
            return null;

        IXmlRepository repository = services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository
            ?? throw new InvalidOperationException("The Data Protection key repository is not configured.");
        IKeyManager keyManager = services.GetRequiredService<IKeyManager>();
        KeyManagementOptions keyOptions = services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        TimeProvider clock = services.GetRequiredService<TimeProvider>();
        ILogger logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(KeyRingRotation));
        DateTimeOffset now = clock.GetUtcNow();

        IReadOnlyCollection<XElement> stored = repository.GetAllElements();
        EnsureEveryEncryptedKeyOpens(stored, options.DecodeKey());
        HashSet<Guid> plainKeyIds = UnencryptedKeyIds(stored);
        IKey? newest = NewestActiveKey(keyManager.GetAllKeys(), now);
        bool created = false;
        if (newest is null || plainKeyIds.Contains(newest.KeyId))
        {
            keyManager.CreateNewKey(now, now + keyOptions.NewKeyLifetime);
            created = true;
        }

        (int reprotected, int unreadable) = await ReprotectPersonalNumbersAsync(services, plainKeyIds, logger, ct);
        (int appKeysReprotected, int appKeysUnreadable) = await ReprotectAppKeysAsync(services, plainKeyIds, logger, ct);

        int deleted = 0;
        if (options.DeleteUnencryptedKeysAfterUtc is { } deleteAfter && now >= deleteAfter && plainKeyIds.Count > 0)
        {
            // A key deleted too early would lock people out of their accounts, so what can't be read holds all of them.
            if (unreadable + appKeysUnreadable > 0)
                logger.LogWarning("Data Protection: {Unreadable} personal number(s) and {AppKeysUnreadable} authenticator key(s) unreadable; unencrypted keys kept",
                    unreadable, appKeysUnreadable);
            else
                deleted = await DeleteUnencryptedKeysAsync(services, ct);
        }

        IReadOnlyCollection<XElement> after = repository.GetAllElements();
        int keys = after.Count(e => e.Name.LocalName == "key");
        int plainAfter = UnencryptedKeyIds(after).Count;
        return new KeyRingStatus(
            keys, keys - plainAfter, plainAfter, created, reprotected, unreadable, deleted, appKeysReprotected, appKeysUnreadable);
    }

    /// <summary>
    /// A pod with the wrong key would not fail by itself: Data Protection skips keys it cannot decrypt, generates a key
    /// of its own and keeps serving, while every personal number and link under the real keys stops working. So a
    /// stored encrypted key that this key cannot open stops the startup instead.
    /// </summary>
    internal static void EnsureEveryEncryptedKeyOpens(IEnumerable<XElement> elements, byte[] key)
    {
        foreach (XElement sealedKey in elements.SelectMany(e => e.Descendants())
                     .Where(d => d.Name.LocalName == KeyRingCipher.ElementName))
        {
            try
            {
                KeyRingCipher.Open(key, sealedKey);
            }
            catch (CryptographicException)
            {
                throw new InvalidOperationException(
                    "DataProtection:KeyEncryptionKey cannot open the encrypted Data Protection keys stored in the database: " +
                    "it is not the key they were encrypted with. Refusing to start, so no pod adds keys of its own. " +
                    "Restore the right key (see docs/infra/secrets-rotation-runbook.md); never generate a new one.");
            }
        }
    }

    /// <summary>The key Data Protection uses to protect: the newest activated, unexpired, unrevoked key.</summary>
    internal static IKey? NewestActiveKey(IReadOnlyCollection<IKey> keys, DateTimeOffset now) =>
        keys.Where(k => !k.IsRevoked && k.ActivationDate <= now && k.ExpirationDate > now)
            .OrderByDescending(k => k.ActivationDate)
            .ThenBy(k => k.KeyId)
            .FirstOrDefault();

    /// <summary>Ids of stored keys whose secret is in plain form (no <c>encryptedSecret</c> element).</summary>
    internal static HashSet<Guid> UnencryptedKeyIds(IEnumerable<XElement> elements)
    {
        HashSet<Guid> ids = [];
        foreach (XElement element in elements)
        {
            if (element.Name.LocalName != "key" || !Guid.TryParse((string?)element.Attribute("id"), out Guid id))
                continue;
            bool encrypted = element.Descendants().Any(d => d.Name.LocalName == "encryptedSecret");
            if (!encrypted)
                ids.Add(id);
        }
        return ids;
    }

    /// <summary>
    /// The id of the key a Data Protection payload was protected with: after a 4-byte magic header (0x09F0C9F0), the
    /// 16-byte key id. Null when the value isn't a Data Protection payload.
    /// </summary>
    internal static Guid? PayloadKeyId(string protectedValue)
    {
        byte[] bytes;
        try
        {
            bytes = WebEncoders.Base64UrlDecode(protectedValue);
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length < 20 || BinaryPrimitives.ReadUInt32BigEndian(bytes) != 0x09F0C9F0)
            return null;
        return new Guid(bytes.AsSpan(4, 16));
    }

    private static async Task<(int Reprotected, int Unreadable)> ReprotectPersonalNumbersAsync(
        IServiceProvider services, HashSet<Guid> plainKeyIds, ILogger logger, CancellationToken ct)
    {
        using IServiceScope scope = services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        IPersonalNumberProtector protector = scope.ServiceProvider.GetRequiredService<IPersonalNumberProtector>();

        // IgnoreQueryFilters usage #66 (architecture.md): startup has no tenant, and every studio's stored number
        // must leave the plain keys, soft-deleted rows included. Ids only in logs.
        List<StudioBillingDetails> rows = await db.StudioBillingDetails.IgnoreQueryFilters()
            .Where(d => d.EncryptedPersonalNumber != null)
            .ToListAsync(ct);

        int reprotected = 0;
        int unreadable = 0;
        foreach (StudioBillingDetails row in rows)
        {
            Guid? keyId = PayloadKeyId(row.EncryptedPersonalNumber!);
            if (keyId is { } id && !plainKeyIds.Contains(id))
                continue;
            try
            {
                row.EncryptedPersonalNumber = protector.Protect(protector.Unprotect(row.EncryptedPersonalNumber!));
                reprotected++;
            }
            catch (CryptographicException)
            {
                unreadable++;
                logger.LogWarning("Data Protection: the personal number of studio {StudioId} could not be re-protected", row.StudioId);
            }
        }

        if (reprotected > 0)
            await db.SaveChangesAsync(ct);
        return (reprotected, unreadable);
    }

    /// <summary>AUTH-SECOND-STEP: the same for the keys of people's authenticator apps, the one in use and one that is
    /// being set up.</summary>
    private static async Task<(int Reprotected, int Unreadable)> ReprotectAppKeysAsync(
        IServiceProvider services, HashSet<Guid> plainKeyIds, ILogger logger, CancellationToken ct)
    {
        using IServiceScope scope = services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        IAppKeyProtector protector = scope.ServiceProvider.GetRequiredService<IAppKeyProtector>();
        // Not tenant-scoped (TwoStepSignInConfiguration): there is no filter to leave out.
        List<TwoStepSignIn> rows = await db.TwoStepSignIns.ToListAsync(ct);

        int reprotected = 0;
        int unreadable = 0;
        foreach (TwoStepSignIn row in rows)
        {
            if (!NeedsNewKey(row.EncryptedKey, plainKeyIds) && !NeedsNewKey(row.EncryptedPendingKey, plainKeyIds)) continue;
            try
            {
                row.Reencrypt(Again(row.EncryptedKey, protector), Again(row.EncryptedPendingKey, protector));
                reprotected++;
            }
            catch (CryptographicException)
            {
                unreadable++;
                logger.LogWarning("Data Protection: the authenticator key of user {UserId} could not be re-protected", row.UserId);
            }
        }

        if (reprotected > 0)
            await db.SaveChangesAsync(ct);
        return (reprotected, unreadable);
    }

    private static bool NeedsNewKey(string? value, HashSet<Guid> plainKeyIds) =>
        value is not null && (PayloadKeyId(value) is not Guid id || plainKeyIds.Contains(id));

    private static string? Again(string? value, IAppKeyProtector protector) =>
        value is null ? null : protector.Protect(protector.Unprotect(value));

    private static async Task<int> DeleteUnencryptedKeysAsync(IServiceProvider services, CancellationToken ct)
    {
        using IServiceScope scope = services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        List<DataProtectionKey> rows = await db.DataProtectionKeys.ToListAsync(ct);
        List<DataProtectionKey> plain = rows
            .Where(r => r.Xml is not null && UnencryptedKeyIds([XElement.Parse(r.Xml)]).Count == 1)
            .ToList();
        if (plain.Count == 0)
            return 0;
        db.DataProtectionKeys.RemoveRange(plain);
        await db.SaveChangesAsync(ct);
        return plain.Count;
    }
}
