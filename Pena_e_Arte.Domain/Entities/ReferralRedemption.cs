namespace Pena_e_Arte.Domain.Entities;

// Until W9 (9 Dec 2026) a row was written when a referred studio's first Stripe subscription got the referral coupon.
// RUN8 REF2 (11 Dec 2026): a row is written when a studio registers with a valid code (RegisterStudioOwnerCommand), with
// no discount or reward (POK has no coupons), so the owner's referral card counts the studios that joined with its
// code (GetReferralStatsQuery.RedemptionCount). What replaces the referrer reward is an open product question.
public class ReferralRedemption
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ReferralCodeId { get; set; }
    public Guid NewStudioId { get; set; }
    public DateTime RedeemedAt { get; init; } = DateTime.UtcNow;
    public bool DiscountApplied { get; set; }

    /// <summary>True once the referring studio had received their reward coupon (Stripe).</summary>
    public bool ReferrerRewardApplied { get; set; }
}
