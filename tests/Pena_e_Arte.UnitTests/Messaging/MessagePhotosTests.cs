using System.Text.Json;
using FluentAssertions;
using FluentValidation.Results;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.Messaging;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Application.Messaging.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Messaging;

/// <summary>MESSAGES-REST step 5 (Phi, 22 Dec 2026): photos in messages. Keeping and deleting them against a real database:
/// MessagePhotosIntegrationTests.</summary>
public class MessagePhotosTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly IPlanLimitService _limits = Substitute.For<IPlanLimitService>();
    private readonly IMessagingSettings _settings = Substitute.For<IMessagingSettings>();
    private readonly IR2Service _r2 = FakeStorage.Create();
    private readonly Guid _studio = Guid.NewGuid();
    private readonly Guid _client = Guid.NewGuid();
    private readonly Guid _artist = Guid.NewGuid();
    private readonly Conversation _conversation;

    public MessagePhotosTests()
    {
        _tenant.StudioId.Returns(_studio);
        _tenant.IsSet.Returns(true);
        _settings.PhotosEnabled.Returns(true);
        _conversation = Conversation.Create(_studio, _client, "client", _artist, "artist");
        _db.Conversations.Add(_conversation);
        _db.SaveChanges();
        As(_client, "client");
    }

    // ── The switch ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public void PhotosEnabled_IsOffUnlessConfigured(string? configured, bool expected)
    {
        Dictionary<string, string?> values = configured is null ? [] : new() { ["Messaging:PhotosEnabled"] = configured };
        ServiceCollection services = new();
        services.AddMessagingSettings(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<IMessagingSettings>().PhotosEnabled.Should().Be(expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAppIsToldWhetherPhotosAreOn(bool on)
    {
        _settings.PhotosEnabled.Returns(on);
        (await new GetConversationSettingsHandler(_settings).Handle(new GetConversationSettingsQuery(), default)).PhotosEnabled.Should().Be(on);
    }

    [Fact]
    public async Task SwitchedOff_BothWaysInRefuse_AndEverythingElseWorks()
    {
        ChatMessageResponse sentBefore = await SendAsync("", Photo());
        _settings.PhotosEnabled.Returns(false);

        await FluentActions.Awaiting(() => UploadUrlAsync()).Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Photos in messages aren't available yet.");
        await FluentActions.Awaiting(() => SendAsync("Look", Photo())).Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Photos in messages aren't available yet.");
        await SendAsync("Only words");

        List<ChatMessageResponse> thread = await ReadAsync();
        thread.Select(m => m.Body).Should().Equal("", "Only words");
        thread[0].Id.Should().Be(sentBefore.Id);
        thread[0].Photos.Should().ContainSingle("a photo already sent still opens");
    }

    // ── The address to upload to ─────────────────────────────────────────────────

    [Theory]
    [InlineData("image/jpeg", "jpg")]
    [InlineData("image/png", "png")]
    [InlineData("image/webp", "webp")]
    public async Task TheServerNamesTheFile_InThisConversationsPrivateFolder(string type, string extension)
    {
        PresignUploadResponse response = await UploadUrlAsync(type);

        string key = _r2.TryParse(response.PublicUrl)!.Value.Key;
        key.Should().MatchRegex($@"^{_studio}/messages/{_conversation.Id}/[0-9a-f]{{32}}\.{extension}$");
        FakeStorage.Real().BucketFor(key).Should().Be(StorageBucket.Private);
        await _r2.Received(1).GeneratePresignedUploadUrlAsync(key, type, 1000, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SomebodyElse_GetsNoAddress()
    {
        As(Guid.NewGuid(), "artist");
        await FluentActions.Awaiting(() => UploadUrlAsync()).Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task OverTheStudiosStorageLimit_AClientStillGetsOne_AndTheOwnerIsTold_StaffDoNot()
    {
        PlanLimitExceededException full = new("Storage limit reached.");
        _limits.EnsureWithinLimitAsync(_studio, QuotaType.StorageBytes, Arg.Any<CancellationToken>()).Returns(Task.FromException(full));
        _limits.EnsureWithinLimitAsync(QuotaType.StorageBytes, Arg.Any<CancellationToken>()).Returns(Task.FromException(full));

        await UploadUrlAsync();
        _jobs.Received(1).EnqueueStorageCapNotice(_studio);

        As(_artist, "artist");
        await FluentActions.Awaiting(() => UploadUrlAsync()).Should().ThrowAsync<PlanLimitExceededException>();
    }

    [Theory]
    [InlineData("image/heic", 1000L, false)]
    [InlineData("application/pdf", 1000L, false)]
    [InlineData("", 1000L, false)]
    [InlineData("image/jpeg", 0L, false)]
    [InlineData("image/jpeg", 27_000_000L, false)]
    [InlineData("image/jpeg", 26_214_400L, true)]
    public void OnlyPictures_UpToTheSizeLimit(string type, long size, bool valid) =>
        new GetMessagePhotoUploadUrlValidator().Validate(new GetMessagePhotoUploadUrlQuery(Guid.NewGuid(), new PresignMessagePhotoRequest(type, size)))
            .IsValid.Should().Be(valid);

    // ── Sending ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Photos_AreKeptInOrder_AndTheListKnowsHowMany()
    {
        ChatMessagePhotoRequest[] photos = [Photo(800, 600), Photo(600, 800)];

        ChatMessageResponse sent = await SendAsync("  ", photos);

        sent.Body.Should().BeEmpty();
        sent.PhotoCount.Should().Be(2);
        _db.ChatMessagePhotos.OrderBy(p => p.Position).ToList()
            .Select(p => (p.ChatMessageId, p.ConversationId, p.StudioId, p.ImageUrl, p.Width, p.Height, p.Position))
            .Should().Equal(
                (sent.Id, _conversation.Id, _studio, photos[0].Url, 800, 600, 0),
                (sent.Id, _conversation.Id, _studio, photos[1].Url, 600, 800, 1));
        _db.Conversations.Single().LastMessagePhotoCount.Should().Be(2);

        await SendAsync("And words");
        _db.Conversations.Single().LastMessagePhotoCount.Should().Be(0);
    }

    [Fact]
    public async Task TheLiveEvent_NamesNoFile()
    {
        List<object?> pushed = [];
        await _realtime.NotifyUserAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<object>(pushed.Add), Arg.Any<CancellationToken>());

        await SendAsync("Look", Photo());

        pushed.Should().HaveCount(2);
        JsonSerializer.Serialize(pushed).Should().NotContain("/messages/").And.NotContain("invalid");
    }

    [Fact]
    public async Task OnlyAFileUploadedForThisConversation_CanBeSent()
    {
        Guid otherStudio = Guid.NewGuid();
        string file = $"{Guid.NewGuid():N}.jpg";
        string[] keys =
        [
            $"{_studio}/messages/{Guid.NewGuid()}/{file}",                  // another conversation
            $"{otherStudio}/messages/{_conversation.Id}/{file}",            // another studio
            $"{_studio}/clients/{Guid.NewGuid()}/photos/{file}",            // another kind of file
            $"{_studio}/messages/{_conversation.Id}/../../designs/d/{file}",
            $"{_studio}/messages/{_conversation.Id}/{file}/more.jpg",
            $"{_studio}/messages/{_conversation.Id}/notes.txt",
        ];
        foreach (string url in keys.Select(FakeStorage.PrivateRef).Append("https://elsewhere.test/a.jpg"))
        {
            await FluentActions.Awaiting(() => SendAsync("Look", new ChatMessagePhotoRequest(url, 10, 10)))
                .Should().ThrowAsync<BusinessRuleViolationException>(url).WithMessage("One of the photos was not uploaded for this message*");
        }
        _db.ChatMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task APhotoOfAnotherMessage_CannotBeSentAgain()
    {
        ChatMessagePhotoRequest photo = Photo();
        await SendAsync("First", photo);

        await FluentActions.Awaiting(() => SendAsync("Second", photo)).Should().ThrowAsync<BusinessRuleViolationException>();
        _db.ChatMessages.Should().ContainSingle();
    }

    [Fact]
    public void AMessage_NeedsTextOrAPhoto_AndTakesSixPhotosAtMost()
    {
        Validate("", 0).Should().ContainSingle().Which.ErrorMessage.Should().Be("Message cannot be empty.");
        Validate("", 1).Should().BeEmpty();
        Validate("Look", 6).Should().BeEmpty();
        Validate("Look", 7).Should().ContainSingle().Which.ErrorMessage.Should().Be("You can send up to 6 photos at a time.");
        Validate(new string('a', 2001), 1).Should().ContainSingle();

        ChatMessagePhotoRequest same = Photo();
        Validate("Look", same, same).Should().ContainSingle().Which.ErrorMessage.Should().Be("The same photo is in the message twice.");
        Validate("Look", new ChatMessagePhotoRequest("", 0, 10)).Should().HaveCount(2);
    }

    // ── Reading ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Reading_GivesSignedLinks_AndSaysHowManyThereWere()
    {
        await SendAsync("Look", Photo(), Photo());
        ChatMessagePhoto expired = _db.ChatMessagePhotos.OrderBy(p => p.Position).First();
        _db.ChatMessagePhotos.Remove(expired); // what the tenant filter does with a soft-deleted row
        await _db.SaveChangesAsync();
        As(_artist, "artist");

        ChatMessageResponse message = (await ReadAsync()).Single();

        message.PhotoCount.Should().Be(2);
        message.Photos.Should().ContainSingle().Which.Url.Should().StartWith($"https://signed.test/{FakeStorage.PrivateBucket}/{_studio}/messages/");
    }

    // ── Privacy requests ─────────────────────────────────────────────────────────

    [Fact]
    public async Task AnErasure_TakesThePhotos_AndACancelBringsBackOnlyThose()
    {
        Client client = await SeedClientAsync();
        await SendAsync("Look", Photo(), Photo());
        ChatMessagePhoto[] photos = [.. _db.ChatMessagePhotos.OrderBy(p => p.Position)];
        DateTime expiredAt = DateTime.UtcNow.AddDays(-3);
        photos[0].DeletedAt = expiredAt;
        await _db.SaveChangesAsync();
        IIdentityService identity = Substitute.For<IIdentityService>();

        await new RequestDataErasureHandler(_db, identity, _r2, NullLogger<RequestDataErasureHandler>.Instance)
            .Handle(new RequestDataErasureCommand(client.Id), default);
        photos[0].DeletedAt.Should().Be(expiredAt);
        photos[1].DeletedAt.Should().Be(client.ErasureRequestedAt).And.NotBeNull();
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await new CancelDataErasureHandler(_db, identity).Handle(new CancelDataErasureCommand(client.Id), default);
        photos[0].DeletedAt.Should().Be(expiredAt);
        photos[1].DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task TheExport_HasALinkToEachPhotoStillKept()
    {
        await SeedClientAsync();
        await SendAsync("Look", Photo(), Photo());
        _db.ChatMessagePhotos.OrderBy(p => p.Position).First().DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        ClientDataExportResponse export = await new ExportMyDataHandler(_db, _user, _r2, Substitute.For<IIdentityService>(), TwoStepOff.Create())
            .Handle(new ExportMyDataQuery(), default);

        export.Studios.Single().Conversations.Single().Messages.Single().PhotoUrls
            .Should().ContainSingle().Which.Should().StartWith("https://signed.test/");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private void As(Guid user, string role)
    {
        _user.UserId.Returns(user);
        _user.Role.Returns(role);
    }

    private ChatMessagePhotoRequest Photo(int width = 100, int height = 100) =>
        new(FakeStorage.PrivateRef($"{_studio}/messages/{_conversation.Id}/{Guid.NewGuid():N}.jpg"), width, height);

    private Task<PresignUploadResponse> UploadUrlAsync(string type = "image/jpeg") =>
        new GetMessagePhotoUploadUrlHandler(_db, _user, _settings, _r2, _limits, _jobs, NullLogger<GetMessagePhotoUploadUrlHandler>.Instance)
            .Handle(new GetMessagePhotoUploadUrlQuery(_conversation.Id, new PresignMessagePhotoRequest(type, 1000)), default);

    private Task<ChatMessageResponse> SendAsync(string body, params ChatMessagePhotoRequest[] photos) =>
        new SendChatMessageHandler(_db, _user, _tenant, _realtime, _jobs, _r2, _settings)
            .Handle(new SendChatMessageCommand(_conversation.Id, new SendChatMessageRequest(body, Photos: [.. photos])), default);

    private Task<List<ChatMessageResponse>> ReadAsync() =>
        new GetConversationMessagesHandler(_db, _user, _r2).Handle(new GetConversationMessagesQuery(_conversation.Id, null, 30), default);

    private List<ValidationFailure> Validate(string body, int photos) =>
        Validate(body, [.. Enumerable.Range(0, photos).Select(_ => Photo())]);

    private List<ValidationFailure> Validate(string body, params ChatMessagePhotoRequest[] photos) =>
        new SendChatMessageValidator(_tenant)
            .Validate(new SendChatMessageCommand(_conversation.Id, new SendChatMessageRequest(body, Photos: [.. photos]))).Errors;

    private async Task<Client> SeedClientAsync()
    {
        Client client = new() { StudioId = _studio, UserId = _client, FirstName = "Ana", LastName = "Demo", Email = "ana@example.test" };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();
        return client;
    }
}
