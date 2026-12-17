using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Pena_e_Arte.Infrastructure.Services.DataProtection;

/// <summary>
/// Config section <c>DataProtection</c> (RUN18, PN-KEYRING). <c>KeyEncryptionKey</c>: 32 random bytes, base64, held
/// outside the database (a GitHub secret per environment, passed to the pods through <c>tattooos-api-secrets</c>).
/// With it, every Data Protection key written to the <c>DataProtectionKeys</c> table is encrypted, so a database copy
/// alone no longer holds both the protected values (personal numbers, link tokens) and the keys that open them.
/// </summary>
public sealed class KeyRingEncryptionOptions
{
    public const string Section = "DataProtection";

    /// <summary>Base64 of exactly 32 bytes. Never logged, not even its length.</summary>
    public string? KeyEncryptionKey { get; init; }

    /// <summary>
    /// Production and Staging refuse to start without <see cref="KeyEncryptionKey"/>. True only lets such a host start
    /// without it (a staged rollout: staging first). Absent everywhere once both environments have the key.
    /// </summary>
    public bool AllowUnencryptedKeyRing { get; init; }

    /// <summary>
    /// When set (an ISO 8601 UTC instant) and passed, the startup step deletes the keys stored before encryption
    /// (unencrypted), once an encrypted key is the default and no personal number is left under an unencrypted key.
    /// Absent = never. Set only after the longest-lived payload of the old keys has expired.
    /// </summary>
    public DateTimeOffset? DeleteUnencryptedKeysAfterUtc { get; init; }

    public bool HasKey => !string.IsNullOrWhiteSpace(KeyEncryptionKey);

    /// <summary>The decoded key. Throws without echoing the value when it isn't base64 of 32 bytes.</summary>
    public byte[] DecodeKey()
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(KeyEncryptionKey!.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(KeyShapeMessage);
        }

        if (key.Length != 32)
            throw new InvalidOperationException(KeyShapeMessage);
        return key;
    }

    private const string KeyShapeMessage =
        "DataProtection:KeyEncryptionKey must be 32 random bytes, base64-encoded (e.g. openssl rand -base64 32).";
}

/// <summary>
/// AES-256-GCM over the serialised key element, the same construction as <c>AesTokenEncryptor</c> (12-byte random
/// nonce, 16-byte tag, stored as base64(nonce + ciphertext + tag)), plus associated data binding the ciphertext to
/// this use. Not shared with <c>AesTokenEncryptor</c>: that class is bound to the Instagram key and has no associated
/// data, and its key stays as it is.
/// </summary>
internal static class KeyRingCipher
{
    public const string ElementName = "tattooosEncryptedKey";
    public const string ValueElementName = "value";
    public const string VersionAttribute = "version";
    public const string Version = "1";

    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("TattooOS.DataProtection.KeyRing.v1");

    public static XElement Seal(byte[] key, XElement plaintext)
    {
        byte[] plain = Encoding.UTF8.GetBytes(plaintext.ToString(SaveOptions.DisableFormatting));
        byte[] nonce = new byte[AesGcm.NonceByteSizes.MaxSize];
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[AesGcm.TagByteSizes.MaxSize];
        RandomNumberGenerator.Fill(nonce);

        using (AesGcm aes = new(key, AesGcm.TagByteSizes.MaxSize))
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData);
        CryptographicOperations.ZeroMemory(plain);

        byte[] packed = new byte[nonce.Length + cipher.Length + tag.Length];
        nonce.CopyTo(packed, 0);
        cipher.CopyTo(packed, nonce.Length);
        tag.CopyTo(packed, nonce.Length + cipher.Length);

        return new XElement(ElementName,
            new XAttribute(VersionAttribute, Version),
            new XElement(ValueElementName, Convert.ToBase64String(packed)));
    }

    public static XElement Open(byte[] key, XElement sealedElement)
    {
        if (sealedElement.Name.LocalName != ElementName || (string?)sealedElement.Attribute(VersionAttribute) != Version)
            throw new CryptographicException("This Data Protection key was not encrypted by TattooOS's key ring encryptor.");

        byte[] packed = Convert.FromBase64String((string?)sealedElement.Element(ValueElementName) ?? string.Empty);
        int nonceLength = AesGcm.NonceByteSizes.MaxSize;
        int tagLength = AesGcm.TagByteSizes.MaxSize;
        if (packed.Length < nonceLength + tagLength)
            throw new CryptographicException("This encrypted Data Protection key is truncated.");

        int cipherLength = packed.Length - nonceLength - tagLength;
        byte[] plain = new byte[cipherLength];
        try
        {
            using AesGcm aes = new(key, tagLength);
            aes.Decrypt(packed.AsSpan(0, nonceLength), packed.AsSpan(nonceLength, cipherLength),
                packed.AsSpan(nonceLength + cipherLength, tagLength), plain, AssociatedData);
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new CryptographicException(
                "A Data Protection key could not be decrypted: DataProtection:KeyEncryptionKey is not the key it was " +
                "encrypted with. Restore the right key; never generate a new one over an encrypted ring.");
        }

        try
        {
            return XElement.Parse(Encoding.UTF8.GetString(plain));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}

/// <summary>Encrypts each new Data Protection key before it is stored (set as <c>KeyManagementOptions.XmlEncryptor</c>).</summary>
public sealed class AesGcmXmlEncryptor(byte[] keyEncryptionKey) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);
        return new EncryptedXmlInfo(KeyRingCipher.Seal(keyEncryptionKey, plaintextElement), typeof(AesGcmXmlDecryptor));
    }
}

/// <summary>
/// Decrypts a stored key. Data Protection records this type's name in every encrypted key and builds it through its
/// activator with the constructor taking <see cref="IServiceProvider"/>: <b>never rename or move this class</b>, or
/// every encrypted key (and so every personal number and link protected with it) becomes unreadable.
/// </summary>
public sealed class AesGcmXmlDecryptor : IXmlDecryptor
{
    private readonly byte[]? _key;

    public AesGcmXmlDecryptor(IServiceProvider services)
    {
        KeyRingEncryptionOptions? options = services.GetService<IOptions<KeyRingEncryptionOptions>>()?.Value;
        _key = options is { HasKey: true } ? options.DecodeKey() : null;
    }

    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);
        if (_key is null)
            throw new InvalidOperationException(
                "The Data Protection key ring holds encrypted keys, but DataProtection:KeyEncryptionKey is not set.");
        return KeyRingCipher.Open(_key, encryptedElement);
    }
}
