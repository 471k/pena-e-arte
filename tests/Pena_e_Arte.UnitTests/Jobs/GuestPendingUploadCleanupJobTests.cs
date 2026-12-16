using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Jobs;

public class GuestPendingUploadCleanupJobTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IR2Service _r2 = FakeStorage.Create("", OldAddress);

    private GuestPendingUploadCleanupJob CreateSut() =>
        new(_db, _r2, NullLogger<GuestPendingUploadCleanupJob>.Instance);

    private const string OldAddress = "https://old-worker.example.dev";
    private const string Prefix = "appointments/guest-pending/";

    [Fact]
    public async Task RunAsync_UnreferencedObjectOlderThan48h_IsDeleted()
    {
        R2ObjectInfo orphan = new($"{Prefix}s1/area/orphan.png", DateTime.UtcNow.AddHours(-72), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([orphan]);

        await CreateSut().RunAsync();

        await _r2.Received(1).DeleteAsync(StorageBucket.Private, orphan.Key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_ObjectYoungerThan48h_IsNotDeleted()
    {
        R2ObjectInfo fresh = new($"{Prefix}s1/area/fresh.png", DateTime.UtcNow.AddHours(-1), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([fresh]);

        await CreateSut().RunAsync();

        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_ObjectReferencedByAnAppointmentAttachment_IsNotDeleted()
    {
        string publicUrl = FakeStorage.PublicRef(Prefix + "s1/area/referenced.png");
        R2ObjectInfo referenced = new(Prefix + "s1/area/referenced.png", DateTime.UtcNow.AddHours(-72), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([referenced]);

        _db.AppointmentAttachments.Add(new AppointmentAttachment
        {
            StudioId = Guid.NewGuid(),
            AppointmentId = Guid.NewGuid(),
            ImageUrl = publicUrl,
        });
        await _db.SaveChangesAsync();

        await CreateSut().RunAsync();

        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_ObjectReferencedOnlyByItsOldAddress_IsNotDeleted()
    {
        // A booking saved before the bucket moved to media.tattooos.co keeps the Worker URL.
        string key = Prefix + "s1/area/before-the-move.png";
        string oldUrl = $"{OldAddress}/{key}";
        R2ObjectInfo referenced = new(key, DateTime.UtcNow.AddHours(-72), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([referenced]);

        _db.AppointmentAttachments.Add(new AppointmentAttachment
        {
            StudioId = Guid.NewGuid(),
            AppointmentId = Guid.NewGuid(),
            ImageUrl = oldUrl,
        });
        await _db.SaveChangesAsync();

        await CreateSut().RunAsync();

        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_MixOfOrphanedAndReferencedAndFresh_DeletesOnlyTheOrphan()
    {
        string referencedUrl = FakeStorage.PublicRef(Prefix + "s1/area/referenced.png");
        R2ObjectInfo orphan = new(Prefix + "s1/area/orphan.png", DateTime.UtcNow.AddHours(-72), 1024);
        R2ObjectInfo referenced = new(Prefix + "s1/area/referenced.png", DateTime.UtcNow.AddHours(-72), 1024);
        R2ObjectInfo fresh = new(Prefix + "s1/area/fresh.png", DateTime.UtcNow.AddHours(-1), 1024);

        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([orphan, referenced, fresh]);

        _db.AppointmentAttachments.Add(new AppointmentAttachment
        {
            StudioId = Guid.NewGuid(),
            AppointmentId = Guid.NewGuid(),
            ImageUrl = referencedUrl,
        });
        await _db.SaveChangesAsync();

        await CreateSut().RunAsync();

        await _r2.Received(1).DeleteAsync(StorageBucket.Private, orphan.Key, Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(StorageBucket.Private, referenced.Key, Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(StorageBucket.Private, fresh.Key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_NoObjectsUnderPrefix_DoesNotCallDelete()
    {
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([]);

        await CreateSut().RunAsync();

        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_OneDeleteFails_StillProcessesRemainingObjects()
    {
        R2ObjectInfo failing = new(Prefix + "s1/area/failing.png", DateTime.UtcNow.AddHours(-72), 1024);
        R2ObjectInfo succeeding = new(Prefix + "s1/area/succeeding.png", DateTime.UtcNow.AddHours(-72), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([failing, succeeding]);
        _r2.DeleteAsync(StorageBucket.Private, failing.Key, Arg.Any<CancellationToken>())
           .Returns<Task>(_ => throw new InvalidOperationException("storage unavailable"));

        Func<Task> act = () => CreateSut().RunAsync();

        await act.Should().NotThrowAsync();
        await _r2.Received(1).DeleteAsync(StorageBucket.Private, succeeding.Key, Arg.Any<CancellationToken>());
    }

    // RUN12: guest uploads are private since RUN10, and the move left none in the public bucket.
    [Fact]
    public async Task RunAsync_ListsOnlyThePrivateBucket()
    {
        R2ObjectInfo orphan = new($"{Prefix}s1/area/orphan.png", DateTime.UtcNow.AddHours(-72), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([orphan]);

        await CreateSut().RunAsync();

        await _r2.Received(1).ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().ListByPrefixAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.Received(1).DeleteAsync(StorageBucket.Private, orphan.Key, Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // A row saved before RUN10 keeps its public or older address although its file is now in the private bucket.
    [Theory]
    [InlineData("private")]
    [InlineData("public")]
    [InlineData("old")]
    public async Task RunAsync_ARowProtectsItsPrivateFile_WhateverFormItsReferenceHas(string form)
    {
        R2ObjectInfo referenced = new($"{Prefix}s1/area/a.png", DateTime.UtcNow.AddHours(-72), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([referenced]);
        string reference = form switch
        {
            "private" => FakeStorage.PrivateRef(referenced.Key),
            "public" => FakeStorage.PublicRef(referenced.Key),
            _ => $"{OldAddress}/{referenced.Key}",
        };
        _db.AppointmentAttachments.Add(new AppointmentAttachment
        {
            StudioId = Guid.NewGuid(),
            AppointmentId = Guid.NewGuid(),
            ImageUrl = reference,
        });
        await _db.SaveChangesAsync();

        await CreateSut().RunAsync();

        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // A guest whose email has an account gets the booking kept as a draft for seven days, past the 48 hours here.
    [Fact]
    public async Task RunAsync_ObjectReferencedOnlyByASavedDraft_IsNotDeleted()
    {
        R2ObjectInfo referenced = new($"{Prefix}s1/area/draft.png", DateTime.UtcNow.AddHours(-72), 1024);
        _r2.ListByPrefixAsync(StorageBucket.Private, Prefix, Arg.Any<CancellationToken>()).Returns([referenced]);
        _db.BookingDraftAttachments.Add(new BookingDraftAttachment
        {
            StudioId = Guid.NewGuid(),
            DraftId = Guid.NewGuid(),
            ImageUrl = FakeStorage.PublicRef(referenced.Key),
        });
        await _db.SaveChangesAsync();

        await CreateSut().RunAsync();

        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
