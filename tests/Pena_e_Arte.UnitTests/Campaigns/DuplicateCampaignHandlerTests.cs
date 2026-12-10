using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Campaigns.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Campaigns;

/// <summary>CMP3 (RUN6): a sent campaign goes out again only as a duplicate: a new Draft with the same content.</summary>
public class DuplicateCampaignHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public DuplicateCampaignHandlerTests() => _tenant.StudioId.Returns(_studioId);

    private DuplicateCampaignHandler CreateSut() => new(_db, _tenant);

    [Fact]
    public async Task Handle_SentCampaign_MakesANewDraft_WithTheSameContent_AndNoCounters()
    {
        Guid customClient = Guid.NewGuid();
        Campaign sent = new()
        {
            StudioId = _studioId,
            Subject = "Flash day",
            BodyHtml = "<p>Hello</p>",
            Audience = CampaignAudience.Custom,
            CustomClientIds = [customClient],
            Status = CampaignStatus.Sent,
            SentAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
            RecipientCount = 1,
            DeliveredCount = 1,
            FailureReason = null,
        };
        _db.Campaigns.Add(sent);
        await _db.SaveChangesAsync();

        CampaignResponse copy = await CreateSut().Handle(new DuplicateCampaignCommand(sent.Id), default);

        copy.Id.Should().NotBe(sent.Id);
        copy.Status.Should().Be(nameof(CampaignStatus.Draft));
        copy.Subject.Should().Be("Flash day");
        copy.BodyHtml.Should().Be("<p>Hello</p>");
        copy.Audience.Should().Be(nameof(CampaignAudience.Custom));
        copy.CustomClientIds.Should().Equal(customClient);
        copy.SentAt.Should().BeNull();
        copy.RecipientCount.Should().Be(0);
        copy.DeliveredCount.Should().Be(0);
        _db.Campaigns.Should().HaveCount(2);
        Campaign original = _db.Campaigns.Single(c => c.Id == sent.Id);
        original.Status.Should().Be(CampaignStatus.Sent);
        original.DeliveredCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_FailedCampaign_CopyHasNoFailureReason()
    {
        Campaign failed = new()
        {
            StudioId = _studioId,
            Subject = "Too big",
            BodyHtml = "<p>Hi</p>",
            Audience = CampaignAudience.AllClients,
            Status = CampaignStatus.Failed,
            FailureReason = "This campaign would send 3 emails; your plan has 2 left this month.",
        };
        _db.Campaigns.Add(failed);
        await _db.SaveChangesAsync();

        CampaignResponse copy = await CreateSut().Handle(new DuplicateCampaignCommand(failed.Id), default);

        copy.Status.Should().Be(nameof(CampaignStatus.Draft));
        copy.FailureReason.Should().BeNull();
    }

    [Fact]
    public async Task Handle_UnknownCampaign_IsNotFound()
    {
        Func<Task> act = () => CreateSut().Handle(new DuplicateCampaignCommand(Guid.NewGuid()), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public void Validator_EmptyId_FailsOnIt()
    {
        new DuplicateCampaignValidator().ShouldFailOn(new DuplicateCampaignCommand(Guid.Empty), "CampaignId");
    }
}
