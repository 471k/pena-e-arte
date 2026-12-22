using FluentAssertions;
using FluentValidation.Results;
using NSubstitute;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

/// <summary>
/// STUDIO-PAGE (22 Dec 2026): the owner's logo, cover photo and description. The pictures are opened by everyone, so the
/// validator accepts only this studio's own PUBLIC files; the storage answers come from the real R2Service (FakeStorage).
/// </summary>
public class StudioPublicPageTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IR2Service _r2 = FakeStorage.Create();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Studio _studio;

    public StudioPublicPageTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _studio = new Studio { Id = _studioId, Name = "Ink", Slug = "ink", OwnerEmail = "o@ink.test" };
        _db.Studios.Add(_studio);
        _db.SaveChanges();
    }

    private string PublicFile(Guid? studioId = null) => FakeStorage.PublicRef($"{studioId ?? _studioId}/portfolio/{Guid.NewGuid()}.jpg");

    private UpdateStudioPublicPageCommand Command(string? description = null, string? cover = null, string? logo = null) =>
        new(_studioId, description, cover, logo);

    private Task<StudioPublicPageResponse> Save(UpdateStudioPublicPageCommand command) =>
        new UpdateStudioPublicPageHandler(_db, _tenant).Handle(command, default);

    private Task<ValidationResult> Validate(UpdateStudioPublicPageCommand command) =>
        new UpdateStudioPublicPageValidator(_r2, _tenant, _db).ValidateAsync(command);

    // ── saving ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Saving_StoresAllThree_AndReadingGivesThemBack()
    {
        string cover = PublicFile();
        string logo = PublicFile();

        StudioPublicPageResponse saved = await Save(Command("  Fine line and blackwork.\nWalk-ins on Fridays.  ", cover, logo));

        saved.Should().Be(new StudioPublicPageResponse("ink", "Fine line and blackwork.\nWalk-ins on Fridays.", cover, logo));
        (await new GetStudioPublicPageHandler(_db, _tenant).Handle(new GetStudioPublicPageQuery(), default)).Should().Be(saved);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyValue_ClearsTheSetting(string? empty)
    {
        await Save(Command("Text", PublicFile(), PublicFile()));

        StudioPublicPageResponse cleared = await Save(Command(empty, empty, empty));

        cleared.Should().Be(new StudioPublicPageResponse("ink", null, null, null));
        (await Validate(Command(empty, empty, empty))).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task AnAuditEntry_IsAskedForOnlyWhenSomethingChanged_AndSaysNothingAboutIt()
    {
        UpdateStudioPublicPageCommand first = Command("A private thought", PublicFile());
        await Save(first);
        first.ShouldAudit.Should().BeTrue();
        first.AuditAction.Should().Be(AuditActions.StudioPublicPageChanged);
        first.AuditTargetType.Should().Be(AuditTargetTypes.Studio);
        first.AuditTargetId.Should().Be(_studioId);
        AuditMetadataBuilder.Build(first).Should().Be("{}", "neither the text nor a file's address goes in the audit log");

        UpdateStudioPublicPageCommand again = Command("A private thought", first.CoverImageUrl);
        await Save(again);
        again.ShouldAudit.Should().BeFalse("saving the same values changes nothing");
    }

    [Fact]
    public async Task AnotherStudiosId_IsNotFound_AndNothingChanges()
    {
        Studio theirs = new() { Name = "Theirs", Slug = "theirs", OwnerEmail = "t@t.test", Description = "Ours" };
        _db.Studios.Add(theirs);
        await _db.SaveChangesAsync();

        Func<Task> act = () => Save(new UpdateStudioPublicPageCommand(theirs.Id, "Mine now", null, null));

        await act.Should().ThrowAsync<NotFoundException>();
        _db.Studios.Single(s => s.Id == theirs.Id).Description.Should().Be("Ours");
    }

    // ── what is accepted ────────────────────────────────────────────────────

    [Fact]
    public async Task TheDescription_MayHaveAThousandCharacters_CountedAfterTrimming()
    {
        (await Validate(Command($"  {new string('a', 1000)}  "))).IsValid.Should().BeTrue();

        ValidationResult tooLong = await Validate(Command(new string('a', 1001)));
        tooLong.Errors.Should().ContainSingle().Which.PropertyName.Should().Be("Description");
    }

    public static TheoryData<string> RefusedPictures => new()
    {
        "another studio's file", "a private file of ours", "a private folder in the public bucket", "an outside address", "not an address", "too long",
    };

    [Theory]
    [MemberData(nameof(RefusedPictures))]
    public async Task APicture_ThatIsNotThisStudiosPublicFile_IsRefused(string which)
    {
        string value = which switch
        {
            "another studio's file" => PublicFile(Guid.NewGuid()),
            "a private file of ours" => FakeStorage.PrivateRef($"{_studioId}/portfolio/{Guid.NewGuid()}.jpg"),
            "a private folder in the public bucket" => FakeStorage.PublicRef($"{_studioId}/clients/{Guid.NewGuid()}.jpg"),
            "an outside address" => "https://example.test/cat.jpg",
            "too long" => FakeStorage.PublicRef($"{_studioId}/portfolio/{new string('a', 500)}.jpg"),
            _ => "cat.jpg",
        };

        ValidationResult asCover = await Validate(Command(cover: value));
        ValidationResult asLogo = await Validate(Command(logo: value));

        asCover.Errors.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { PropertyName = "CoverImageUrl", ErrorMessage = "Upload the picture again." });
        asLogo.Errors.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { PropertyName = "LogoUrl", ErrorMessage = "Upload the picture again." });
    }

    [Fact]
    public async Task APictureAlreadyStored_IsAcceptedUnchanged_InItsOwnFieldOnly()
    {
        const string old = "https://old.example.test/cover.jpg";
        _studio.CoverImageUrl = old;
        await _db.SaveChangesAsync();

        (await Validate(Command("New words", cover: old))).IsValid.Should().BeTrue("an old cover must not block saving the description");
        (await Validate(Command(logo: old))).IsValid.Should().BeFalse();
        (await Validate(Command(cover: old.ToUpperInvariant()))).IsValid.Should().BeFalse("only the very same value is the stored one");
    }
}
