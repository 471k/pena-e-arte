namespace Pena_e_Arte.Contracts.Requests;

/// <summary>
/// The admin studio list's parameters, sent as a POST body (D08, 29 Nov 2026). A body, not a query string, because
/// the search text can be a person's name and nothing private goes in a URL: the app's own request log omits query
/// strings, but ingress and Cloudflare access logs may keep them (slice 8 report's backlog row: "search in a POST
/// body, never the URL"). Every field is optional; the validator on GetAdminStudioListQuery checks each one.
/// </summary>
public record AdminStudioListRequest(
    string? Search = null,
    string? Status = null,
    string? Plan = null,
    string? Sort = null,
    int? Page = null,
    int? PageSize = null,
    Guid? Focus = null);
