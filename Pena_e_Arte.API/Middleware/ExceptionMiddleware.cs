using System.Globalization;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.API.Middleware;

public class ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(context, ex);
        }
    }

    /// <summary>nginx's de-facto "Client Closed Request" — not a real HTTP status, but the widely used
    /// convention for a request the client abandoned before the server answered.</summary>
    private const int ClientClosedRequest = 499;

    private async Task HandleExceptionAsync(HttpContext context, Exception ex)
    {
        // A client that gives up on a request (closed tab, dropped connection, a Kubernetes probe hitting
        // its own timeout) surfaces here as an OperationCanceledException tied to the request's OWN
        // cancellation token. That is not a server fault: don't log it as an error (it made every prod
        // deploy log one "Unhandled exception" from a cancelled health probe) and don't try to write an
        // error body to a connection nobody is reading. Deliberately gated on RequestAborted, so a
        // cancellation that did NOT come from the client (a server-side timeout, a bug) still falls
        // through to the 500 + error log below.
        if (ex is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
        {
            logger.LogDebug("Request cancelled by the client");
            if (!context.Response.HasStarted)
                context.Response.StatusCode = ClientClosedRequest;
            return;
        }

        (int statusCode, string message, string? code) = ex switch
        {
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "Invalid or missing request body.", (string?)null),
            JsonException => (StatusCodes.Status400BadRequest, "Invalid JSON in request body.", null),
            ValidationException ve => (StatusCodes.Status422UnprocessableEntity,
                                                string.Join("; ", ve.Errors.Select(e => e.ErrorMessage)), null),
            NotFoundException => (StatusCodes.Status404NotFound, ex.Message, null),
            ConflictException => (StatusCodes.Status409Conflict, ex.Message, null),
            SlotAlreadyBookedException => (StatusCodes.Status409Conflict, ex.Message, "SLOT_ALREADY_BOOKED"),
            DuplicateNiptException => (StatusCodes.Status409Conflict, ex.Message, null),
            // Unique-index race (e.g. two payment attempts for one appointment) — 1062 = duplicate key
            DbUpdateException { InnerException: MySqlException { Number: 1062 } }
                                            => (StatusCodes.Status409Conflict,
                                                "This action was already completed by another request. Refresh and try again.", null),
            DesignAlreadyApprovedException => (StatusCodes.Status409Conflict, ex.Message, null),
            ConsentFormAlreadySignedException => (StatusCodes.Status409Conflict, ex.Message, null),
            CancellationQuoteChangedException => (StatusCodes.Status409Conflict, ex.Message, "CANCELLATION_QUOTE_CHANGED"),
            PokPaymentsInProgressException => (StatusCodes.Status409Conflict, ex.Message, "POK_PAYMENTS_IN_PROGRESS"),
            PokDisconnectConfirmationRequiredException => (StatusCodes.Status409Conflict, ex.Message, "POK_DISCONNECT_CONFIRMATION_REQUIRED"),
            ForbiddenException => (StatusCodes.Status403Forbidden, ex.Message, null),
            ImpersonationScopeException => (StatusCodes.Status403Forbidden, ex.Message, "IMPERSONATION_SCOPE_DENIED"),
            TenantSuspendedException => (StatusCodes.Status403Forbidden, ex.Message, "STUDIO_SUSPENDED"),
            SubscriptionRequiredException => (StatusCodes.Status402PaymentRequired, ex.Message, null),
            // E9 gap 6: an API key call while the plan has no API access. The key is kept; an upgrade brings it back.
            PlanNoApiAccessException => (StatusCodes.Status402PaymentRequired, ex.Message, PlanNoApiAccessException.Code),
            PlanLimitExceededException => (StatusCodes.Status403Forbidden, ex.Message, "PLAN_LIMIT_EXCEEDED"),
            // Sign-in after wrong passwords, and an account email that just went out. Both say how long to wait (body and header).
            TryAgainLaterException later => (StatusCodes.Status429TooManyRequests, ex.Message, later.ErrorCode),
            ManualReminderQuotaExceededException => (StatusCodes.Status429TooManyRequests, ex.Message, "MANUAL_REMINDER_QUOTA_EXCEEDED"),
            PasswordResetTokenInvalidException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "RESET_TOKEN_INVALID"),
            ChangeEmailTokenInvalidException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "CHANGE_EMAIL_TOKEN_INVALID"),
            // OPT2: the signed preference / one-click unsubscribe link. Tampered: 400; correctly signed but past its
            // 90 days when saving: 410, so the page can show "This link has expired".
            PreferenceLinkInvalidException => (StatusCodes.Status400BadRequest, ex.Message, "PREFERENCE_LINK_INVALID"),
            PreferenceLinkExpiredException => (StatusCodes.Status410Gone, ex.Message, "PREFERENCE_LINK_EXPIRED"),
            // POK's 55-day refund window and the 50-day card-deposit rule (CardRefundWindow). Each has its own code so
            // the page can say what to do; two carry the instant they refer to (added to the body below).
            CardRefundWindowClosedException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "CARD_REFUND_WINDOW_CLOSED"),
            CardPaymentNotYetOpenException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "CARD_PAYMENT_NOT_YET_OPEN"),
            CardDepositDateLimitException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "CARD_DEPOSIT_DATE_LIMIT"),
            // Before its base type below: an old browser tab's request that can no longer be served. The code is
            // what the app's "TattooOS has been updated" bar listens for (REL1); status and sentence are unchanged.
            ClientReloadRequiredException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "CLIENT_RELOAD_REQUIRED"),
            // W9: Billing:Provider = None. Before BusinessRuleViolationException (its base), so the page gets the code.
            PaidPlansUnavailableException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "PAID_PLANS_UNAVAILABLE"),
            // RUN17 (D1): the page shows the business-details form on this code.
            BillingDetailsRequiredException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "BILLING_DETAILS_REQUIRED"),
            // OAUTH-ERROR-HIDDEN (21 Dec): Google/Apple sign-in with no account for the email; the page offers sign-up.
            OAuthAccountNotFoundException => (StatusCodes.Status422UnprocessableEntity, ex.Message, OAuthAccountNotFoundException.Code),
            // The account's email isn't confirmed yet; the page offers to send the link again.
            EmailNotConfirmedException => (StatusCodes.Status422UnprocessableEntity, ex.Message, EmailNotConfirmedException.Code),
            // AUTH-SECOND-STEP: the page asks for another code, or goes back to signing in.
            WrongTwoStepCodeException => (StatusCodes.Status422UnprocessableEntity, ex.Message, WrongTwoStepCodeException.Code),
            SecondStepOverException => (StatusCodes.Status422UnprocessableEntity, ex.Message, SecondStepOverException.Code),
            BusinessRuleViolationException => (StatusCodes.Status422UnprocessableEntity, ex.Message, null),
            PaymentProviderNotConnectedException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "PAYMENT_PROVIDER_NOT_CONNECTED"),
            ServiceUnavailableException => (StatusCodes.Status503ServiceUnavailable, ex.Message, null),
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, ex.Message, null),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.", null)
        };

        if (statusCode == StatusCodes.Status500InternalServerError)
            logger.LogError(ex, "Unhandled exception");

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        if (ex is TryAgainLaterException { RetryAfterSeconds: int seconds })
            context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

        object body = ex switch
        {
            CardPaymentNotYetOpenException notYet => new { status = statusCode, message, code, cardPaymentOpensAt = notYet.CardPaymentOpensAtUtc },
            CardDepositDateLimitException limit => new { status = statusCode, message, code, latestStart = limit.LatestStartUtc },
            TryAgainLaterException later => new { status = statusCode, message, code, retryAfterSeconds = later.RetryAfterSeconds },
            PokPaymentsInProgressException inProgress => new { status = statusCode, message, code, inProgressCount = inProgress.Count },
            PokDisconnectConfirmationRequiredException confirm => new
            {
                status = statusCode,
                message,
                code,
                refundableCount = confirm.RefundableCount,
                savedCardCount = confirm.SavedCardCount,
            },
            _ when code is not null => new { status = statusCode, message, code },
            _ => new { status = statusCode, message },
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(body));
    }
}
