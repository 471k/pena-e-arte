using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;

namespace Pena_e_Arte.Infrastructure.Hubs;

// Appointment and payment events for one studio. Who may join which group is decided once, in
// StudioGroupHub.JoinStudio / StudioGroups.ResolveAudience: the owner and the artists get the
// payloads (artists: of the events RealtimeNotifier lists), the studio's clients get the event name only.
[Authorize]
public class ScheduleHub(ILogger<ScheduleHub> logger) : StudioGroupHub(logger);
