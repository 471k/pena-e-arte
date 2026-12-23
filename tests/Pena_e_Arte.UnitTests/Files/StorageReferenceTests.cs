using FluentAssertions;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.UnitTests.Files;

/// <summary>RUN10: which files are public, what a row may hold, and what a browser is given for it.</summary>
public class StorageReferenceTests
{
    private const string Studio = "11111111-1111-1111-1111-111111111111";
    private const string OtherStudio = "22222222-2222-2222-2222-222222222222";
    private const string OldAddress = "https://bucket.old-worker.example.dev/";

    // ---- Where a new file goes ----

    [Theory]
    [InlineData(Studio + "/portfolio/a/1.jpg", StorageBucket.Public)]
    [InlineData(Studio + "/clients/c/photos/1.jpg", StorageBucket.Private)]
    [InlineData(Studio + "/appointments/pending/s/reference/1.jpg", StorageBucket.Private)]
    [InlineData(Studio + "/designs/d/1.png", StorageBucket.Private)]
    [InlineData(Studio + "/feedback/pending/1.png", StorageBucket.Private)]
    [InlineData(Studio + "/conduct-reports/pending/1.png", StorageBucket.Private)]
    [InlineData("appointments/guest-pending/" + Studio + "/area/1.jpg", StorageBucket.Private)]
    [InlineData(Studio + "/messages/c/1.jpg", StorageBucket.Private)]
    [InlineData("consent/" + Studio + "/1.pdf", StorageBucket.Private)]
    [InlineData("reports/industry/2026-12.json", StorageBucket.Private)]
    // The folder comes from the browser: anything that is not exactly {studio}/portfolio/ is private.
    [InlineData(Studio + "/a-folder-nobody-registered/1.jpg", StorageBucket.Private)]
    [InlineData(Studio + "/Portfolio/1.jpg", StorageBucket.Private)]
    [InlineData(Studio + "/portfolio-drafts/1.jpg", StorageBucket.Private)]
    [InlineData(Studio + "/clients/portfolio/1.jpg", StorageBucket.Private)]
    [InlineData(Studio + "/portfolio", StorageBucket.Private)]
    [InlineData("portfolio/1.jpg", StorageBucket.Private)]
    [InlineData("loose.jpg", StorageBucket.Private)]
    [InlineData("", StorageBucket.Private)]
    public void OnlyAStudiosPortfolioFolderIsPublic(string key, StorageBucket expected)
    {
        FakeStorage.Real().BucketFor(key).Should().Be(expected);
    }

    [Theory]
    [InlineData(Studio + "/designs/d/1.png", StorageBucket.Public)]
    [InlineData("appointments/guest-pending/" + Studio + "/area/1.jpg", StorageBucket.Public)]
    [InlineData(Studio + "/appointments/pending/s/area/1.jpg", StorageBucket.Public)]
    [InlineData(Studio + "/clients/c/photos/1.jpg", StorageBucket.Private)]
    [InlineData("loose.jpg", StorageBucket.Private)]
    public void AKindStillListedAsPublic_KeepsGoingToThePublicBucket_AndNoOther(string key, StorageBucket expected)
    {
        FakeStorage.Real("designs, appointments,").BucketFor(key).Should().Be(expected);
    }

    // ---- What a row may hold ----

