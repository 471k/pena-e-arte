using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Appointments.ClientImages;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>
/// PB1: a client adds reference images to their own upcoming appointment. Both routes answer 404 for anything that
/// is not the caller's own open appointment, build the storage folder themselves, hold the booking form's limit and
/// tell the artist without naming the client.
/// </summary>
public class MyAppointmentImagesTests
{
    private const string Cdn = "https://cdn.test/";
    private const string ClientFirstName = "Zamira";
    private const string ClientLastName = "Hoxhaj";
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IR2Service _r2 = Substitute.For<IR2Service>();
    private readonly IPlanLimitService _planLimits = Substitute.For<IPlanLimitService>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly ListLogger<AddMyAppointmentImagesHandler> _logger = new();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _studioId = Guid.NewGuid();

    public MyAppointmentImagesTests()
    {
        _currentUser.UserId.Returns(_userId);
        _currentUser.Role.Returns("client");
        _r2.IsR2Url(Arg.Any<string>()).Returns(call => call.Arg<string>().StartsWith(Cdn, StringComparison.Ordinal));
        _r2.TryGetObjectKey(Arg.Any<string>()).Returns(call =>
            call.Arg<string>().StartsWith(Cdn, StringComparison.Ordinal) ? call.Arg<string>()[Cdn.Length..] : null);
        _r2.GeneratePresignedUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(call => ($"https://upload.test/{call.ArgAt<string>(0)}", $"{Cdn}{call.ArgAt<string>(0)}"));
        _db.Studios.Add(new Studio
        {
            Id = _studioId,
            Name = "Ink Studio",
            Slug = _studioId.ToString("N")[..8],
            OwnerEmail = "owner@ink.test",
            Timezone = "Europe/Tirane",
        });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    private Task<PresignUploadResponse> Presign(Guid id, string contentType = "image/jpeg") =>
        new GetMyAppointmentImageUploadUrlHandler(_db, _currentUser, _r2, _planLimits, new FixedTimeProvider(Now), _jobs,
                NullLogger<GetMyAppointmentImageUploadUrlHandler>.Instance)
            .Handle(new GetMyAppointmentImageUploadUrlQuery(id, new PresignMyAppointmentImageRequest(contentType, 1024)), default);

    private Task<IReadOnlyList<AppointmentAttachmentResponse>> Attach(Guid id, params string[] urls) =>
        new AddMyAppointmentImagesHandler(_db, _currentUser, _r2, _realtime, new FixedTimeProvider(Now), _logger)
            .Handle(new AddMyAppointmentImagesCommand(id, new AddMyAppointmentImagesRequest(urls)), default);

    private string OwnUrl(Guid appointmentId, string file = "a.jpg") =>
        $"{Cdn}{MyAppointmentImageRules.KeyPrefix(_studioId, appointmentId)}{file}";

    // ── Ownership and state: always 404 ──────────────────────────────────────────────────────────────────────────────

    public static TheoryData<string> NotOpenCases => new() { "another client's", "past", "cancelled", "completed", "no-show", "missing" };

    [Theory]
    [MemberData(nameof(NotOpenCases))]
    public async Task BothRoutes_Answer404_ForAnythingButTheCallersOwnUpcomingAppointment(string which)
    {
        Guid mine = await SeedClient(_userId);
        Guid someoneElse = await SeedClient(Guid.NewGuid());
        Guid id = which switch
        {
            "another client's" => await SeedAppointment(someoneElse, Now.UtcDateTime.AddDays(5)),
            "past" => await SeedAppointment(mine, Now.UtcDateTime.AddMinutes(-1)),
            "cancelled" => await SeedAppointment(mine, Now.UtcDateTime.AddDays(5), status: AppointmentStatus.Cancelled),
            "completed" => await SeedAppointment(mine, Now.UtcDateTime.AddDays(5), status: AppointmentStatus.Completed),
            "no-show" => await SeedAppointment(mine, Now.UtcDateTime.AddDays(5), status: AppointmentStatus.NoShow),
            _ => Guid.NewGuid(),
        };

        Func<Task> presign = () => Presign(id);
        Func<Task> attach = () => Attach(id, OwnUrl(id));

        await presign.Should().ThrowAsync<NotFoundException>();
        await attach.Should().ThrowAsync<NotFoundException>();
        await _r2.DidNotReceiveWithAnyArgs().GeneratePresignedUploadUrlAsync(default!, default!, default, default);
        (await _db.AppointmentAttachments.CountAsync()).Should().Be(0);
        (await _db.NotificationLogs.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending)]
    [InlineData(AppointmentStatus.Confirmed)]
    public async Task PendingAndConfirmedUpcomingAppointments_AreOpen(AppointmentStatus status)
    {
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddHours(1), status: status);

        PresignUploadResponse url = await Presign(id);
        IReadOnlyList<AppointmentAttachmentResponse> images = await Attach(id, url.PublicUrl);

        images.Should().ContainSingle().Which.Should().Be(new AppointmentAttachmentResponse(url.PublicUrl, "Reference"));
    }

