using FluentAssertions;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

public class MoveFilesToPrivateStorageTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private static readonly string Consent = $"consent/{Studio}/{Guid.NewGuid()}.pdf";
    private static readonly string Photo = $"{Studio}/clients/{Guid.NewGuid()}/photos/{Guid.NewGuid()}.jpg";
    private static readonly string Design = $"{Studio}/designs/{Guid.NewGuid()}.png";
    private static readonly string Evidence = $"{Studio}/conduct-reports/pending/{Guid.NewGuid()}.png";
    private static readonly string Feedback = $"{Studio}/feedback/pending/{Guid.NewGuid()}.png";
    private const string Report = "reports/industry/2026-11.json";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly MemoryBuckets _buckets = new();

    private Task<StorageMoveResponse> Run(int step, StorageMoveMode mode, ILogger<MoveFilesToPrivateStorageHandler>? logger = null) =>
        new MoveFilesToPrivateStorageHandler(_db, _buckets.R2, logger ?? NullLogger<MoveFilesToPrivateStorageHandler>.Instance)
            .Handle(new MoveFilesToPrivateStorageCommand(new MoveFilesToPrivateStorageRequest(step, mode.ToString())), default);

    private ConsentForm AddConsent(string key, DateTime? deletedAt = null)
    {
        ConsentForm form = new() { StudioId = Studio, ClientId = Guid.NewGuid(), FileUrl = FakeStorage.PublicRef(key), DeletedAt = deletedAt };
        _db.ConsentForms.Add(form);
        _db.SaveChanges();
        _buckets.Put(StorageBucket.Public, key, $"bytes of {key}");
        return form;
    }

    private DesignRevision AddDesign(string key)
    {
        DesignRevision revision = new() { StudioId = Studio, DesignId = Guid.NewGuid(), FileUrl = FakeStorage.PublicRef(key) };
        _db.DesignRevisions.Add(revision);
        _db.SaveChanges();
        _buckets.Put(StorageBucket.Public, key, $"bytes of {key}");
        return revision;
    }

    [Fact]
    public async Task Move_CopiesChecksRewritesThenDeletesThePublicCopy()
    {
        ConsentForm form = AddConsent(Consent);
        TattooRecord record = new()
        {
            StudioId = Studio,
            ClientId = Guid.NewGuid(),
            ArtistId = Guid.NewGuid(),
            Description = "d",
            BodyLocation = "Arm",
            PhotoUrls = ["https://elsewhere.test/mine.jpg", FakeStorage.PublicRef(Photo)],
        };
        _db.TattooRecords.Add(record);
        ConductReport conduct = ConductReport.ForStudio(
            Studio, Guid.NewGuid(), Guid.NewGuid(), "R", ReportCategory.Other, "why", [FakeStorage.PublicRef(Evidence)]);
        _db.ConductReports.Add(conduct);
        await _db.SaveChangesAsync();
        _buckets.Put(StorageBucket.Public, Photo, "photo");
        _buckets.Put(StorageBucket.Public, Evidence, "evidence");

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Files = 3, Rows = 3, Copied = 3, RowsUpdated = 3, PublicCopiesDeleted = 3, Missing = 0, StoppedBecause = (string?)null });
        result.Kinds.Select(k => (k.Kind, k.Files)).Should().Equal(("clients", 1), ("conduct-reports", 1), ("consent", 1));
        form.FileUrl.Should().Be(FakeStorage.PrivateRef(Consent));
        record.PhotoUrls.Should().Equal("https://elsewhere.test/mine.jpg", FakeStorage.PrivateRef(Photo));
        conduct.AttachmentUrls.Should().Equal(FakeStorage.PrivateRef(Evidence));
        foreach (string key in new[] { Consent, Photo, Evidence })
        {
            _buckets.Has(StorageBucket.Private, key).Should().BeTrue();
            _buckets.Has(StorageBucket.Public, key).Should().BeFalse();
        }
    }

    [Fact]
    public async Task Move_RewritesAPhotoInAMessage_InItsOwnColumn()
    {
        string key = $"{Studio}/messages/{Guid.NewGuid()}/{Guid.NewGuid():N}.jpg";
        ChatMessagePhoto photo = new()
        {
            StudioId = Studio,
            ChatMessageId = Guid.NewGuid(),
            ConversationId = Guid.NewGuid(),
            ImageUrl = FakeStorage.PublicRef(key),
        };
        _db.ChatMessagePhotos.Add(photo);
        await _db.SaveChangesAsync();
        _buckets.Put(StorageBucket.Public, key, "photo");

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Files = 1, RowsUpdated = 1, PublicCopiesDeleted = 1, StoppedBecause = (string?)null });
        photo.ImageUrl.Should().Be(FakeStorage.PrivateRef(key));
    }

    [Fact]
    public async Task Move_RewritesAPictureFromTheHelpWindow_InItsOwnColumn()
    {
        string key = $"support-screenshots/{Guid.NewGuid():N}.webp";
        SupportScreenshot picture = SupportScreenshot.Create(Guid.NewGuid(), null, FakeStorage.PublicRef(key), DateTime.UtcNow);
        _db.SupportScreenshots.Add(picture);
        await _db.SaveChangesAsync();
        _buckets.Put(StorageBucket.Public, key, "picture");

        await Run(1, StorageMoveMode.Move);

        picture.ImageUrl.Should().Be(FakeStorage.PrivateRef(key));
    }

    [Fact]
    public async Task DryRun_CountsWhatAMoveWouldDo_AndWritesNothing()
    {
        ConsentForm form = AddConsent(Consent);

        StorageMoveResponse dry = await Run(1, StorageMoveMode.DryRun);

        dry.Should().BeEquivalentTo(new { Files = 1, Rows = 1, Copied = 1, RowsUpdated = 1, PublicCopiesDeleted = 1 });
        form.FileUrl.Should().Be(FakeStorage.PublicRef(Consent));
        _buckets.Count.Should().Be(1);
        StorageMoveResponse real = await Run(1, StorageMoveMode.Move);
        real.Should().BeEquivalentTo(dry, o => o.Excluding(r => r.Mode));
    }

    [Fact]
    public async Task Move_ACopyWithOtherBytes_StopsWithoutChangingThatRowOrDeletingAnything()
    {
        string first = $"consent/{Studio}/{new Guid("00000000-0000-0000-0000-000000000001")}.pdf";
        string second = $"consent/{Studio}/{new Guid("00000000-0000-0000-0000-000000000002")}.pdf";
        AddConsent(first);
        ConsentForm bad = AddConsent(second);
        _buckets.CorruptCopyOf = second;

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.StoppedBecause.Should().Contain("doesn't match").And.Contain(bad.Id.ToString()).And.NotContain(second);
        result.PublicCopiesDeleted.Should().Be(0);
        bad.FileUrl.Should().Be(FakeStorage.PublicRef(second));
        _buckets.Has(StorageBucket.Public, first).Should().BeTrue("nothing is deleted until every file is through");
        _buckets.Has(StorageBucket.Public, second).Should().BeTrue();
    }

    [Fact]
    public async Task Move_AfterARunThatDied_FinishesTheRest()
    {
        string first = $"consent/{Studio}/{new Guid("00000000-0000-0000-0000-000000000001")}.pdf";
        string second = $"consent/{Studio}/{new Guid("00000000-0000-0000-0000-000000000002")}.pdf";
        ConsentForm done = AddConsent(first);
        ConsentForm left = AddConsent(second);
        _buckets.FailCopyOf = second;
        await FluentActions.Awaiting(() => Run(1, StorageMoveMode.Move)).Should().ThrowAsync<InvalidOperationException>();
        done.FileUrl.Should().Be(FakeStorage.PrivateRef(first), "its row was saved before the run died");
        _buckets.Has(StorageBucket.Public, first).Should().BeTrue();

        _buckets.FailCopyOf = null;
        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Files = 1, Copied = 1, PublicCopiesDeleted = 2, StoppedBecause = (string?)null });
        left.FileUrl.Should().Be(FakeStorage.PrivateRef(second));
        _buckets.Has(StorageBucket.Public, first).Should().BeFalse();
        (await Run(1, StorageMoveMode.Move)).Should().BeEquivalentTo(new { Files = 0, Copied = 0, PublicCopiesDeleted = 0 });
    }

    /// <summary>Copied by a run that died before the save: the copy is checked and used, not made again.</summary>
    [Fact]
    public async Task Move_TheCopyIsAlreadyThere_IsNotCopiedAgain()
    {
        ConsentForm form = AddConsent(Consent);
        _buckets.Put(StorageBucket.Private, Consent, $"bytes of {Consent}");

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Copied = 0, AlreadyCopied = 1, RowsUpdated = 1, PublicCopiesDeleted = 1 });
        form.FileUrl.Should().Be(FakeStorage.PrivateRef(Consent));
    }

    /// <summary>A leftover public copy that differs from the private file is kept, and stops the run.</summary>
    [Fact]
    public async Task Move_ALeftoverPublicCopyWithOtherBytes_IsNotDeleted()
    {
        ConsentForm form = AddConsent(Consent);
        form.FileUrl = FakeStorage.PrivateRef(Consent);
        await _db.SaveChangesAsync();
        _buckets.Put(StorageBucket.Private, Consent, "something else");

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.StoppedBecause.Should().Contain("doesn't match");
        _buckets.Has(StorageBucket.Public, Consent).Should().BeTrue();
    }

    /// <summary>A form opened before the move and saved after it puts the old address back. The next run repairs it.</summary>
    [Fact]
    public async Task Move_ARowSavedWithTheOldAddressAfterTheMove_IsPointedAtThePrivateFile()
    {
        ConsentForm form = AddConsent(Consent);
        await Run(1, StorageMoveMode.Move);
        form.FileUrl = FakeStorage.PublicRef(Consent);
        await _db.SaveChangesAsync();

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Copied = 0, AlreadyCopied = 1, RowsUpdated = 1, StoppedBecause = (string?)null });
        form.FileUrl.Should().Be(FakeStorage.PrivateRef(Consent));
    }

    /// <summary>Someone saves a row with the old address while the move is running: its public copy must survive.</summary>
    [Fact]
    public async Task Move_ARowSavedWithTheOldAddressDuringTheMove_KeepsItsPublicCopy()
    {
        string first = $"consent/{Studio}/{new Guid("00000000-0000-0000-0000-000000000001")}.pdf";
        string second = $"consent/{Studio}/{new Guid("00000000-0000-0000-0000-000000000002")}.pdf";
        AddConsent(first);
        AddConsent(second);
        _buckets.AfterCopy = key => { if (key == second) AddConsent(first); };

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Copied = 2, PublicCopiesDeleted = 1, StoppedBecause = (string?)null });
        _buckets.Has(StorageBucket.Public, first).Should().BeTrue("a row still names it");
        _buckets.Has(StorageBucket.Public, second).Should().BeFalse();
    }

    [Fact]
    public async Task Move_AFileInNeitherBucket_IsCountedAndItsRowLeftAlone()
    {
        ConsentForm gone = AddConsent(Consent);
        await _buckets.R2.DeleteAsync(StorageBucket.Public, Consent, default);
        string other = $"consent/{Studio}/{Guid.NewGuid()}.pdf";
        AddConsent(other);

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Missing = 1, Copied = 1, RowsUpdated = 1, PublicCopiesDeleted = 1, StoppedBecause = (string?)null });
        gone.FileUrl.Should().Be(FakeStorage.PublicRef(Consent));
    }

    [Fact]
    public async Task Move_SoftDeletedRowsFollowTheirFile()
    {
        ConsentForm form = AddConsent(Consent, deletedAt: DateTime.UtcNow);

        await Run(1, StorageMoveMode.Move);

        form.FileUrl.Should().Be(FakeStorage.PrivateRef(Consent));
    }

    /// <summary>A booked catalogue design: one file, named by a design and by an appointment. It moves once, with step 2,
    /// and both rows follow.</summary>
    [Fact]
    public async Task Move_AFileNamedByTwoTables_MovesWithItsOwnStep_AndBothRowsFollow()
    {
        DesignRevision revision = AddDesign(Design);
        AppointmentAttachment attachment = new() { StudioId = Studio, AppointmentId = Guid.NewGuid(), ImageUrl = FakeStorage.PublicRef(Design) };
        _db.AppointmentAttachments.Add(attachment);
        await _db.SaveChangesAsync();

        (await Run(1, StorageMoveMode.Move)).Files.Should().Be(0);
        _buckets.Has(StorageBucket.Public, Design).Should().BeTrue();

        StorageMoveResponse result = await Run(2, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Files = 1, Rows = 2, RowsUpdated = 2, PublicCopiesDeleted = 1 });
        revision.FileUrl.Should().Be(FakeStorage.PrivateRef(Design));
        attachment.ImageUrl.Should().Be(FakeStorage.PrivateRef(Design));
    }

    [Fact]
    public async Task Move_AFileAPortfolioAlsoShows_StaysPublic()
    {
        DesignRevision revision = AddDesign(Design);
        _db.PortfolioImages.Add(new PortfolioImage { StudioId = Studio, ArtistId = Guid.NewGuid(), ImageUrl = FakeStorage.PublicRef(Design) });
        await _db.SaveChangesAsync();

        StorageMoveResponse result = await Run(2, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Files = 0, KeptPublic = 1, PublicCopiesDeleted = 0 });
        revision.FileUrl.Should().Be(FakeStorage.PublicRef(Design));
        _buckets.Has(StorageBucket.Public, Design).Should().BeTrue();
    }

    [Fact]
    public async Task Move_Step2_MovesFeedbackFilesAndIndustryReports_WhichNoRowNames()
    {
        FeedbackReport feedback = FeedbackReport.Create(
            Studio, Guid.NewGuid(), "owner", "S", FeedbackType.BugReport, "t", "b", [FakeStorage.PublicRef(Feedback)]);
        _db.FeedbackReports.Add(feedback);
        await _db.SaveChangesAsync();
        _buckets.Put(StorageBucket.Public, Feedback, "shot");
        _buckets.Put(StorageBucket.Public, Report, "{}");

        StorageMoveResponse result = await Run(2, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Files = 2, Rows = 1, Copied = 2, PublicCopiesDeleted = 2, Orphans = 0 });
        feedback.AttachmentUrls.Should().Equal(FakeStorage.PrivateRef(Feedback));
        _buckets.Has(StorageBucket.Private, Report).Should().BeTrue();
        _buckets.Has(StorageBucket.Public, Report).Should().BeFalse();
    }

    [Fact]
    public async Task Move_FilesNoRowNames_AndPortfolioFiles_AreLeftWhereTheyAre()
    {
        string unnamed = $"{Studio}/appointments/pending/reference/{Guid.NewGuid()}.png";
        string portfolio = $"{Studio}/portfolio/{Guid.NewGuid()}.png";
        _buckets.Put(StorageBucket.Public, unnamed, "x");
        _buckets.Put(StorageBucket.Public, portfolio, "y");

        StorageMoveResponse result = await Run(1, StorageMoveMode.Move);

        result.Should().BeEquivalentTo(new { Files = 0, Orphans = 1, PublicCopiesDeleted = 0 });
        _buckets.Has(StorageBucket.Public, unnamed).Should().BeTrue();
        _buckets.Has(StorageBucket.Public, portfolio).Should().BeTrue();
        _buckets.Has(StorageBucket.Private, unnamed).Should().BeFalse();
    }

    [Fact]
    public async Task Reverse_PutsTheFileAndTheRowBack_AndKeepsThePrivateCopy()
    {
        ConsentForm form = AddConsent(Consent);
        await Run(1, StorageMoveMode.Move);

        StorageMoveResponse result = await Run(1, StorageMoveMode.Reverse);

        result.Should().BeEquivalentTo(new { Files = 1, Copied = 1, RowsUpdated = 1, PublicCopiesDeleted = 0, StoppedBecause = (string?)null });
        form.FileUrl.Should().Be(FakeStorage.PublicRef(Consent));
        _buckets.Has(StorageBucket.Public, Consent).Should().BeTrue();
        _buckets.Has(StorageBucket.Private, Consent).Should().BeTrue();
    }

    [Fact]
    public async Task TheLogLine_HasCounts_AndNoKeyOrAddress()
    {
        AddConsent(Consent);
        ILogger<MoveFilesToPrivateStorageHandler> logger = Substitute.For<ILogger<MoveFilesToPrivateStorageHandler>>();

        await Run(1, StorageMoveMode.Move, logger);

        string line = logger.ReceivedCalls().Single(c => c.GetMethodInfo().Name == "Log").GetArguments()[2]!.ToString()!;
        line.Should().Contain("1 file(s)").And.NotContain(Studio.ToString()).And.NotContain("https://").And.NotContain(".pdf");
    }

    [Theory]
    [InlineData(1, "DryRun", true)]
    [InlineData(2, "Reverse", true)]
    [InlineData(0, "Move", false)]
    [InlineData(3, "Move", false)]
    [InlineData(1, "move", false)]
    [InlineData(1, "1", false)]
    public void Validator_TakesTwoStepsAndThreeModes(int step, string mode, bool valid)
    {
        ValidationResult result = new MoveFilesToPrivateStorageValidator().Validate(
            new MoveFilesToPrivateStorageCommand(new MoveFilesToPrivateStorageRequest(step, mode)));

        result.IsValid.Should().Be(valid);
    }

    [Fact]
    public void OnlyARunThatCanWriteIsAudited()
    {
        new MoveFilesToPrivateStorageCommand(new MoveFilesToPrivateStorageRequest(1, "DryRun")).ShouldAudit.Should().BeFalse();
        new MoveFilesToPrivateStorageCommand(new MoveFilesToPrivateStorageRequest(1, "Move")).ShouldAudit.Should().BeTrue();
        new MoveFilesToPrivateStorageCommand(new MoveFilesToPrivateStorageRequest(1, "Reverse")).ShouldAudit.Should().BeTrue();
    }
}
