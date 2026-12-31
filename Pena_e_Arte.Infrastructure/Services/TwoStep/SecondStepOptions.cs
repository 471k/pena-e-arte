namespace Pena_e_Arte.Infrastructure.Services.TwoStep;

/// <summary>AUTH-SECOND-STEP: who can't work without two-step sign-in. Off everywhere until Phi names the day.</summary>
public class SecondStepOptions
{
    public const string Section = "SecondStep";

    /// <summary>When true, a platform admin whose session hasn't passed the second step reaches only their own account
    /// (<c>/api/v1/auth</c>), where it is set up. See AdminSecondStepRequirement.</summary>
    public bool RequiredForAdmins { get; set; }
}
