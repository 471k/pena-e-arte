namespace Pena_e_Arte.Contracts.Responses;

public record AdminStudioSummaryResponse(
    string OwnerEmail,
    string OwnerDisplayName,
    int ArtistCount,
    int ClientCount,
    int AppointmentCount,
    List<RecentRefundResponse> RecentRefunds,
    OwnerTwoStepResponse? OwnerTwoStep = null);

/// <summary>AUTH-SECOND-STEP: the owner's two-step sign-in, for the admin who helps them. Null when the studio has no owner
/// account. <paramref name="CanTurnOff"/> is false while it is off, and for an owner who is a platform admin as well.</summary>
public record OwnerTwoStepResponse(bool On, DateTime? Since, bool CanTurnOff);
