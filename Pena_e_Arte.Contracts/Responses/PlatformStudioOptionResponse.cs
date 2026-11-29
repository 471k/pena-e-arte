namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// One studio as a platform-admin picker option (the audit log's and the referral page's studio
/// dropdowns). Deliberately three fields: a dropdown needs nothing else, and the wide
/// <see cref="StudioResponse"/> it replaces carried 27 (D08, 29 Nov 2026).
/// </summary>
public record PlatformStudioOptionResponse(Guid Id, string Name, bool IsActive);