    [Theory]
    [InlineData(FakeStorage.PublicUrl + "/s1/portfolio/a.jpg", StorageBucket.Public, "s1/portfolio/a.jpg")]
    [InlineData("https://CDN.test/s1/a.jpg", StorageBucket.Public, "s1/a.jpg")]
    [InlineData(OldAddress + "s1/a.jpg", StorageBucket.Public, "s1/a.jpg")]
    [InlineData("https://private.invalid/s1/clients/a.jpg", StorageBucket.Private, "s1/clients/a.jpg")]
    public void TryParse_ReadsEveryFormWeIssue(string stored, StorageBucket bucket, string key)
    {
        FakeStorage.Real("", "", OldAddress, "  ").TryParse(stored).Should().Be(new StorageObjectRef(bucket, key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("s1/a.jpg")]
    [InlineData("https://elsewhere.test/s1/a.jpg")]
    [InlineData("https://cdn.test.evil.test/s1/a.jpg")]
    [InlineData("https://private.invalid.evil.test/s1/a.jpg")]
    [InlineData("http://private.invalid/s1/a.jpg")]
    [InlineData("https://cdn.test/")]
    [InlineData("https://private.invalid/")]
    [InlineData("https://private.invalid//s1/a.jpg")]
    [InlineData("https://private.invalid/s1/../s2/a.jpg")]
    [InlineData("https://private.invalid/s1\\a.jpg")]
    [InlineData("https://private.invalid/s1/a.jpg?X-Amz-Signature=abc")]
    [InlineData("https://cdn.test/s1/a.jpg#x")]
    [InlineData("https://signed.test/private-bucket/s1/a.jpg?X-Amz-Expires=900")]
    public void TryParse_AnythingElseIsNotOurs(string? stored)
    {
        FakeStorage.Real().TryParse(stored).Should().BeNull();
    }

    [Fact]
    public void ANewReference_UsesTheCurrentPublicAddress_OrTheReservedNameThatOpensNothing()
    {
        R2Service sut = FakeStorage.Real("", OldAddress);

        sut.ToReference(StorageBucket.Public, "s1/a.jpg").Should().Be("https://cdn.test/s1/a.jpg");
        sut.ToReference(StorageBucket.Private, "s1/a.jpg").Should().Be("https://private.invalid/s1/a.jpg");
    }

    [Theory]
    [InlineData(Studio + "/clients/c/1.jpg", true)]
    [InlineData("appointments/guest-pending/" + Studio + "/area/1.jpg", true)]
    [InlineData(OtherStudio + "/clients/c/1.jpg", false)]
    [InlineData("appointments/guest-pending/" + OtherStudio + "/area/1.jpg", false)]
    [InlineData("consent/" + Studio + "/1.pdf", false)]
    [InlineData("reports/industry/2026-12.json", false)]
    public void AStudioReference_NamesAFileOfThatStudio(string key, bool expected)
    {
        IR2Service r2 = FakeStorage.Real();

        r2.IsStudioReference(FakeStorage.PrivateRef(key), Guid.Parse(Studio)).Should().Be(expected);
        r2.IsStudioReference(FakeStorage.PublicRef(key), Guid.Parse(Studio)).Should().Be(expected);
    }

    // ---- What a browser is given ----

    [Fact]
    public void GetReadUrl_APortfolioImage_GetsItsCurrentPublicAddress_Unsigned()
    {
        string key = $"{Studio}/portfolio/a/1.jpg";

        FakeStorage.Real("", OldAddress).GetReadUrl(OldAddress + key).Should().Be($"https://cdn.test/{key}");
    }

    [Fact]
    public void GetReadUrl_AnythingElse_IsSignedOnItsOwnBucket_ForFifteenMinutesUnlessToldOtherwise()
    {
        string key = $"{Studio}/clients/c/photos/1.jpg";
        R2Service sut = FakeStorage.Real();

        sut.GetReadUrl(FakeStorage.PrivateRef(key)).Should().Be(FakeStorage.SignedLink(StorageBucket.Private, key) + "900");
        sut.GetReadUrl(FakeStorage.PublicRef(key)).Should().Be(FakeStorage.SignedLink(StorageBucket.Public, key) + "900");
        sut.GetReadUrl(FakeStorage.PrivateRef(key), TimeSpan.FromHours(1)).Should().EndWith("X-Amz-Expires=3600");
    }

    [Fact]
    public void GetReadUrl_AValueThatIsNotOurs_ComesBackUnchanged()
    {
        FakeStorage.Real().GetReadUrl("https://elsewhere.test/a.jpg").Should().Be("https://elsewhere.test/a.jpg");
    }

    [Fact]
    public void IsPubliclyServable_OnlyAPortfolioImageInThePublicBucket()
    {
        IR2Service r2 = FakeStorage.Real();
        string portfolio = $"{Studio}/portfolio/a/1.jpg";

        r2.IsPubliclyServable(FakeStorage.PublicRef(portfolio)).Should().BeTrue();
        r2.IsPubliclyServable(FakeStorage.PrivateRef(portfolio)).Should().BeFalse();
        r2.IsPubliclyServable(FakeStorage.PublicRef($"{Studio}/designs/d/1.png")).Should().BeFalse();
    }
}
