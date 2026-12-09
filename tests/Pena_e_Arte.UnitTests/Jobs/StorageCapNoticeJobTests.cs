using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Jobs;

/// <summary>E9 gap 1 (9 Dec 2026): a client upload went through over the storage limit; the owner hears at most once
/// per UTC day per studio. A failed send is recorded and tried again by the next upload.</summary>
public class StorageCapNoticeJobTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _settings = Substitute.For<IAppSettings>();
    private readonly CurrentTenantService _tenant = new();
    private readonly Guid _studioId = Guid.NewGuid();

    public StorageCapNoticeJobTests()
    {
        _settings.BaseUrl.Returns("https://app.example.test");
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Ink & <Co>", Slug = $"s-{_studioId:N}", OwnerEmail = "owner@example.com" });
        _db.SaveChanges();
    }

    private StorageCapNoticeJob CreateSut(DateTimeOffset? at = null) =>
        new(_db, _notifications, _settings, _tenant, new FixedTimeProvider(at ?? Now), NullLogger<StorageCapNoticeJob>.Instance);

    private Task EmailsSent(int times) => _notifications.Received(times).SendEmailAsync(
        "owner@example.com", StorageCapNoticeJob.Subject, Arg.Any<string>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task FirstClientUploadOverTheCap_EmailsTheOwner_WithTheAgreedSentence_AndLogsIt()
    {
        await CreateSut().SendAsync(_studioId);

        await _notifications.Received(1).SendEmailAsync(
            "owner@example.com", StorageCapNoticeJob.Subject,
            Arg.Is<string>(b => b.Contains("Clients can still book with photos, but you can't upload new files until you free space or upgrade.")
                                && b.Contains("You're over your storage limit")
                                && b.Contains("https://app.example.test/billing")
                                && b.Contains("Ink &amp; &lt;Co&gt;")),
            Arg.Any<CancellationToken>());
        NotificationLog log = _db.NotificationLogs.Single();
        log.StudioId.Should().Be(_studioId);
        log.RecipientType.Should().Be(NotificationRecipientType.Studio);
        log.Channel.Should().Be(NotificationChannel.Email);
        log.Subject.Should().Be(StorageCapNoticeJob.Subject);
        log.IsSuccess.Should().BeTrue();
        log.SentAt.Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public async Task MoreUploadsTheSameUtcDay_SendNoSecondEmail()
    {
        await CreateSut().SendAsync(_studioId);
        await CreateSut(Now.AddHours(5)).SendAsync(_studioId);
        await CreateSut(Now.AddHours(11).AddMinutes(59)).SendAsync(_studioId);

        await EmailsSent(1);
    }

    [Fact]
    public async Task TheNextUtcDay_TheOwnerIsEmailedAgain()
    {
        await CreateSut().SendAsync(_studioId);
        await CreateSut(Now.AddHours(12)).SendAsync(_studioId); // 00:00 UTC the next day

        await EmailsSent(2);
    }

    [Fact]
    public async Task AnotherStudiosNoticeToday_DoesNotStopThisOne()
    {
        Guid other = Guid.NewGuid();
        _db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = other,
            RecipientId = other,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = StorageCapNoticeJob.Subject,
            Body = "x",
            SentAt = Now.UtcDateTime.AddHours(-1),
            IsSuccess = true,
        });
        await _db.SaveChangesAsync();

        await CreateSut().SendAsync(_studioId);

        await EmailsSent(1);
    }

    [Fact]
    public async Task AFailedSend_IsRecorded_AndTheNextUploadTriesAgain()
    {
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("mail down"));
        await CreateSut().SendAsync(_studioId);
        _db.NotificationLogs.Single().IsSuccess.Should().BeFalse();

        _notifications.ClearReceivedCalls();
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        await CreateSut(Now.AddMinutes(10)).SendAsync(_studioId);

        await EmailsSent(1);
    }

    [Fact]
    public async Task NoOwnerEmail_NothingIsSentOrLogged()
    {
        Guid bare = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = bare, Name = "Bare", Slug = $"s-{bare:N}", OwnerEmail = "" });
        await _db.SaveChangesAsync();

        await CreateSut().SendAsync(bare);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        _db.NotificationLogs.Should().BeEmpty();
    }

    [Fact]
    public async Task TheTenantIsClearedAfterTheRun()
    {
        await CreateSut().SendAsync(_studioId);

        _tenant.IsSet.Should().BeFalse();
    }
}
