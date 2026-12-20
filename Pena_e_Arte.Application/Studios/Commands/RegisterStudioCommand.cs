using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Studios.Commands;

public record RegisterStudioCommand(RegisterStudioRequest Request) : IRequest<StudioResponse>;

/// <summary>
/// Creates a studio without an account; its owner registers in a second call. The sign-up page uses
/// RegisterStudioOwnerHandler instead, which makes both or neither.
/// </summary>
public class RegisterStudioHandler(
    IAppDbContext db,
    IJobScheduler jobs,
    ISender sender,
    TimeProvider clock,
    ILogger<RegisterStudioHandler> logger)
    : IRequestHandler<RegisterStudioCommand, StudioResponse>
{
    public async Task<StudioResponse> Handle(RegisterStudioCommand command, CancellationToken ct)
    {
        NewStudio newStudio = await NewStudio.BuildAsync(db, command.Request, clock.GetUtcNow().UtcDateTime, logger, ct);
        Studio studio = newStudio.Studio;

        newStudio.AddTo(db);
        await db.SaveChangesAsync(ct);

        newStudio.ScheduleTrialJobs(jobs);

        await sender.Send(new SendStudioRegisteredNotificationCommand(studio.Id), ct);

        logger.LogInformation("Studio registered {@StudioId} nipt_provided={@NiptProvided}",
            studio.Id, !string.IsNullOrEmpty(studio.Nipt));

        return newStudio.ToResponse();
    }
}
