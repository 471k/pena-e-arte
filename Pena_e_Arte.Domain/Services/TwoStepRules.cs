namespace Pena_e_Arte.Domain.Services;

/// <summary>AUTH-SECOND-STEP: the numbers of the second step when signing in, in one place.</summary>
public static class TwoStepRules
{
    /// <summary>What an authenticator app shows above the code.</summary>
    public const string Issuer = "TattooOS";

    /// <summary>How long somebody has for the code once the first step is done.</summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(5);

    /// <summary>How long a key can be scanned and confirmed once it was shown.</summary>
    public static readonly TimeSpan SetupLifetime = TimeSpan.FromMinutes(10);

    /// <summary>How many codes can be tried for one first step.</summary>
    public const int MaxTriesPerTicket = 5;

    /// <summary>So many wrong codes in a row for one account are worth a line in the audit log, and so many again.</summary>
    public const int WrongCodesWorthARow = 5;

    public const int RecoveryCodeCount = 10;

    /// <summary>With this many recovery codes left or fewer, the page says so.</summary>
    public const int FewRecoveryCodes = 3;

    /// <summary>
    /// Codes are counted per account by the pace of wrong passwords (<see cref="SignInPaceRules"/>), under a name of
    /// their own. It has no "@", so it can't be anybody's email.
    /// </summary>
    public static string PaceName(Guid userId) => $"second-step:{userId:N}";

    /// <summary>The value of a token's <c>amr</c> claim once the session passed the second step (RFC 8176).</summary>
    public const string PassedClaimValue = "mfa";

    /// <summary>Who is offered to switch it on. Whoever has it on keeps it, also after a change of role.</summary>
    public static bool IsOfferedTo(IReadOnlyList<string> roles) => roles.Contains("owner") || roles.Contains("admin");
}
