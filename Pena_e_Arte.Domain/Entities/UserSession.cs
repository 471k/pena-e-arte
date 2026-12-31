namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// PB3: one signed-in device of one user. Not tenant-scoped: a session belongs to the account, whichever studio it
/// is looking at. Only a hash of the refresh token is kept, never the token.
/// </summary>
public class UserSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the token's random part, base64. Replaced on every renewal.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>The hash this session had before its last renewal, and when that renewal was. A second tab that
    /// lost the race to renew presents exactly this within seconds; that is refused without ending the session.</summary>
    public string? PreviousTokenHash { get; set; }
    public DateTime? RotatedAt { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime LastUsedAt { get; set; }

    /// <summary>Sliding: each renewal moves it Jwt:RefreshTokenExpiryDays ahead.</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>Browser and system from the User-Agent, for example "Chrome on Windows". Shown to the user.</summary>
    public string DeviceLabel { get; set; } = string.Empty;

    /// <summary>The first two IPv4 octets or the first three IPv6 groups only. Never logged, not shown.</summary>
    public string? IpPrefix { get; set; }

    public DateTime? RevokedAt { get; set; }

    /// <summary>AUTH-SECOND-STEP: when this device passed the second step. Its tokens then say so (<c>amr</c>). Null for
    /// a session that was never asked.</summary>
    public DateTime? PassedSecondStepAt { get; set; }

    public bool IsLive(DateTime utcNow) => RevokedAt is null && ExpiresAt > utcNow;
}
