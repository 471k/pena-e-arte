using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Files.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Files;

public class GetPresignedUploadUrlHandlerTests
{
    private const string StorageFullMessage =
        "This studio's plan allows up to 1 GB of storage. Upgrade the plan to continue.";

    private readonly IR2Service _r2 = Substitute.For<IR2Service>();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IPlanLimitService _planLimits = Substitute.For<IPlanLimitService>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly Guid _studioId = Guid.NewGuid();

    public GetPresignedUploadUrlHandlerTests() =>
        _tenant.StudioId.Returns(_studioId);

    private GetPresignedUploadUrlHandler CreateSut(FakeCurrentUser? user = null) =>
        new(_r2, _tenant, user ?? FakeCurrentUser.Owner(), _planLimits, _jobs,
            NullLogger<GetPresignedUploadUrlHandler>.Instance);

    private static GetPresignedUploadUrlQuery BookingPhoto() =>
        new(new PresignUploadRequest("appointments/pending/session/Reference/photo.png", "image/png", 1024));

    private void StorageIsFull()
    {
        _planLimits.EnsureWithinLimitAsync(QuotaType.StorageBytes, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException(StorageFullMessage));
        _planLimits.EnsureWithinLimitAsync(Arg.Any<Guid>(), QuotaType.StorageBytes, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException(StorageFullMessage));
    }

    // E9 gap 1 (9 Dec 2026): the pipeline check can't tell a client from staff, so the handler checks itself.
    [Fact]
    public void GetPresignedUploadUrlQuery_IsNotPipelineQuotaChecked()
    {
        typeof(IQuotaCheckedCommand).IsAssignableFrom(typeof(GetPresignedUploadUrlQuery)).Should().BeFalse();
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("admin")]
    public async Task Handle_StaffOverTheStorageLimit_IsStillRefused_AndNoUrlIsMade(string role)
    {
        StorageIsFull();

        Func<Task> act = () => CreateSut(new FakeCurrentUser(Guid.NewGuid(), role)).Handle(BookingPhoto(), default);

        await act.Should().ThrowAsync<PlanLimitExceededException>().WithMessage(StorageFullMessage);
        await _r2.DidNotReceiveWithAnyArgs().GeneratePresignedUploadUrlAsync(default!, default!, default, default);
        _jobs.DidNotReceiveWithAnyArgs().EnqueueStorageCapNotice(default);
    }

    [Fact]
    public async Task Handle_ClientOverTheStorageLimit_GetsTheUrl_AndTheOwnerNoticeIsEnqueued()
    {
        StorageIsFull();
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        PresignUploadResponse result = await CreateSut(FakeCurrentUser.Client()).Handle(BookingPhoto(), default);

        result.UploadUrl.Should().Be("upload");
        _jobs.Received(1).EnqueueStorageCapNotice(_studioId);
    }

    [Fact]
    public async Task Handle_ClientUnderTheStorageLimit_EnqueuesNoNotice()
    {
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        await CreateSut(FakeCurrentUser.Client()).Handle(BookingPhoto(), default);

        await _planLimits.Received(1).EnsureWithinLimitAsync(_studioId, QuotaType.StorageBytes, Arg.Any<CancellationToken>());
        _jobs.DidNotReceiveWithAnyArgs().EnqueueStorageCapNotice(default);
    }

    [Fact]
    public async Task Handle_ClientOverTheLimit_WhenTheNoticeCannotBeEnqueued_StillGetsTheUrl()
    {
        StorageIsFull();
        _jobs.When(j => j.EnqueueStorageCapNotice(Arg.Any<Guid>())).Do(_ => throw new InvalidOperationException("storage down"));
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        PresignUploadResponse result = await CreateSut(FakeCurrentUser.Client()).Handle(BookingPhoto(), default);

        result.UploadUrl.Should().Be("upload");
    }

    [Fact]
    public async Task Handle_ValidRequest_ReturnsBothUrls()
    {
        const string uploadUrl = "https://account.r2.cloudflarestorage.com/bucket/key?sig=abc";
        const string publicUrl = "https://cdn.example.com/studio-id/designs/photo.png";

        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns((uploadUrl, publicUrl));

        PresignUploadResponse result = await CreateSut().Handle(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("designs/photo.png", "image/png", 1024)),
            default);

        result.UploadUrl.Should().Be(uploadUrl);
        result.PublicUrl.Should().Be(publicUrl);
    }

    [Fact]
    public async Task Handle_ValidRequest_PrefixesFolderWithStudioIdAndGeneratesServerFileName()
    {
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        await CreateSut().Handle(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("designs/photo.png", "image/png", 1024)),
            default);

        await _r2.Received(1).GeneratePresignedUploadUrlAsync(
            Arg.Is<string>(key => Regex.IsMatch(
                key, $@"^{Regex.Escape(_studioId.ToString())}/designs/[0-9a-f]{{32}}\.png$")),
            "image/png",
            Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ObjectKeyWithLeadingSlash_StripsSlashBeforePrefixing()
    {
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        await CreateSut().Handle(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("/designs/photo.png", "image/png", 1024)),
            default);

        await _r2.Received(1).GeneratePresignedUploadUrlAsync(
            Arg.Is<string>(key => Regex.IsMatch(
                key, $@"^{Regex.Escape(_studioId.ToString())}/designs/[0-9a-f]{{32}}\.png$")),
            "image/png",
            Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ObjectKeyWithNoFolderPrefix_ScopesDirectlyUnderStudioId()
    {
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        await CreateSut().Handle(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("file.bin", "image/png", 1024)),
            default);

        await _r2.Received(1).GeneratePresignedUploadUrlAsync(
            Arg.Is<string>(key => Regex.IsMatch(
                key, $@"^{Regex.Escape(_studioId.ToString())}/[0-9a-f]{{32}}\.png$")),
            "image/png",
            Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TwoRequestsWithIdenticalFolderPrefix_ProduceDifferentObjectKeys()
    {
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        GetPresignedUploadUrlHandler sut = CreateSut();
        await sut.Handle(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("designs/photo.png", "image/png", 1024)),
            default);
        await sut.Handle(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("designs/photo.png", "image/png", 1024)),
            default);

        List<string> capturedKeys = _r2.ReceivedCalls()
            .Select(call => (string)call.GetArguments()[0]!)
            .ToList();

        capturedKeys.Should().HaveCount(2);
        capturedKeys[0].Should().NotBe(capturedKeys[1]);
    }

    [Theory]
    [InlineData("image/jpeg", "jpg")]
    [InlineData("image/png", "png")]
    [InlineData("image/webp", "webp")]
    [InlineData("application/pdf", "pdf")]
    public async Task Handle_AllowedContentType_GeneratedKeyExtensionMatchesContentType(
        string contentType, string expectedExtension)
    {
        _r2.GeneratePresignedUploadUrlAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(("upload", "public"));

        await CreateSut().Handle(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("uploads/anything.exe", contentType, 1024)),
            default);

        await _r2.Received(1).GeneratePresignedUploadUrlAsync(
            Arg.Is<string>(key => key.EndsWith($".{expectedExtension}", StringComparison.Ordinal)),
            contentType,
            1024L, Arg.Any<CancellationToken>());
    }
}
