namespace Pena_e_Arte.Domain.Enums;

/// <summary>PB3: what came of a request to sign a device out.</summary>
public enum SessionRevokeOutcome
{
    Done,

    /// <summary>No live session of this user has that id (never existed, already ended, or someone else's).</summary>
    NotFound,

    /// <summary>The device asking is itself signed out (or signed in before sessions existed): it may not sign
    /// other devices out. An access token outlives its session by a few minutes; this closes that gap.</summary>
    CallerSessionEnded,
}
