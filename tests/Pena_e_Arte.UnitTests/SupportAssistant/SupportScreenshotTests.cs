using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.Extensions;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Application.SupportAssistant.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>SUPPORT-ASSISTANT 17.3: whose picture it is, what the server refuses, and the copy a request keeps. What the
/// assistant does with one is in <see cref="SendSupportMessageTests"/>.</summary>
public class SupportScreenshotTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly MutableTimeProvider _clock = new(Now);
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly ListLogger<SupportScreenshots> _log = new();
    private readonly IR2Service _storage;
    private readonly Guid _me = Guid.NewGuid();
    private SupportSettings _settings = Settings();

    public SupportScreenshotTests() => _storage = FakeStorage.CreateHolding(_files);

    private SupportScreenshots Store => Pictures(_db, _clock, _settings, _storage, _log);
    private SupportCaller Me => new(_me, null, null, null, ["client"]);

    private Task<SupportScreenshotUploadResponse> PresignAsync(SupportGuest? guest = null) =>
        new PresignSupportScreenshotHandler(_db, User(_me, "client"), Tenant(Guid.NewGuid()), Store, _storage, _clock)
            .Handle(new PresignSupportScreenshotCommand(new PresignSupportScreenshotRequest("image/webp", 1_000), guest), default);

    /// <summary>A picture that was uploaded.</summary>
    private async Task<SupportScreenshot> AddAsync(byte[]? file = null, string? guestHash = null, Guid? owner = null)
    {
        string key = $"{SupportScreenshots.Folder}/{Guid.NewGuid():N}.png";
        SupportScreenshot row = SupportScreenshot.Create(guestHash is null ? owner ?? _me : null, guestHash, FakeStorage.PrivateRef(key), _clock.GetUtcNow().UtcDateTime);
        _db.SupportScreenshots.Add(row);
        await _db.SaveChangesAsync();
        if (file is not { Length: 0 }) _files[key] = file ?? TestPictures.Png(1200, 800);
        return row;
    }

    [Fact]
    public async Task APresign_NamesThePersonAndAWeek_InThePrivateFolder()
    {
        SupportScreenshotUploadResponse upload = await PresignAsync();

        SupportScreenshot row = await _db.SupportScreenshots.SingleAsync();
        row.Id.Should().Be(upload.Id);
        (row.UserId, row.GuestSessionHash, row.CreatedAt, row.ExpiresAt).Should().Be((_me, null, Now, Now.AddDays(7)));
        row.ImageUrl.Should().MatchRegex("^https://private\\.invalid/support-screenshots/[0-9a-f]{32}\\.webp$");
        upload.UploadUrl.Should().StartWith("https://upload.test/support-screenshots/");
        upload.SessionToken.Should().BeNull();
        await _storage.Received(1).GeneratePresignedUploadUrlAsync(Arg.Any<string>(), "image/webp", 1_000, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AVisitor_GetsASession_AndKeepsItForTheNextPicture()
    {
        SupportScreenshotUploadResponse first = await PresignAsync(new SupportGuest("a token nobody gave out", null));
        first.SessionToken.Should().NotBeNullOrEmpty().And.NotBe("a token nobody gave out");
        SupportScreenshotUploadResponse second = await PresignAsync(new SupportGuest(first.SessionToken, null));

        second.SessionToken.Should().Be(first.SessionToken);
        List<SupportScreenshot> rows = await _db.SupportScreenshots.ToListAsync();
        rows.Should().HaveCount(2).And.OnlyContain(r => r.UserId == null && r.GuestSessionHash!.Length == 64 && r.GuestSessionHash != first.SessionToken);
        rows.Select(r => r.GuestSessionHash).Distinct().Should().ContainSingle();
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public async Task SwitchedOff_IsNotFound(bool pictures, bool guests, bool asGuest)
    {
        _settings = Settings(guests: guests, pictures: pictures);
        await FluentActions.Awaiting(() => PresignAsync(asGuest ? new SupportGuest(null, null) : null)).Should().ThrowAsync<NotFoundException>();
        _db.SupportScreenshots.Should().BeEmpty();
    }

    [Fact]
    public async Task ItDoesNotNeedTheAssistant()
    {
        _settings = Settings(enabled: false, key: null);
        (await PresignAsync()).UploadUrl.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("image/png", 1L, true)]
    [InlineData("image/jpeg", 25L * 1024 * 1024, true)]
    [InlineData("image/jpeg", 25L * 1024 * 1024 + 1, false)]
    [InlineData("image/jpeg", 0L, false)]
    [InlineData("image/gif", 1L, false)]
    [InlineData("image/svg+xml", 1L, false)]
    [InlineData(null, 1L, false)]
    public void OnlyPicturesOfAnAllowedSize_CanBeUploaded(string? type, long size, bool allowed) =>
        new PresignSupportScreenshotValidator().Validate(new PresignSupportScreenshotCommand(new PresignSupportScreenshotRequest(type!, size), null))
            .IsValid.Should().Be(allowed);

    [Fact]
    public async Task AnotherPersons_AnExpired_OrAUsedPicture_IsNotFound()
    {
        SupportScreenshot theirs = await AddAsync(owner: Guid.NewGuid());
        SupportScreenshot visitors = await AddAsync(guestHash: new string('a', 64));
        SupportScreenshot used = await AddAsync();
        used.UseInChat(Now);
        SupportScreenshot sent = await AddAsync();
        sent.SendToPerson(Now);
        await _db.SaveChangesAsync();
        foreach (Guid id in new[] { theirs.Id, visitors.Id, used.Id, sent.Id, Guid.NewGuid() }) await NotFoundInChatAsync(id);

        SupportScreenshot mine = await AddAsync();
        (await Store.FindForChatAsync(mine.Id, Me, default)).Should().BeSameAs(mine);
        _clock.Advance(TimeSpan.FromDays(7));
        await NotFoundInChatAsync(mine.Id);
        _files.Should().HaveCount(5, "someone who guesses an id can't make a file go away");

        Task NotFoundInChatAsync(Guid id) =>
            FluentActions.Awaiting(() => Store.FindForChatAsync(id, Me, default)).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task AVisitorsPicture_NeedsTheirOwnSession()
    {
        SupportScreenshotUploadResponse upload = await PresignAsync(new SupportGuest(null, null));
        SupportCaller visitor = SupportCaller.Visitor(new SupportGuest(upload.SessionToken, null));
        (await Store.FindForChatAsync(upload.Id, visitor, default)).Id.Should().Be(upload.Id);
        foreach (SupportCaller other in new[] { SupportCaller.Visitor(new SupportGuest(SupportCaller.NewSessionToken(), null)), SupportCaller.Visitor(new SupportGuest(null, null)), Me })
            await FluentActions.Awaiting(() => Store.FindForChatAsync(upload.Id, other, default)).Should().ThrowAsync<NotFoundException>();
    }

    public static TheoryData<string, byte[]> BadFiles => new()
    {
        { SupportScreenshots.NotAPicture, "<html><script>alert(1)</script></html>"u8.ToArray() },
        { SupportScreenshots.NotAPicture, TestPictures.Png(10, 10)[..18] },
        { SupportScreenshots.TooManyPixels, TestPictures.Png(4001, 10) },
        { SupportScreenshots.TooManyPixels, TestPictures.Jpeg(10, 4001) },
        { SupportScreenshots.NeverArrived, [] },
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task AFileThatIsNoGoodPicture_IsRefusedAndDeleted_InAChatAndInARequest(string why, byte[] file)
    {
        foreach (bool inChat in new[] { true, false })
        {
            SupportScreenshot row = await AddAsync(file);
            Func<Task> use = inChat ? () => Store.OpenAsync(row, default) : () => Store.CopyToRequestAsync([row.Id], Me, default);
            (await use.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage(why);
            _db.SupportScreenshots.Should().BeEmpty();
            _files.Should().BeEmpty("neither the file nor a copy may stay");
        }
    }

    [Fact]
    public async Task AFileOverTheLimit_IsRefused_WithoutReadingIt()
    {
        SupportScreenshot row = await AddAsync();
        _storage.Configure().HeadAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new R2ObjectStat(UploadLimits.MaxFileBytes + 1, "etag"));
        (await FluentActions.Awaiting(() => Store.OpenAsync(row, default)).Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage(UploadLimits.TooLargeMessage);
        await _storage.DidNotReceiveWithAnyArgs().ReadStartAsync(default, default!, default, default);
        _files.Should().BeEmpty();
    }

    [Fact]
    public async Task AGoodPicture_OpensWithItsRealKind_WhateverItsNameSays()
    {
        byte[] jpeg = TestPictures.Jpeg(4000, 4000);
        SupportPicture picture = await Store.OpenAsync(await AddAsync(jpeg), default);
        picture.MediaType.Should().Be("image/jpeg", "its key ends in .png");
        picture.Bytes.Should().Equal(jpeg);
    }

    [Fact]
    public async Task APictureTooHeavyForTheModel_IsLookedAt_AndGivenWithoutItsBytes()
    {
        byte[] heavy = [.. TestPictures.Png(3000, 2000), .. new byte[SupportScreenshots.MaxBytesForModel]];
        SupportPicture picture = await Store.OpenAsync(await AddAsync(heavy), default);
        picture.Bytes.Should().BeEmpty();
        await _storage.Received(1).ReadStartAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), PictureHeader.BytesNeeded, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARequest_KeepsItsOwnCopies_AlsoOfAPictureFromTheChat()
    {
        SupportScreenshot fromChat = await AddAsync();
        fromChat.UseInChat(Now);
        SupportScreenshot added = await AddAsync();

        List<string> copies = await Store.CopyToRequestAsync([fromChat.Id, added.Id, added.Id], Me, default);

        copies.Should().HaveCount(2).And.OnlyContain(c => c.StartsWith("https://private.invalid/feedback/", StringComparison.Ordinal) && c.EndsWith(".png", StringComparison.Ordinal));
        _files.Should().HaveCount(4, "the pictures themselves go after their week, the copies with the request");
        new[] { fromChat, added }.Should().OnlyContain(s => s.SentToPersonAt == Now);
        await _db.SaveChangesAsync();
        await FluentActions.Awaiting(() => Store.CopyToRequestAsync([added.Id], Me, default)).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task OneThatIsntFound_LeavesNoCopiesOfTheOthers()
    {
        SupportScreenshot mine = await AddAsync();
        SupportScreenshot theirs = await AddAsync(owner: Guid.NewGuid());
        await FluentActions.Awaiting(() => Store.CopyToRequestAsync([mine.Id, theirs.Id], Me, default)).Should().ThrowAsync<NotFoundException>();
        _files.Should().HaveCount(2);
        mine.SentToPersonAt.Should().BeNull();
    }

    /// <summary>The address the browser uploaded to still works for some minutes. Whatever is put there after the look, the copy
    /// is the thing that is looked at.</summary>
    [Fact]
    public async Task AFileSwappedBeforeTheCopy_IsRefused_AndEveryCopyGoes()
    {
        SupportScreenshot good = await AddAsync();
        SupportScreenshot swapped = await AddAsync();
        string swappedKey = _storage.TryParse(swapped.ImageUrl)!.Value.Key;
        _storage.Configure().CopyAsync(Arg.Any<StorageBucket>(), swappedKey, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask).AndDoes(c => _files[c.ArgAt<string>(2)] = "<html>"u8.ToArray());

        (await FluentActions.Awaiting(() => Store.CopyToRequestAsync([good.Id, swapped.Id], Me, default))
            .Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage(SupportScreenshots.NotAPicture);

        _files.Keys.Should().ContainSingle().Which.Should().Be(_storage.TryParse(good.ImageUrl)!.Value.Key);
        (await _db.SupportScreenshots.SingleAsync()).Should().Be(good);
        good.SentToPersonAt.Should().BeNull();
    }

    [Fact]
    public async Task ACopyThatCantBeDeleted_IsOneLogLine_WithoutItsKey()
    {
        _storage.Configure().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("feedback/secret-key.png"));
        await Store.DeleteCopiesAsync([FakeStorage.PrivateRef("feedback/secret-key.png")]);
        _log.Entries.Should().ContainSingle().Which.Message.Should().Contain("InvalidOperationException").And.NotContain("secret-key");
    }
}
