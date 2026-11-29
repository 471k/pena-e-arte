using FluentAssertions;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// The admin's single-studio read (GET /api/v1/studios/{id}) computes StudioResponse.CurrencyLocked against real
/// MySQL. Kept from StudioListIntegrationTests when D08 removed GET /api/v1/studios (29 Nov 2026): that class's
/// list half lost its subject, but this half was the only test pinning the detail read's lock, and the list's old
/// "false means not computed" caveat is what made it worth pinning.
/// </summary>
[Collection("Database")]
public class StudioDetailCurrencyLockIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task TheDetailRead_ComputesTheCurrencyLock_OnceMoneyHasMoved()
    {
        Guid studioId = Guid.NewGuid();
        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            ctx.Studios.Add(new Studio
            {
                Id = studioId,
                Name = $"Lock {studioId:N}"[..12],
                Slug = $"lock-{studioId:N}"[..12],
                City = "Tirana",
                CountryCode = "AL",
                Currency = "EUR",
                IsActive = true,
            });
            await ctx.SaveChangesAsync();
        }

        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            StudioResponse before = await new GetStudioByIdHandler(db).Handle(new GetStudioByIdQuery(studioId), default);
            before.CurrencyLocked.Should().BeFalse("no money has moved in this studio yet");
        }

        await using (AppDbContext ctx = fixture.CreateDbContext(studioId))
        {
            ctx.GiftCards.Add(new GiftCard
            {
                StudioId = studioId,
                Code = $"D08{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
                InitialBalance = 10m,
                RemainingBalance = 10m,
                Currency = "EUR",
                PurchaserEmail = "buyer@example.invalid",
                Status = GiftCardStatus.Active,
                Provider = "pok",
            });
            await ctx.SaveChangesAsync();
        }

        await using AppDbContext after = fixture.CreateDbContext(Guid.Empty);
        StudioResponse detail = await new GetStudioByIdHandler(after).Handle(new GetStudioByIdQuery(studioId), default);
        detail.CurrencyLocked.Should().BeTrue("money has moved in this studio, and the detail read computes the lock");
    }
}
