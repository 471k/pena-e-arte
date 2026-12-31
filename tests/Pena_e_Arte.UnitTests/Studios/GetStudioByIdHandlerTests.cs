using FluentAssertions;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

public class GetStudioByIdHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private GetStudioByIdHandler CreateSut() => new(_db);

    [Fact]
    public async Task Handle_ExistingStudio_ReturnsStudioResponse()
    {
        // Arrange
        Studio studio = new()
        {
            Id = Guid.NewGuid(),
            Name = "Ink Soul",
            Slug = "ink-soul",
            City = "Porto",
            IsActive = true,
            CreatedAt = DateTime.UtcNow.AddDays(-30),
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        // Act
        StudioResponse result = await CreateSut().Handle(new GetStudioByIdQuery(studio.Id), default);

        // Assert
        result.Id.Should().Be(studio.Id);
        result.Name.Should().Be("Ink Soul");
        result.Slug.Should().Be("ink-soul");
    }

    [Fact]
    public async Task Handle_NonExistentStudio_ThrowsNotFoundException()
    {
        // Arrange / Act / Assert
        Func<Task> act = () => CreateSut().Handle(new GetStudioByIdQuery(Guid.NewGuid()), default);
        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_SuspendedStudio_ReturnsWithIsActiveFalse()
    {
        // Arrange
        Studio studio = new()
        {
            Id = Guid.NewGuid(),
            Name = "Closed Studio",
            Slug = "closed",
            City = "Lisbon",
            IsActive = false,
            CreatedAt = DateTime.UtcNow.AddDays(-60),
            TrialExpiresAt = DateTime.UtcNow.AddDays(-10),
        };
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        // Act
        StudioResponse result = await CreateSut().Handle(new GetStudioByIdQuery(studio.Id), default);

        // Assert
        result.IsActive.Should().BeFalse();
    }

    /// <summary>The admin's page reads why a studio isn't on Discover from this, so it has to be Discover's own rule.</summary>
    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(false, true, true, true, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, false)]
    public async Task Handle_SaysWhetherDiscoverShowsTheStudio(
        bool isActive, bool isPublished, bool listed, bool hasArtistWithPage, bool expected)
    {
        Studio studio = new()
        {
            Id = Guid.NewGuid(),
            Name = "Ink Soul",
            Slug = "ink-soul",
            City = "Porto",
            IsActive = isActive,
            IsPublished = isPublished,
            ListedOnDiscover = listed,
        };
        _db.Studios.Add(studio);
        // Without a slug an artist has no page, and Discover leads to nothing. Another studio's artist never counts.
        Artist own = new() { Id = Guid.NewGuid(), StudioId = studio.Id, FirstName = "Sample", LastName = "Artist", IsActive = true };
        if (hasArtistWithPage) own.SetSlug("sample-artist");
        Artist elsewhere = new() { Id = Guid.NewGuid(), StudioId = Guid.NewGuid(), FirstName = "Other", LastName = "Artist", IsActive = true };
        elsewhere.SetSlug("other-artist");
        _db.Artists.AddRange(own, elsewhere);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        StudioResponse result = await CreateSut().Handle(new GetStudioByIdQuery(studio.Id), default);

        result.IsOnDiscover.Should().Be(expected);
        result.ListedOnDiscover.Should().Be(listed, "the owner's own choice is a separate answer");
    }
}
