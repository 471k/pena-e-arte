using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// RUN17 (D3, D4, D6): what the platform admin did about one item that needs a fiscalised e-invoice, issued by hand on
/// SelfCare. One row per item at most (<see cref="SourceId"/> unique); an item with no row is simply due. Not a
/// TenantEntity, like <see cref="SubscriptionInvoicePayment"/>: only the platform admin reads or writes it.
/// <para>When the NIVF is recorded, the buyer as invoiced is copied here (name, address, NIPT, the last three characters
/// of a personal number, never the number), so an issued row keeps what the invoice says even if the studio later
/// changes its details. The full personal number stays only in <see cref="StudioBillingDetails"/>, encrypted.</para>
/// </summary>
public class FiscalInvoiceRecord
{
    public const int NivfMaxLength = 64;
    public const int NotNeededReasonMaxLength = 200;

    public Guid Id { get; init; } = Guid.NewGuid();
    public FiscalInvoiceSourceKind SourceKind { get; set; }

    /// <summary>The charge, refund or ledger row's id.</summary>
    public Guid SourceId { get; set; }
    public Guid StudioId { get; set; }

    /// <summary>The fiscal invoice's NIVF from SelfCare; set = issued.</summary>
    public string? Nivf { get; set; }

    /// <summary>The invoice's issue date, as on SelfCare (a Tirana date).</summary>
    public DateOnly? IssuedOn { get; set; }
    public Guid? RecordedByUserId { get; set; }
    public DateTime? RecordedAt { get; set; }

    /// <summary>The admin's choice: true = no invoice needed, false = needed. Null = the default (a test studio's items
    /// are not needed, every other item is).</summary>
    public bool? NotNeeded { get; set; }
    public string? NotNeededReason { get; set; }
    public Guid? NeededChangedByUserId { get; set; }
    public DateTime? NeededChangedAt { get; set; }

    /// <summary>When the admins were emailed that this item became due (D5); null = not yet.</summary>
    public DateTime? DueNoticeSentAt { get; set; }

    // The buyer as invoiced, copied when the NIVF is recorded.
    public string? BuyerName { get; set; }
    public string? BuyerAddress { get; set; }
    public string? BuyerNipt { get; set; }
    public string? BuyerPersonalNumberLast3 { get; set; }

    /// <summary>Set from the handler's TimeProvider; required so no creation path falls back to the system clock.</summary>
    public required DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; set; }
}
