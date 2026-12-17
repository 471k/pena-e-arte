using System.Security.Cryptography;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Infrastructure.Services.DataProtection;

namespace Pena_e_Arte.UnitTests.Infrastructure;

/// <summary>
/// RUN18 (PN-KEYRING): the key ring encryptor on a real Data Protection stack with an in-memory key store, so the
/// tests see exactly what Data Protection stores and how it picks the default key. Keys here are random per test.
/// </summary>
public class KeyRingEncryptionTests
{
    private sealed class MemoryXmlRepository : IXmlRepository
    {
        public List<XElement> Elements { get; } = [];
        public IReadOnlyCollection<XElement> GetAllElements() => Elements.Select(e => new XElement(e)).ToList();
        public void StoreElement(XElement element, string friendlyName) => Elements.Add(new XElement(element));
    }

    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    private static ServiceProvider Pod(MemoryXmlRepository repository, byte[]? keyEncryptionKey)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IOptions<KeyRingEncryptionOptions>>(Options.Create(new KeyRingEncryptionOptions
        {
            KeyEncryptionKey = keyEncryptionKey is null ? null : Convert.ToBase64String(keyEncryptionKey),
        }));
        services.AddDataProtection()
            .SetApplicationName("TattooOS")
            .AddKeyManagementOptions(o =>
            {
                o.XmlRepository = repository;
                if (keyEncryptionKey is not null)
                    o.XmlEncryptor = new AesGcmXmlEncryptor(keyEncryptionKey);
            });
        return services.BuildServiceProvider();
    }

    private static IDataProtector Protector(ServiceProvider pod) =>
        pod.GetRequiredService<IDataProtectionProvider>().CreateProtector("TattooOS.BillingDetails.PersonalNumber.v1");

    [Fact]
    public void AnEncryptedRing_RoundTrips_AndStoresNoPlainKeyMaterial()
    {
        MemoryXmlRepository repository = new();
        using ServiceProvider pod = Pod(repository, NewKey());

        string protectedValue = Protector(pod).Protect("Z99999999Z");

        Protector(pod).Unprotect(protectedValue).Should().Be("Z99999999Z");
        repository.Elements.Should().ContainSingle(e => e.Name.LocalName == "key");
        string stored = repository.Elements.Single().ToString();
        stored.Should().Contain("encryptedSecret").And.Contain(KeyRingCipher.ElementName);
        stored.Should().NotContain("masterKey", "the key's secret must not be stored in plain form");
        KeyRingRotation.UnencryptedKeyIds(repository.Elements).Should().BeEmpty();
    }

    [Fact]
    public void AnotherPodWithTheSameKey_ReadsTheRing_AndOneWithADifferentKeyFailsLoudly()
    {
        MemoryXmlRepository repository = new();
        byte[] key = NewKey();
        string protectedValue;
        using (ServiceProvider podA = Pod(repository, key))
            protectedValue = Protector(podA).Protect("Z99999999Z");

        using (ServiceProvider podB = Pod(repository, key))
            Protector(podB).Unprotect(protectedValue).Should().Be("Z99999999Z");

        XElement sealedKey = repository.Elements.Single().Descendants().Single(d => d.Name.LocalName == KeyRingCipher.ElementName);
        Action open = () => KeyRingCipher.Open(NewKey(), sealedKey);
        open.Should().Throw<CryptographicException>().WithMessage("*not the key it was encrypted with*");

        byte[] wrongKey = NewKey();
        Action startup = () => KeyRingRotation.EnsureEveryEncryptedKeyOpens(repository.Elements, wrongKey);
        startup.Should().Throw<InvalidOperationException>().WithMessage("*Refusing to start*");
        KeyRingRotation.EnsureEveryEncryptedKeyOpens(repository.Elements, key);

        // Left to itself, a wrong-key pod fails to read and quietly adds a key of its own: why the startup check exists.
        using ServiceProvider wrong = Pod(repository, wrongKey);
        Action read = () => Protector(wrong).Unprotect(protectedValue);
        read.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void ATamperedEncryptedKey_IsRefused()
    {
        byte[] key = NewKey();
        XElement sealedKey = KeyRingCipher.Seal(key, new XElement("masterKey", new XElement("value", "secret")));
        byte[] packed = Convert.FromBase64String((string)sealedKey.Element(KeyRingCipher.ValueElementName)!);
        packed[^1] ^= 0x01;
        sealedKey.Element(KeyRingCipher.ValueElementName)!.Value = Convert.ToBase64String(packed);

        Action open = () => KeyRingCipher.Open(key, sealedKey);

        open.Should().Throw<CryptographicException>();
        KeyRingCipher.Open(key, KeyRingCipher.Seal(key, new XElement("a", "b"))).ToString().Should().Be("<a>b</a>");
    }

    [Fact]
    public async Task AMixedRing_ReadsOldValues_TheRotationMakesAnEncryptedKeyTheDefault_AndReprotectsNothingWithoutADatabase()
    {
        MemoryXmlRepository repository = new();
        string beforeEncryption;
        Guid plainKeyId;
        using (ServiceProvider oldPod = Pod(repository, keyEncryptionKey: null))
        {
            beforeEncryption = Protector(oldPod).Protect("Z99999999Z");
            plainKeyId = KeyRingRotation.PayloadKeyId(beforeEncryption)!.Value;
        }
        KeyRingRotation.UnencryptedKeyIds(repository.Elements).Should().Equal(plainKeyId);

        using ServiceProvider newPod = Pod(repository, NewKey());
        IKeyManager keyManager = newPod.GetRequiredService<IKeyManager>();
        KeyRingRotation.NewestActiveKey(keyManager.GetAllKeys(), DateTimeOffset.UtcNow)!.KeyId.Should().Be(plainKeyId);

        // What the startup step does (the database part is covered by the integration test).
        DateTimeOffset now = DateTimeOffset.UtcNow;
        keyManager.CreateNewKey(now, now.AddDays(90));

        Protector(newPod).Unprotect(beforeEncryption).Should().Be("Z99999999Z", "rotation, not a wipe: old keys still read");
        string afterEncryption = Protector(newPod).Protect("Z99999999Z");
        Guid newKeyId = KeyRingRotation.PayloadKeyId(afterEncryption)!.Value;
        newKeyId.Should().NotBe(plainKeyId, "the new encrypted key is the default at once");
        KeyRingRotation.UnencryptedKeyIds(repository.Elements).Should().NotContain(newKeyId);
        KeyRingRotation.NewestActiveKey(keyManager.GetAllKeys(), DateTimeOffset.UtcNow)!.KeyId.Should().Be(newKeyId);
        await Task.CompletedTask;
    }

    [Fact]
    public void APodWithoutTheKey_CannotUseAnEncryptedKey()
    {
        MemoryXmlRepository repository = new();
        string protectedValue;
        using (ServiceProvider encrypted = Pod(repository, NewKey()))
            protectedValue = Protector(encrypted).Protect("Z99999999Z");

        using ServiceProvider noKey = Pod(repository, keyEncryptionKey: null);
        Action read = () => Protector(noKey).Unprotect(protectedValue);

        read.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void PayloadKeyId_ReadsTheKeyIdFromAProtectedValue_AndNullForAnythingElse()
    {
        MemoryXmlRepository repository = new();
        using ServiceProvider pod = Pod(repository, NewKey());
        string protectedValue = Protector(pod).Protect("x");
        Guid storedId = Guid.Parse((string)repository.Elements.Single().Attribute("id")!);

        KeyRingRotation.PayloadKeyId(protectedValue).Should().Be(storedId);
        KeyRingRotation.PayloadKeyId("not-a-payload").Should().BeNull();
        KeyRingRotation.PayloadKeyId("").Should().BeNull();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ProductionAndStaging_RefuseToStartWithoutTheKey(string environment)
    {
        Action check = () => KeyRingRotation.EnsureMode(Host(environment, new KeyRingEncryptionOptions()));

        check.Should().Throw<InvalidOperationException>().WithMessage("*DataProtection:KeyEncryptionKey is not set*");
    }

    [Fact]
    public void AnExplicitStagedRolloutSwitch_LetsProductionStartUnencrypted_AndDevelopmentNeedsNothing()
    {
        KeyRingRotation.EnsureMode(Host("Production", new KeyRingEncryptionOptions { AllowUnencryptedKeyRing = true }))
            .Should().Be(KeyRingEncryptionMode.AllowedUnencrypted);
        KeyRingRotation.EnsureMode(Host("Development", new KeyRingEncryptionOptions()))
            .Should().Be(KeyRingEncryptionMode.NotConfigured);
        KeyRingRotation.EnsureMode(Host("Production", new KeyRingEncryptionOptions { KeyEncryptionKey = Convert.ToBase64String(NewKey()) }))
            .Should().Be(KeyRingEncryptionMode.Encrypted);
    }

    [Theory]
    [InlineData("not base64 at all!")]
    [InlineData("c2hvcnQ=")]
    public void AMalformedKey_IsRefusedEverywhere_WithoutEchoingIt(string value)
    {
        Action check = () => KeyRingRotation.EnsureMode(Host("Development", new KeyRingEncryptionOptions { KeyEncryptionKey = value }));

        check.Should().Throw<InvalidOperationException>()
            .Where(e => !e.Message.Contains(value))
            .WithMessage("*32 random bytes, base64*");
    }

    [Fact]
    public void UnencryptedKeyIds_SeesOnlyPlainKeys()
    {
        Guid plain = Guid.NewGuid();
        Guid sealedId = Guid.NewGuid();
        XElement[] elements =
        [
            new("key", new XAttribute("id", plain), new XElement("descriptor", new XElement("masterKey", new XElement("value", "x")))),
            new("key", new XAttribute("id", sealedId), new XElement("descriptor", new XElement("encryptedSecret"))),
            new("revocation", new XAttribute("id", Guid.NewGuid())),
        ];

        KeyRingRotation.UnencryptedKeyIds(elements).Should().Equal(plain);
    }

    private static IServiceProvider Host(string environment, KeyRingEncryptionOptions options)
    {
        IHostEnvironment host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);
        ServiceCollection services = new();
        services.AddSingleton(host);
        services.AddSingleton<IOptions<KeyRingEncryptionOptions>>(Options.Create(options));
        return services.BuildServiceProvider();
    }
}
