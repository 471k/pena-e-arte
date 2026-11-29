using FluentAssertions;
using FluentValidation.Results;
using NSubstitute;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

public class GetMyStudioAuditLogHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public GetMyStudioAuditLogHandlerTests() =>
        _tenant.StudioId.Returns(_studioId);

    private GetMyStudioAuditLogHandler CreateSut() => new(_db, _tenant);

    private async Task<AuditLogEntry> SeedAt(DateTime createdAtUtc)
    {
        AuditLogEntry entry = AuditLogEntry.Create(
            Guid.NewGuid(), "owner", "Studio.Suspended", "Studio", Guid.NewGuid(), _studioId, "{}");
        _db.AuditLogEntries.Add(entry);
        _db.Entry(entry).Property(e => e.CreatedAt).CurrentValue = createdAtUtc;
        await _db.SaveChangesAsync();
        return entry;
    }

    [Fact]
    public async Task To_CoversTheWholeEndDay_InUtc()
    {
        await SeedAt(new DateTime(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc));
        await SeedAt(new DateTime(2026, 11, 14, 23, 59, 59, DateTimeKind.Utc));
        AuditLogEntry nextDay = await SeedAt(new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc));

        AuditLogPageResponse result = await CreateSut().Handle(
            new GetMyStudioAuditLogQuery(To: new DateTime(2026, 11, 14)), default);

        // Before this fix it ended at 00:00 on the 14th and returned only that first entry.
        result.TotalCount.Should().Be(2);
        result.Items.Should().NotContain(i => i.Id == nextDay.Id);
    }

    [Fact]
    public async Task From_StartsAtTheBeginningOfItsDay_EvenWithATimePart()
    {
        await SeedAt(new DateTime(2026, 11, 13, 23, 59, 59, DateTimeKind.Utc));
        AuditLogEntry startOfDay = await SeedAt(new DateTime(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc));

        AuditLogPageResponse result = await CreateSut().Handle(
            new GetMyStudioAuditLogQuery(From: new DateTime(2026, 11, 14, 15, 30, 0)), default);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(startOfDay.Id);
    }

    private async Task Seed(string action, Guid? studioId)
    {
        AuditLogEntry entry = AuditLogEntry.Create(
            Guid.NewGuid(), "owner", action, "Studio", Guid.NewGuid(), studioId, "{}");
        _db.AuditLogEntries.Add(entry);
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task Handle_OnlyReturnsOwnStudioEntries()
    {
        await Seed("Studio.Suspended", _studioId);
        await Seed("Studio.Suspended", Guid.NewGuid()); // another studio

        AuditLogPageResponse result = await CreateSut().Handle(new GetMyStudioAuditLogQuery(), default);

        result.Items.Should().ContainSingle();
        result.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_ExcludesPlatformWideEntriesWithNullStudioId()
    {
        await Seed("Plan.Updated", null);
        await Seed("Studio.Suspended", _studioId);

        AuditLogPageResponse result = await CreateSut().Handle(new GetMyStudioAuditLogQuery(), default);

        result.Items.Should().ContainSingle(i => i.Action == "Studio.Suspended");
    }

    [Fact]
    public async Task Handle_NoEntriesForThisStudio_ReturnsEmpty()
    {
        await Seed("Studio.Suspended", Guid.NewGuid());

        AuditLogPageResponse result = await CreateSut().Handle(new GetMyStudioAuditLogQuery(), default);

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_FilterByAction_ScopedToOwnStudioOnly()
    {
        await Seed("Studio.Suspended", _studioId);
        await Seed("Studio.Unsuspended", _studioId);

        AuditLogPageResponse result = await CreateSut().Handle(
            new GetMyStudioAuditLogQuery(Action: "Studio.Suspended"), default);

        result.Items.Should().ContainSingle(i => i.Action == "Studio.Suspended");
    }

    [Fact]
    public void Validator_RejectsAnEndDayBeforeTheStartDay_ButAllowsTheSameDay()
    {
        GetMyStudioAuditLogValidator validator = new();

        ValidationResult reversed = validator.Validate(
            new GetMyStudioAuditLogQuery(From: new DateTime(2026, 11, 14), To: new DateTime(2026, 11, 13)));
        reversed.IsValid.Should().BeFalse();
        reversed.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("'to' must not be before 'from'.");

        // Same day, From later in the day than To: only the date part counts, so this is one whole day.
        validator.Validate(new GetMyStudioAuditLogQuery(From: new DateTime(2026, 11, 14, 18, 0, 0), To: new DateTime(2026, 11, 14)))
            .IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Validator_AcceptsARangeWithEitherEndMissing(bool hasFrom, bool hasTo)
    {
        GetMyStudioAuditLogQuery query = new(
            From: hasFrom ? new DateTime(2026, 11, 14) : null,
            To: hasTo ? new DateTime(2026, 11, 13) : null);

        new GetMyStudioAuditLogValidator().Validate(query).IsValid.Should().BeTrue();
    }
}
