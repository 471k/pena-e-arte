using System.Globalization;
using FluentValidation;
using MediatR;
using Pena_e_Arte.Application.Reports.OwnerMonthly;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Commands;

/// <summary>
/// W6: an admin recomputes one past month's summaries for every active studio, overwriting what was stored (the only
/// way a stored month changes), audited platform-wide. Idempotent: the same month twice stores the same numbers.
/// Never emails; the monthly job sends the one email per month.
/// </summary>
public record RerunOwnerMonthlyReportsCommand(string Month) : IRequest<OwnerMonthlyRerunResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.OwnerMonthlyReportsRerun;
    public string AuditTargetType => AuditTargetTypes.Platform;
    public Guid AuditTargetId => Guid.Empty; // platform-wide, no single target

    // Set by the handler; read back by AuditLogBehavior for the metadata.
    public int? Created { get; set; }
    public int? Overwritten { get; set; }

    public static bool TryParseMonth(string? value, out DateOnly month)
    {
        bool ok = DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month);
        return ok;
    }
}

public class RerunOwnerMonthlyReportsHandler(OwnerMonthlyReportGenerator generator)
    : IRequestHandler<RerunOwnerMonthlyReportsCommand, OwnerMonthlyRerunResponse>
{
    public async Task<OwnerMonthlyRerunResponse> Handle(RerunOwnerMonthlyReportsCommand command, CancellationToken ct)
    {
        RerunOwnerMonthlyReportsCommand.TryParseMonth(command.Month, out DateOnly month);
        OwnerMonthlyRunResult result = await generator.RunAsync(month, overwrite: true, ct);
        command.Created = result.Created;
        command.Overwritten = result.Overwritten;
        return new OwnerMonthlyRerunResponse(command.Month, result.Created, result.Overwritten);
    }
}

public class RerunOwnerMonthlyReportsValidator : AbstractValidator<RerunOwnerMonthlyReportsCommand>
{
    public RerunOwnerMonthlyReportsValidator(TimeProvider time)
    {
        RuleFor(c => c.Month)
            .Must(m => RerunOwnerMonthlyReportsCommand.TryParseMonth(m, out _))
            .WithMessage("Month must be yyyy-MM.")
            .Must(m => !RerunOwnerMonthlyReportsCommand.TryParseMonth(m, out DateOnly month)
                || month <= OwnerMonthlyReportGenerator.PreviousMonth(time.GetUtcNow().UtcDateTime))
            .WithMessage("Only a month that has ended can be re-run.");
    }
}
