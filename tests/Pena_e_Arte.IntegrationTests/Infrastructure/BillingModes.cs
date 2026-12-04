using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>The billing switch for jobs that behave differently in Pok mode (W1 S3, R14).</summary>
internal static class BillingModes
{
    public static IBillingProviderSettings Stripe() => Of(BillingProvider.Stripe);
    public static IBillingProviderSettings Pok() => Of(BillingProvider.Pok);

    private static IBillingProviderSettings Of(BillingProvider provider)
    {
        IBillingProviderSettings settings = Substitute.For<IBillingProviderSettings>();
        settings.Provider.Returns(provider);
        return settings;
    }
}

/// <summary>The Free plan row a Pok-mode drop moves a studio to (FreePlanState finds it by name), once per database.</summary>
internal static class FreePlanSeed
{
    public static async Task<Guid> EnsureAsync(DatabaseFixture fixture)
    {
        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            Guid? existing = await ctx.Plans.Where(p => p.Name == "Free").Select(p => (Guid?)p.Id).FirstOrDefaultAsync();
            if (existing is Guid id) return id;
            Plan free = new() { Name = "Free" };
            free.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });
            ctx.Plans.Add(free);
            try { await ctx.SaveChangesAsync(); return free.Id; }
            catch (DbUpdateException) { /* another test in the collection inserted it first */ }
        }

        await using AppDbContext again = fixture.CreateDbContext(Guid.Empty);
        return await again.Plans.Where(p => p.Name == "Free").Select(p => p.Id).FirstAsync();
    }
}
