namespace Pena_e_Arte.Contracts.Responses;

/// <summary>PB4: what the staff quick search (Ctrl K) found in the studio. At most five rows per group.</summary>
/// <param name="ClientTotal">How many clients match in all, of which <paramref name="Clients"/> holds the first
/// five. Above five the search offers "See all N clients". Appointments carry no total: there is no list page
/// that filters appointments by a client's name, so nothing could open the rest.</param>
public record QuickSearchResponse(
    List<QuickSearchClientResponse> Clients,
    List<QuickSearchAppointmentResponse> Appointments,
    int ClientTotal);

/// <summary>A client, with contact details shortened: the last four digits of the phone and a masked email.</summary>
public record QuickSearchClientResponse(Guid Id, string Name, string? PhoneLast4, string MaskedEmail);

/// <summary>An upcoming appointment: who and when (UTC), and the service when there is one.</summary>
public record QuickSearchAppointmentResponse(Guid Id, string ClientName, DateTime Date, string? ServiceName);
