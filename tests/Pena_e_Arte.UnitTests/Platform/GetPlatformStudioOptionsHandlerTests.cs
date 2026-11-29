using FluentAssertions;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

public class GetPlatformStudioOptionsHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    [Fact]
    public async Task Handle_ReturnsEveryStudioAsIdNameActive_OrderedByName_SuspendedIncluded()
    {
        Studio charlie = Seed("Charlie Ink", isActive: true);
        Studio alpha = Seed("Alpha Tattoo", isActive: false);
        Studio bravo = Seed("Bravo Studio", isActive: true);
        await _db.SaveChangesAsync();

        List<PlatformStudioOptionResponse> result =
            await new GetPlatformStudioOptionsHandler(_db).Handle(new GetPlatformStudioOptionsQuery(), default);

        result.Should().Equal(
            new PlatformStudioOptionResponse(alpha.Id, "Alpha Tattoo", false),
            new PlatformStudioOptionResponse(bravo.Id, "Bravo Studio", true),
            new PlatformStudioOptionResponse(charlie.Id, "Charlie Ink", true));
    }

    [Fact]
    public async Task Handle_NoStudios_ReturnsAnEmptyList()
    {
        List<PlatformStudioOptionResponse> result =
            await new GetPlatformStudioOptionsHandler(_db).Handle(new GetPlatformStudioOptionsQuery(), default);

        result.Should().BeEmpty();
    }

    [Fact]
    public void TheResponse_CarriesExactlyThreeFields()
    {
        // The point of the picker (D08): a dropdown gets id, name and active, never the 27-field
        // StudioResponse. A fourth field here should be a decision, not drift.
        typeof(PlatformStudioOptionResponse).GetProperties().Select(p => p.Name)
            .Should().BeEquivalentTo("Id", "Name", "IsActive");
    }

    private Studio Seed(string name, bool isActive)
    {
        Studio studio = new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Slug = name.ToLowerInvariant().Replace(' ', '-'),
            City = "Tirana",
            IsActive = isActive,
        };
        _db.Studios.Add(studio);
        return studio;
    }
}
