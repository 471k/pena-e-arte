using MediatR;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.BillingDetails;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Application.Plans.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using System.Collections.Generic;

namespace Pena_e_Arte.API.Endpoints;

public static class BillingEndpoints
{
    public static void MapBillingEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder billingGroup = app.MapGroup("/api/v1/billing")
            .RequireAuthorization();

        // The owner's catalogue (OwnerPlanResponse: no subscriber counts, no retired plans).
        // The admin's full view is GET /api/v1/platform/plans (W7, 2 Dec 2026).
        billingGroup.MapGet("/plans", GetPlans).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/plans", CreatePlan).RequireAuthorization("AdminOnly");
        billingGroup.MapPut("/plans/{id:guid}", UpdatePlan).RequireAuthorization("AdminOnly");
        billingGroup.MapDelete("/plans/{id:guid}", DeletePlan).RequireAuthorization("AdminOnly");

        billingGroup.MapGet("/subscription", GetSubscription).RequireAuthorization("OwnerOnly");
        // RUN17 (D1): the business details for the tax invoice, needed before the first paid charge.
        billingGroup.MapGet("/details", GetBillingDetails).RequireAuthorization("OwnerOnly");
        billingGroup.MapPut("/details", UpdateBillingDetails).RequireAuthorization("OwnerOnly");
        billingGroup.MapGet("/usage", GetPlanUsage).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/subscription", CreateSubscription).RequireAuthorization("OwnerOnly");
        // W9 (9 Dec 2026): the Stripe routes are gone: POST /subscription/checkout, POST /subscription/checkout/finalize,
        // PUT /subscription/plan, POST /portal and the webhook POST /api/v1/webhooks/stripe/billing. RUN11 (14 Dec 2026)
        // removed the last one, the old Connect webhook POST /api/v1/webhooks/stripe/connect. They all answer 404.
        // W1 S2: POK checkout. Every POK owner action below is refused with 422 PAID_PLANS_UNAVAILABLE unless
        // Billing:Provider = Pok (PaidPlans.EnsureAvailable). The finalize id is checked against the caller's own
        // stored POK subscription, never trusted from the URL.
        billingGroup.MapPost("/subscription/pok-checkout", CreatePokCheckout)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPost("/subscription/pok-checkout/finalize", FinalizePokCheckout)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // W1 S3: card change and retry on the caller's own POK subscription.
        billingGroup.MapPost("/subscription/pok-card", StartPokCardUpdate)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPost("/subscription/pok-retry", RetryPokPayment)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // W1 S4c: change the caller's own POK card plan: the quote, then the change with the quote confirmed.
        billingGroup.MapGet("/subscription/pok-change/quote", GetPokPlanChangeQuote)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPost("/subscription/pok-change", ChangePokPlan)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // S4-auto: the owner stops the saved-card charge scheduled for the period end (StopPokAutomaticChargeValidator).
        billingGroup.MapPost("/subscription/pok-change/automatic-charge/stop", StopPokAutomaticCharge)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapDelete("/subscription/plan/pending", CancelPlanChange).RequireAuthorization("OwnerOnly");
        billingGroup.MapGet("/subscription/cancel/quote", GetCancellationQuote).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/subscription/cancel", CancelMySubscription).RequireAuthorization("OwnerOnly");
        billingGroup.MapDelete("/subscription/cancel", KeepMySubscription).RequireAuthorization("OwnerOnly");

