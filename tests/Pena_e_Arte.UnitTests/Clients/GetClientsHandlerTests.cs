using FluentAssertions;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Clients;

public class GetClientsHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _studioId = Guid.NewGuid();

    private GetClientsHandler CreateSut() => new(_db);

    [Fact]
    public async Task Handle_NoSearch_ReturnsAllClientsOrderedByLastNameThenFirstName()
    {
        await SeedClients(
            ("Carlos", "Silva", "carlos@example.com"),
            ("Ana", "Pereira", "ana@example.com"),
            ("Beatriz", "Silva", "beatriz@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery(null), default);

        result.Should().HaveCount(3);
        result[0].LastName.Should().Be("Pereira");
        result[1].FirstName.Should().Be("Beatriz");
        result[2].FirstName.Should().Be("Carlos");
    }

    [Fact]
    public async Task Handle_SearchMatchesFirstName_ReturnsMatchingClients()
    {
        await SeedClients(
            ("Rui", "Neves", "rui@example.com"),
            ("Maria", "Neves", "maria@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("Rui"), default);

        result.Should().ContainSingle(c => c.FirstName == "Rui");
    }

    [Fact]
    public async Task Handle_SearchMatchesLastName_ReturnsMatchingClients()
    {
        await SeedClients(
            ("Ana", "Ferreira", "ana@example.com"),
            ("Rui", "Neves", "rui@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("Ferreira"), default);

        result.Should().ContainSingle(c => c.LastName == "Ferreira");
    }

    [Fact]
    public async Task Handle_SearchMatchesEmail_ReturnsMatchingClients()
    {
        await SeedClients(
            ("Ana", "Costa", "ana@studio.com"),
            ("Rui", "Gomes", "rui@other.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("studio.com"), default);

        result.Should().ContainSingle(c => c.Email == "ana@studio.com");
    }

    [Fact]
    public async Task Handle_SearchIsCaseInsensitive_ReturnsMatches()
    {
        await SeedClients(("Fernanda", "Lima", "fernanda@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("FERNANDA"), default);

        result.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_WhitespaceSearch_ReturnsAllClients()
    {
        await SeedClients(
            ("A", "B", "a@example.com"),
            ("C", "D", "c@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("   "), default);

        result.Should().HaveCount(2);
    }

    // The list matches as the staff quick search does (ClientSearch): its "See all N clients" row lands here.

    [Fact]
    public async Task Handle_SearchIsAFullName_ReturnsThatClient()
    {
        await SeedClients(
            ("Ana", "Costa", "ana@example.com"),
            ("Ana", "Neves", "ana.n@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery(" ana costa "), default);

        result.Should().ContainSingle(c => c.LastName == "Costa");
    }

    [Fact]
    public async Task Handle_SearchIsPhoneDigits_ReturnsTheClientWithThatNumber_SpacesAndDashesIgnored()
    {
        _db.Clients.Add(new Client { StudioId = _studioId, FirstName = "Ana", LastName = "Costa", Email = "ana@example.com", Phone = "+355 69-123 4567" });
        _db.Clients.Add(new Client { StudioId = _studioId, FirstName = "Rui", LastName = "Neves", Email = "rui@example.com", Phone = "+355 68 999 0000" });
        _db.Clients.Add(new Client { StudioId = _studioId, FirstName = "No", LastName = "Phone", Email = "none@example.com" });
        await _db.SaveChangesAsync();

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("691 234"), default);

        result.Should().ContainSingle(c => c.FirstName == "Ana");
    }

    [Fact]
    public async Task Handle_SearchHasFewerThanThreeDigits_DoesNotMatchByPhone()
    {
        _db.Clients.Add(new Client { StudioId = _studioId, FirstName = "Ana", LastName = "Costa", Email = "ana@example.com", Phone = "+355 69 123 4567" });
        await _db.SaveChangesAsync();

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("69"), default);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_NoMatches_ReturnsEmptyList()
    {
        await SeedClients(("Ana", "Costa", "ana@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery("zzznomatch"), default);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_EmptyDb_ReturnsEmptyList()
    {
        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery(null), default);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ClientHasArtist_ReturnsArtistIdAndArtistName()
    {
        Artist artist = new()
        {
            StudioId = _studioId,
            FirstName = "Art",
            LastName = "Ist",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        _db.Artists.Add(artist);
        _db.Clients.Add(new Client
        {
            StudioId = _studioId,
            FirstName = "Ana",
            LastName = "Costa",
            Email = "ana@example.com",
            ArtistId = artist.Id
        });
        await _db.SaveChangesAsync();

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery(null), default);

        result.Should().ContainSingle();
        result[0].ArtistId.Should().Be(artist.Id);
        result[0].ArtistName.Should().Be("Art Ist");
    }

    [Fact]
    public async Task Handle_ClientHasNoArtist_ReturnsNullArtistFields()
    {
        await SeedClients(("Ana", "Costa", "ana@example.com"));

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery(null), default);

        result[0].ArtistId.Should().BeNull();
        result[0].ArtistName.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ClientAssignedToSoftDeletedArtist_ReportsRawArtistIdWithNullArtistName()
    {
        Artist artist = new()
        {
            StudioId = _studioId,
            FirstName = "Art",
            LastName = "Ist",
            Email = $"{Guid.NewGuid()}@test.com",
            DeletedAt = DateTime.UtcNow,
        };
        _db.Artists.Add(artist);
        _db.Clients.Add(new Client
        {
            StudioId = _studioId,
            FirstName = "Ana",
            LastName = "Costa",
            Email = "ana@example.com",
            ArtistId = artist.Id,
        });
        await _db.SaveChangesAsync();

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery(null), default);

        // The raw FK must still be reported even though the artist itself is soft-deleted and
        // filtered out of the join — this is what DeleteArtistHandler now proactively clears,
        // but a stale FK (however it arose) must never be silently masked as null here.
        result.Should().ContainSingle();
        result[0].ArtistId.Should().Be(artist.Id);
        result[0].ArtistName.Should().BeNull();
    }

    [Fact]
    public async Task Handle_DefaultIncludeArchived_ExcludesArchivedClients()
    {
        await SeedClients(("Ana", "Costa", "ana@example.com"));
        Client archived = new()
        {
            StudioId = _studioId,
            FirstName = "Rui",
            LastName = "Neves",
            Email = "rui@example.com",
            ArchivedAt = DateTime.UtcNow,
        };
        _db.Clients.Add(archived);
        await _db.SaveChangesAsync();

        List<ClientResponse> result = await CreateSut().Handle(new GetClientsQuery(null), default);

        result.Should().ContainSingle(c => c.FirstName == "Ana");
    }

    [Fact]
    public async Task Handle_IncludeArchivedTrue_ReturnsArchivedClientsToo()
    {
        await SeedClients(("Ana", "Costa", "ana@example.com"));
        Client archived = new()
        {
            StudioId = _studioId,
            FirstName = "Rui",
            LastName = "Neves",
            Email = "rui@example.com",
            ArchivedAt = DateTime.UtcNow,
        };
        _db.Clients.Add(archived);
        await _db.SaveChangesAsync();

        List<ClientResponse> result = await CreateSut()
            .Handle(new GetClientsQuery(null, IncludeArchived: true), default);

        result.Should().HaveCount(2);
        result.Should().Contain(c => c.FirstName == "Rui" && c.ArchivedAt != null);
    }

    private async Task SeedClients(params (string First, string Last, string Email)[] clients)
    {
        foreach ((string first, string last, string email) in clients)
            _db.Clients.Add(new Client { StudioId = _studioId, FirstName = first, LastName = last, Email = email });

        await _db.SaveChangesAsync();
    }
}
