namespace Pena_e_Arte.Contracts.Requests;

/// <summary>AUTH-SECOND-STEP: why an admin switches an owner's two-step sign-in off. It goes into the audit log.</summary>
public record TurnOffOwnerTwoStepRequest(string Reason);