        // POK Subscriptions (W1): POK's servers, no JWT. Every event is HMAC-signed with its plan's secret and
        // checked before anything is stored (AllowAnonymous Exceptions table, architecture.md). No rate limit:
        // a billing run sends bursts from one source, and a 429 would use up POK's only two retries.
        app.MapPost("/api/v1/webhooks/pok/subscriptions", HandlePokSubscriptionWebhook).AllowAnonymous();
    }

    private static async Task<IResult> HandlePokSubscriptionWebhook(HttpRequest httpRequest, ISender mediator, CancellationToken ct)
    {
        // Read at most one byte past the cap: the validator refuses anything larger without buffering it all.
        using MemoryStream buffer = new();
        byte[] chunk = new byte[8192];
        int read;
        while ((read = await httpRequest.Body.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > ReceivePokSubscriptionWebhookValidator.MaxBodyBytes)
                break;
        }

        PokWebhookReceipt receipt = await mediator.Send(new ReceivePokSubscriptionWebhookCommand(
            buffer.ToArray(), httpRequest.Headers["X-RPay-Signature"].ToString()), ct);

        // A refused event gets 400 so POK records the failure (and retries, in case our secret was being rotated).
        return receipt == PokWebhookReceipt.Rejected ? Results.BadRequest() : Results.Ok();
    }

    private static async Task<IResult> GetBillingDetails(ISender mediator, CancellationToken ct)
    {
        BillingDetailsResponse result = await mediator.Send(new GetMyBillingDetailsQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateBillingDetails(UpdateBillingDetailsRequest request, ISender mediator, CancellationToken ct)
    {
        BillingDetailsResponse result = await mediator.Send(new UpdateMyBillingDetailsCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPlans(
        ISender mediator,
        CancellationToken ct)
    {
        List<OwnerPlanResponse> result = await mediator.Send(new GetOwnerPlansQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> CreatePlan(
        CreatePlanRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        PlanResponse result = await mediator.Send(new CreatePlanCommand(request), ct);
        return Results.Created($"/api/v1/billing/plans/{result.Id}", result);
    }

    private static async Task<IResult> UpdatePlan(
        Guid id,
        UpdatePlanRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        PlanResponse result = await mediator.Send(new UpdatePlanCommand(id, request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> DeletePlan(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new DeletePlanCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetSubscription(
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse result = await mediator.Send(new GetSubscriptionQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPlanUsage(
        ISender mediator,
        CancellationToken ct)
    {
        PlanUsageResponse? result = await mediator.Send(new GetPlanUsageQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> CreateSubscription(
        CreateSubscriptionRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse result = await mediator.Send(new CreateSubscriptionCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPokPlanChangeQuote(
        Guid planId,
        string billingInterval,
        ISender mediator,
        CancellationToken ct)
    {
        PokPlanChangeQuoteResponse result = await mediator.Send(new GetPokPlanChangeQuoteQuery(planId, billingInterval), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ChangePokPlan(
        ChangePokPlanRequest request,
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        PokPlanChangeResponse result = await mediator.Send(new ChangePokPlanCommand(tenant.StudioId, request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> StopPokAutomaticCharge(
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new StopPokAutomaticChargeCommand(tenant.StudioId), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CreatePokCheckout(
        CreatePokCheckoutRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        PokCheckoutResponse result = await mediator.Send(new CreatePokSubscriptionCheckoutCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> FinalizePokCheckout(
        FinalizePokCheckoutRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        PokCheckoutStatusResponse result = await mediator.Send(new FinalizePokCheckoutCommand(request.SubscriptionId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> StartPokCardUpdate(ISender mediator, CancellationToken ct)
    {
        PokCardUpdateResponse result = await mediator.Send(new StartPokCardUpdateCommand(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> RetryPokPayment(ISender mediator, CancellationToken ct)
    {
        PokRetryPaymentResponse result = await mediator.Send(new RetryPokPaymentCommand(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> CancelPlanChange(
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse result = await mediator.Send(new CancelPlanChangeCommand(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetCancellationQuote(
        ISender mediator,
        CancellationToken ct)
    {
        CancellationQuoteResponse result = await mediator.Send(new GetCancellationQuoteQuery(), ct);
        return Results.Ok(result);
    }

    // The body is the quote the owner confirmed (E05b-2, O07). Required: no quote, no cancellation.
    private static async Task<IResult> CancelMySubscription(
        CancelMySubscriptionRequest request,
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse result = await mediator.Send(new CancelMySubscriptionCommand(tenant.StudioId, request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> KeepMySubscription(
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse result = await mediator.Send(new KeepMySubscriptionCommand(tenant.StudioId), ct);
        return Results.Ok(result);
    }
}
