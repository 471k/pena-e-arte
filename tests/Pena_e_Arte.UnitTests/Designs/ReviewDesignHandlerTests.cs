using FluentAssertions;
using MediatR;
using NSubstitute;
using Pena_e_Arte.Application.Designs.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Designs;

public class ReviewDesignHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly FakeCurrentUser _currentUser = FakeCurrentUser.Owner();
    private readonly Guid _studioId = Guid.NewGuid();

    public ReviewDesignHandlerTests() =>
        _tenant.StudioId.Returns(_studioId);

    private ReviewDesignHandler CreateSut() => new(_db, _tenant, _currentUser, _realtime, _sender, FakeStorage.Create());

    [Fact]
    public async Task Handle_ApproveRevisionWithNoExistingApproval_CreatesApprovalWithApprovedStatus()
    {
        Guid revisionId = await SeedRevision(approval: null);

        await CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: true, Notes: null)), default);

        _db.DesignApprovals.Should().ContainSingle(a =>
            a.DesignRevisionId == revisionId &&
            a.Status == DesignApprovalStatus.Approved);
    }

    [Fact]
    public async Task Handle_RequestChangesWithNoExistingApproval_CreatesApprovalWithChangesRequestedStatus()
    {
        Guid revisionId = await SeedRevision(approval: null);

        await CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: false, Notes: "Fix the shading")), default);

        _db.DesignApprovals.Should().ContainSingle(a =>
            a.DesignRevisionId == revisionId &&
            a.Status == DesignApprovalStatus.ChangesRequested &&
            a.ClientNotes == "Fix the shading");
    }

    [Fact]
    public async Task Handle_ApproveRevision_NotifiesRealtimeWithDesignReviewed()
    {
        Guid revisionId = await SeedRevision(approval: null);

        await CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: true, Notes: null)), default);

        // RT3: the name the Designs screens listen for (useSignalR), on the design hub.
        await _realtime.Received(1)
            .NotifyStudioAsync(_studioId, "DesignReviewed", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_RequestChanges_NotifiesRealtimeWithDesignReviewed()
    {
        Guid revisionId = await SeedRevision(approval: null);

        await CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: false, Notes: null)), default);

        await _realtime.Received(1)
            .NotifyStudioAsync(_studioId, "DesignReviewed", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_Review_NeverSendsTheRetiredEventNames(bool approved)
    {
        Guid revisionId = await SeedRevision(approval: null);

        await CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, approved, Notes: null)), default);

        await _realtime.DidNotReceive()
            .NotifyStudioAsync(Arg.Any<Guid>(), "DesignApproved", Arg.Any<object>(), Arg.Any<CancellationToken>());
        await _realtime.DidNotReceive()
            .NotifyStudioAsync(Arg.Any<Guid>(), "DesignChangeRequested", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExistingChangesRequestedApproval_UpdatesStatusToApproved()
    {
        Guid revisionId = await SeedRevision(approval: DesignApprovalStatus.ChangesRequested);
        _db.ChangeTracker.Clear();

        await CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: true, Notes: null)), default);

        _db.DesignApprovals.Should().ContainSingle(a =>
            a.DesignRevisionId == revisionId &&
            a.Status == DesignApprovalStatus.Approved);
    }

    [Fact]
    public async Task Handle_ExistingApproval_DoesNotCreateDuplicate()
    {
        Guid revisionId = await SeedRevision(approval: DesignApprovalStatus.ChangesRequested);
        _db.ChangeTracker.Clear();

        await CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: true, Notes: null)), default);

        _db.DesignApprovals.Where(a => a.DesignRevisionId == revisionId)
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_AlreadyApprovedRevision_ThrowsDesignAlreadyApprovedException()
    {
        Guid revisionId = await SeedRevision(approval: DesignApprovalStatus.Approved);
        _db.ChangeTracker.Clear();

        Func<Task> act = () => CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: true, Notes: null)), default);

        await act.Should().ThrowAsync<DesignAlreadyApprovedException>();
    }

    [Fact]
    public async Task Handle_RevisionNotFound_ThrowsNotFoundException()
    {
        Func<Task> act = () => CreateSut()
            .Handle(new ReviewDesignCommand(new ReviewDesignRequest(Guid.NewGuid(), Approved: true, Notes: null)), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_ClientReviewingOwnDesign_Succeeds()
    {
        FakeCurrentUser clientUser = FakeCurrentUser.Client();
        Guid revisionId = await SeedRevision(approval: null, clientUserId: clientUser.UserId);
        ReviewDesignHandler sut = new(_db, _tenant, clientUser, _realtime, _sender, FakeStorage.Create());

        Func<Task> act = () => sut.Handle(
            new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: true, Notes: null)), default);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Handle_ClientReviewingAnotherClientsDesign_ThrowsNotFoundException()
    {
        Guid revisionId = await SeedRevision(approval: null, clientUserId: Guid.NewGuid());
        FakeCurrentUser otherClientUser = FakeCurrentUser.Client();
        ReviewDesignHandler sut = new(_db, _tenant, otherClientUser, _realtime, _sender, FakeStorage.Create());

        Func<Task> act = () => sut.Handle(
            new ReviewDesignCommand(new ReviewDesignRequest(revisionId, Approved: true, Notes: null)), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    private async Task<Guid> SeedRevision(DesignApprovalStatus? approval, Guid? clientUserId = null)
    {
        Guid clientId = Guid.NewGuid();
        if (clientUserId.HasValue)
        {
            _db.Clients.Add(new Client
            {
                Id = clientId,
                StudioId = _studioId,
                UserId = clientUserId.Value,
                FirstName = "Cli",
                LastName = "Ent",
                Email = $"{Guid.NewGuid()}@test.com",
            });
        }

        Design design = new()
        {
            StudioId = _studioId,
            ClientId = clientId,
            ArtistId = Guid.NewGuid(),
            Title = "Rose",
        };
        _db.Designs.Add(design);

        DesignRevision revision = new()
        {
            StudioId = _studioId,
            DesignId = design.Id,
            VersionNumber = 1,
            FileUrl = "https://r2.example.com/v1.png",
            UploadedAt = DateTime.UtcNow
        };

        if (approval.HasValue)
        {
            DesignApproval designApproval = new()
            {
                StudioId = _studioId,
                DesignRevisionId = revision.Id,
                Status = approval.Value,
                ReviewedAt = DateTime.UtcNow
            };
            revision.Approval = designApproval;
        }

        _db.DesignRevisions.Add(revision);
        await _db.SaveChangesAsync();
        return revision.Id;
    }
}
