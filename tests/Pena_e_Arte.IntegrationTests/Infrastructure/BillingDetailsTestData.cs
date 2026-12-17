using Microsoft.AspNetCore.DataProtection;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services.BillingDetails;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>RUN17: business details for the tax invoice in tests. The ids are fake on purpose (all zeros or nines), so
/// no test, log or screenshot ever carries a plausible real NIPT or personal number.</summary>
public static class BillingDetailsTestData
{
    public const string FakeNipt = "X00000000T";
    public const string FakePersonalNumber = "Z99999999Z";

    public static UpdateBillingDetailsRequest NiptRequest() =>
        new("Test Studio Sh.p.k.", "Rruga Test 1", "Tirana", "AL", UpdateBillingDetailsRequest.KindNipt, FakeNipt, null);

    public static UpdateBillingDetailsRequest PersonalNumberRequest(string? personalNumber = FakePersonalNumber) =>
        new("Test Owner", "Rruga Test 2", "Durres", "AL", UpdateBillingDetailsRequest.KindPersonalNumber, null, personalNumber);

    /// <summary>A complete row with a NIPT: what a studio that may pay already has.</summary>
    public static StudioBillingDetails Complete(Guid studioId) => new()
    {
        StudioId = studioId,
        BillingName = "Test Studio Sh.p.k.",
        AddressLine = "Rruga Test 1",
        City = "Tirana",
        CountryCode = "AL",
        Nipt = FakeNipt,
    };

    /// <summary>A real protector over a throwaway key ring.</summary>
    public static IPersonalNumberProtector Protector() => new PersonalNumberProtector(new EphemeralDataProtectionProvider());
}
