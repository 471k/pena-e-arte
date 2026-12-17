namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// RUN17 (fiscal invoices, go-live blocker A4): who TattooOS invoices for a studio's subscription. Every charge needs a
/// fiscalised e-invoice (Law 87/2019) naming the buyer: the studio's NIPT, or, only when the studio has none, the
/// owner's personal number (counsel 2.3), plus a name and an address. Required before the first paid charge (POK
/// checkout, POK plan change, manual activation). Changing it later affects only invoices not issued yet.
/// <para>A table of its own rather than columns on <see cref="Studio"/>: <c>Studio</c> is read by public pages, the
/// directory and most handlers, and the personal number must not travel with every one of those reads; erasing the
/// details is one row; and the tenant filter applies to it like any studio data.</para>
/// <para>The personal number is sensitive (D2): only its encrypted form is stored
/// (<see cref="Interfaces.IPersonalNumberProtector"/>, Data Protection with a purpose of its own), plus its last three
/// characters for display, like a card's last four. The full number is returned only to the platform admin's
/// invoice list; never logged, emailed or exported.</para>
/// </summary>
public class StudioBillingDetails : TenantEntity
{
    public const int NameMaxLength = 200;
    public const int AddressMaxLength = 200;
    public const int CityMaxLength = 100;

    /// <summary>The buyer's name as it goes on the invoice: the business name, or the owner's name for a studio
    /// without a NIPT.</summary>
    public string BillingName { get; set; } = string.Empty;

    public string AddressLine { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2, upper-case (e.g. "AL").</summary>
    public string CountryCode { get; set; } = string.Empty;

    /// <summary>The studio's NIPT (upper-case, e.g. a letter, 8 digits, a letter). Null when the studio is invoiced
    /// with the owner's personal number instead.</summary>
    public string? Nipt { get; set; }

    /// <summary>The owner's personal number, protected. Null unless the studio has no NIPT.</summary>
    public string? EncryptedPersonalNumber { get; set; }

    /// <summary>The personal number's last three characters, for the owner's own display. Null with a NIPT.</summary>
    public string? PersonalNumberLast3 { get; set; }

    /// <summary>Name, address and exactly one buyer id: what a paid charge needs.</summary>
    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(BillingName)
        && !string.IsNullOrWhiteSpace(AddressLine)
        && !string.IsNullOrWhiteSpace(City)
        && !string.IsNullOrWhiteSpace(CountryCode)
        && (Nipt is not null ^ EncryptedPersonalNumber is not null);
}
