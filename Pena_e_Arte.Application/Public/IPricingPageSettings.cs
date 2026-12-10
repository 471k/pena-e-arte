namespace Pena_e_Arte.Application.Public;

/// <summary>
/// Switches for the public pricing page (<c>/pricing</c>), read from the <c>Pricing</c> config section and sent to the
/// page on <c>GET /api/v1/public/plans</c>. Holds no secret.
/// </summary>
public interface IPricingPageSettings
{
    /// <summary>
    /// D29 step 1: whether the page shows the line "No contract. Cancel in the app any time. Export your clients,
    /// appointments and payments." <c>Pricing:ShowCancelExportLine</c>; <b>false unless set</b>, so the page can ship
    /// before the promise is true in an environment. Switch it on only where an owner can cancel from the Billing page.
    /// </summary>
    bool ShowCancelExportLine { get; }
}
