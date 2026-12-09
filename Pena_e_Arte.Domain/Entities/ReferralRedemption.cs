namespace Pena_e_Arte.Domain.Entities;

// W9 (9 Dec 2026): history only. A row was written when a referred studio's first Stripe subscription got the
// referral coupon. Stripe billing is removed and POK has no coupons, so no new row is written; the owner's referral
// card still counts the stored ones (GetReferralStatsQuery). What replaces the reward is an open product question.
public class ReferralRedemption
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ReferralCodeId { get; set; }
    public Guid NewStudioId { get; set; }
    public DateTime RedeemedAt { get; init; } = DateTime.UtcNow;
    public bool DiscountApplied { get; set; }

    /// <summary>True once the referring studio had received their reward coupon (Stripe).</summary>
    public bool ReferrerRewardApplied { get; set; }

    /// <summary>Stripe coupon ID issued to the referrer, for audit/support use.</summary>
    public string? ReferrerRewardCouponId { get; set; }
}