    // ── The upload URL: the folder is the server's ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("image/jpeg", ".jpg")]
    [InlineData("image/png", ".png")]
    [InlineData("image/webp", ".webp")]
    public async Task UploadKey_IsBuiltByTheServerFromTheAppointmentAlone(string contentType, string extension)
    {
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5));

        PresignUploadResponse first = await Presign(id, contentType);
        PresignUploadResponse second = await Presign(id, contentType);

        string prefix = $"{_studioId}/appointments/{id}/reference/";
        string key = first.PublicUrl[Cdn.Length..];
        key.Should().StartWith(prefix).And.EndWith(extension);
        key[prefix.Length..].Should().MatchRegex("^[0-9a-f]{32}\\.[a-z]+$", "the file name is a server-made id, with no part chosen by the caller");
        second.PublicUrl.Should().NotBe(first.PublicUrl);
        await _planLimits.Received(2).EnsureWithinLimitAsync(_studioId, QuotaType.StorageBytes, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void TheRequest_CarriesNothingButTheContentTypeAndTheFileSize()
    {
        // The general presign request has an ObjectKey the caller fills in; this one must never grow one.
        // SizeBytes (7 Dec 2026) says how big the image is; it decides nothing about where it is stored.
        typeof(PresignMyAppointmentImageRequest).GetProperties().Select(p => p.Name)
            .Should().Equal("ContentType", "SizeBytes");
    }

    [Fact]
    public async Task UploadUrl_IsSignedForTheSizeTheClientDeclared()
    {
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddHours(1));

        await Presign(id);

        await _r2.Received(1).GeneratePresignedUploadUrlAsync(
            Arg.Any<string>(), "image/jpeg", 1024L, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("image/gif")]
    [InlineData("image/svg+xml")]
    [InlineData("")]
    public void UploadValidator_AcceptsOnlyTheBookingFormsImageTypes(string contentType)
    {
        GetMyAppointmentImageUploadUrlValidator validator = new();

        validator.Validate(new GetMyAppointmentImageUploadUrlQuery(Guid.NewGuid(), new PresignMyAppointmentImageRequest(contentType, 1024)))
            .IsValid.Should().BeFalse();
        validator.Validate(new GetMyAppointmentImageUploadUrlQuery(Guid.NewGuid(), new PresignMyAppointmentImageRequest("image/webp", 1024)))
            .IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task UploadUrl_IsRefusedOnceTheAppointmentHasTheBookingLimit()
    {
        MyAppointmentImageRules.MaxReferenceImages.Should().Be(BookingContentValidationRules.MaxImagesPerCategory);
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5));
        await SeedAttachments(id, AppointmentAttachmentCategory.Reference, MyAppointmentImageRules.MaxReferenceImages);

        Func<Task> act = () => Presign(id);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage("*already has 6 reference images*");
        await _r2.DidNotReceiveWithAnyArgs().GeneratePresignedUploadUrlAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task APlanLimitRefusal_ComesAfterTheOwnershipCheck_SoItNeverAnswersForSomeoneElsesAppointment()
    {
        _planLimits.EnsureWithinLimitAsync(Arg.Any<Guid>(), Arg.Any<QuotaType>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException("Storage is full."));
        await SeedClient(_userId);
        Guid theirs = await SeedAppointment(await SeedClient(Guid.NewGuid()), Now.UtcDateTime.AddDays(5));

        Func<Task> act = () => Presign(theirs);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    // E9 gap 1 (9 Dec 2026): a client is never refused for the studio's storage limit; the owner is told instead.
    [Fact]
    public async Task OverTheStorageLimit_TheClientStillGetsTheUploadUrl_AndTheOwnerNoticeIsEnqueued()
    {
        _planLimits.EnsureWithinLimitAsync(_studioId, QuotaType.StorageBytes, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException("This studio's plan allows up to 1 GB of storage. Upgrade the plan to continue."));
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5));

        PresignUploadResponse result = await Presign(id);

        result.PublicUrl.Should().StartWith($"{Cdn}{MyAppointmentImageRules.KeyPrefix(_studioId, id)}");
        _jobs.Received(1).EnqueueStorageCapNotice(_studioId);
    }

    [Fact]
    public async Task UnderTheStorageLimit_NoOwnerNoticeIsEnqueued()
    {
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5));

        await Presign(id);

        _jobs.DidNotReceiveWithAnyArgs().EnqueueStorageCapNotice(default);
    }

    // ── Attaching ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnImageFromAnotherAppointmentsOrStudiosFolder_IsRefused_AndNothingIsSaved()
    {
        Guid clientId = await SeedClient(_userId);
        Guid id = await SeedAppointment(clientId, Now.UtcDateTime.AddDays(5));
        Guid myOther = await SeedAppointment(clientId, Now.UtcDateTime.AddDays(9));
        string[] foreign =
        [
            OwnUrl(myOther),
            $"{Cdn}{Guid.NewGuid()}/appointments/{id}/reference/a.jpg",
            $"{Cdn}{_studioId}/appointments/pending/session/reference/a.jpg",
            $"{Cdn}{_studioId}/appointments/{id}/reference-other/a.jpg",
            "https://elsewhere.test/a.jpg",
        ];

        foreach (string url in foreign)
        {
            Func<Task> act = () => Attach(id, OwnUrl(id), url);
            await act.Should().ThrowAsync<BusinessRuleViolationException>($"{url} was not uploaded for this appointment");
        }

        (await _db.AppointmentAttachments.CountAsync()).Should().Be(0);
        (await _db.NotificationLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AttachValidator_RefusesAnEmptyList_TooMany_AndNonStorageUrls()
    {
        AddMyAppointmentImagesValidator validator = new(_r2);
        Guid id = Guid.NewGuid();
        AddMyAppointmentImagesCommand Command(params string[] urls) => new(id, new AddMyAppointmentImagesRequest(urls));

        (await validator.ValidateAsync(Command())).IsValid.Should().BeFalse();
        (await validator.ValidateAsync(Command("https://elsewhere.test/a.jpg"))).IsValid.Should().BeFalse();
        (await validator.ValidateAsync(Command(Enumerable.Range(0, 7).Select(i => OwnUrl(id, $"{i}.jpg")).ToArray())))
            .IsValid.Should().BeFalse();
        (await validator.ValidateAsync(Command(OwnUrl(id)))).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task TheLimitCountsWhatIsAlreadyThere_AreaPhotosDoNotCount_AndARefusalSavesNothing()
    {
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5));
        await SeedAttachments(id, AppointmentAttachmentCategory.Reference, 4);
        await SeedAttachments(id, AppointmentAttachmentCategory.AreaPhoto, 6);

        Func<Task> tooMany = () => Attach(id, OwnUrl(id, "1.jpg"), OwnUrl(id, "2.jpg"), OwnUrl(id, "3.jpg"));
        (await tooMany.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage("*can take 2 more reference images*");
        (await ReferenceCount(id)).Should().Be(4);

        IReadOnlyList<AppointmentAttachmentResponse> images = await Attach(id, OwnUrl(id, "1.jpg"), OwnUrl(id, "2.jpg"));
        images.Should().HaveCount(6).And.OnlyContain(i => i.Category == "Reference");

        Func<Task> full = () => Attach(id, OwnUrl(id, "3.jpg"));
        (await full.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage("*already has 6 reference images*");
    }

    [Fact]
    public async Task SendingTheSameImagesAgain_AddsNothing_AndDoesNotTellTheArtistTwice()
    {
        Guid artistId = await SeedArtist(Guid.NewGuid());
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5), artistId);

        await Attach(id, OwnUrl(id, "1.jpg"), OwnUrl(id, "1.jpg"));
        IReadOnlyList<AppointmentAttachmentResponse> again = await Attach(id, OwnUrl(id, "1.jpg"));

        again.Should().ContainSingle();
        (await ReferenceCount(id)).Should().Be(1);
        (await _db.NotificationLogs.CountAsync()).Should().Be(1);
    }

    // ── Telling the artist ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheArtistGetsOneInAppNotice_ThatNamesTheAppointmentByItsTime_NotTheClient()
    {
        Guid artistId = await SeedArtist(Guid.NewGuid());
        // 14:30 UTC on 10 Dec is 15:30 in Tirane.
        Guid id = await SeedAppointment(
            await SeedClient(_userId), new DateTime(2026, 12, 10, 14, 30, 0, DateTimeKind.Utc), artistId);

        await Attach(id, OwnUrl(id, "1.jpg"), OwnUrl(id, "2.jpg"));

        NotificationLog notice = await _db.NotificationLogs.SingleAsync();
        notice.Should().BeEquivalentTo(new
        {
            StudioId = _studioId,
            RecipientId = (Guid?)artistId,
            RecipientType = NotificationRecipientType.Artist,
            Channel = NotificationChannel.InApp,
            Subject = "New reference image from your client",
            Body = "Your client added 2 reference images to the appointment on Thu, 10 Dec 2026 at 15:30. Open the appointment to see them.",
            SentAt = (DateTime?)Now.UtcDateTime,
            IsSuccess = true,
            AppointmentId = (Guid?)id,
        });
        // The bell listens on the studio's notification group and asks the server whether the row is its own; the
        // chat hub (NotifyUserAsync) would reach no bell. The pushed payload names nobody.
        await _realtime.Received(1).NotifyStudioAsync(
            _studioId, "NotificationReceived",
            Arg.Is<object>(payload => ((NotificationLogResponse)payload).Id == notice.Id
                && ((NotificationLogResponse)payload).RecipientName == null),
            Arg.Any<CancellationToken>());
        await _realtime.DidNotReceiveWithAnyArgs().NotifyUserAsync(default, default!, default!, default);

        string everythingWritten = string.Join("\n", _logger.Entries.Select(e => e.Message).Append(notice.Subject).Append(notice.Body));
        everythingWritten.Should().NotContain(ClientFirstName).And.NotContain(ClientLastName).And.NotContain("@").And.NotContain(Cdn);
    }

    [Fact]
    public async Task WithNoArtistAssignedYet_TheNoticeGoesToTheStudio()
    {
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5));

        await Attach(id, OwnUrl(id));

        NotificationLog notice = await _db.NotificationLogs.SingleAsync();
        notice.RecipientType.Should().Be(NotificationRecipientType.Studio);
        notice.RecipientId.Should().Be(_studioId);
        notice.Body.Should().StartWith("Your client added a reference image to the appointment on ");
        await _realtime.Received(1).NotifyStudioAsync(
            _studioId, "NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ALivePushThatFails_DoesNotFailTheUpload()
    {
        _realtime.NotifyStudioAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("hub down"));
        Guid artistId = await SeedArtist(Guid.NewGuid());
        Guid id = await SeedAppointment(await SeedClient(_userId), Now.UtcDateTime.AddDays(5), artistId);

        IReadOnlyList<AppointmentAttachmentResponse> images = await Attach(id, OwnUrl(id));

        images.Should().ContainSingle();
        (await _db.NotificationLogs.CountAsync()).Should().Be(1);
    }

    // ── Readiness ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Readiness_OffersTheImageAsAnAction_ThenFlipsToDoneOnceOneIsAttached()
    {
        Guid clientId = await SeedClient(_userId);
        Service service = new() { StudioId = _studioId, Name = "Session", DurationMinutes = 120, IsActive = true, RequiresReferenceImage = true };
        _db.Services.Add(service);
        await _db.SaveChangesAsync();
        Guid id = await SeedAppointment(clientId, DateTime.UtcNow.AddDays(5), serviceId: service.Id);
        GetMyAppointmentHandler page = new(
            _db, _currentUser, Substitute.For<IIdentityService>(), Substitute.For<INotificationPreferenceService>());

        AppointmentReadinessItemResponse before = (await page.Handle(new GetMyAppointmentQuery(id), default)).Readiness.Single();
        before.Should().BeEquivalentTo(new
        {
            Key = "ReferenceImage",
            ActionLabel = "Add a reference image",
            Satisfied = false,
            Available = true,
            Destination = $"/my-appointments/{id}#reference-images",
            Note = (string?)null,
        });

        // The handlers' clock is the test's; the appointment is seeded from the real one because the page reads it.
        await new AddMyAppointmentImagesHandler(_db, _currentUser, _r2, _realtime, TimeProvider.System, _logger)
            .Handle(new AddMyAppointmentImagesCommand(id, new AddMyAppointmentImagesRequest([OwnUrl(id)])), default);
        _db.ChangeTracker.Clear();

        AppointmentReadinessItemResponse after = (await page.Handle(new GetMyAppointmentQuery(id), default)).Readiness.Single();
        after.Should().BeEquivalentTo(new { Satisfied = true, Available = false, Destination = (string?)null });
    }

    // ── Seeding ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private Task<int> ReferenceCount(Guid appointmentId) => _db.AppointmentAttachments
        .CountAsync(x => x.AppointmentId == appointmentId && x.Category == AppointmentAttachmentCategory.Reference);

    private async Task<Guid> SeedClient(Guid userId)
    {
        Client client = new()
        {
            StudioId = _studioId,
            UserId = userId,
            FirstName = ClientFirstName,
            LastName = ClientLastName,
            Email = $"{Guid.NewGuid():N}@c.test",
        };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return client.Id;
    }

    private async Task<Guid> SeedArtist(Guid userId)
    {
        Artist artist = new()
        {
            StudioId = _studioId,
            UserId = userId,
            IsActive = true,
            FirstName = "Ari",
            LastName = "Kola",
            Email = $"{Guid.NewGuid():N}@a.test",
        };
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return artist.Id;
    }

    private async Task<Guid> SeedAppointment(
        Guid clientId, DateTime date, Guid? artistId = null, AppointmentStatus status = AppointmentStatus.Confirmed,
        Guid? serviceId = null)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ClientId = clientId,
            ArtistId = artistId,
            ServiceId = serviceId,
            Date = date,
            EndDate = date.AddMinutes(120),
            DurationMinutes = 120,
            Status = status,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }

    private async Task SeedAttachments(Guid appointmentId, AppointmentAttachmentCategory category, int count)
    {
        for (int i = 0; i < count; i++)
        {
            _db.AppointmentAttachments.Add(new AppointmentAttachment
            {
                StudioId = _studioId,
                AppointmentId = appointmentId,
                ImageUrl = $"{Cdn}{_studioId}/appointments/pending/s/{category}/{i}.jpg",
                Category = category,
                UploadedAt = Now.UtcDateTime.AddDays(-1),
            });
        }

        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }
}
