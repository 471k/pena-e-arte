using MediatR;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.Commands.CreateBillingPortal;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Application.Payments.Commands;
using Pena_e_Arte.Application.Plans.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Stripe;
using Stripe.Checkout;
using System.Collections.Generic;

namespace Pena_e_Arte.API.Endpoints;

public static class BillingEndpoints
{
    public static void MapBillingEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder billingGroup = app.MapGroup("/api/v1/billing")
            .RequireAuthorization();

        // The owner's catalogue (OwnerPlanResponse: no subscriber counts, no Stripe price ids, no retired plans).
        // The admin's full view is GET /api/v1/platform/plans (W7, 2 Dec 2026).
        billingGroup.MapGet("/plans", GetPlans).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/plans", CreatePlan).RequireAuthorization("AdminOnly");
        billingGroup.MapPut("/plans/{id:guid}", UpdatePlan).RequireAuthorization("AdminOnly");
        billingGroup.MapDelete("/plans/{id:guid}", DeletePlan).RequireAuthorization("AdminOnly");

        billingGroup.MapGet("/subscription", GetSubscription).RequireAuthorization("OwnerOnly");
        billingGroup.MapGet("/usage", GetPlanUsage).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/subscription", CreateSubscription).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/subscription/checkout", CreateCheckout)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPost("/subscription/checkout/finalize", FinalizeCheckout)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // W1 S2: POK checkout (404 unless Billing:Provider = Pok). The finalize id is checked against the caller's own
        // stored POK subscription, never trusted from the URL.
        billingGroup.MapPost("/subscription/pok-checkout", CreatePokCheckout)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPost("/subscription/pok-checkout/finalize", FinalizePokCheckout)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // W1 S3: card change and retry on the caller's own POK subscription (404 unless Billing:Provider = Pok).
        billingGroup.MapPost("/subscription/pok-card", StartPokCardUpdate)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPost("/subscription/pok-retry", RetryPokPayment)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // W1 S4c: change the caller's own POK card plan: the quote, then the change with the quote confirmed (404 unless
        // Billing:Provider = Pok).
        billingGroup.MapGet("/subscription/pok-change/quote", GetPokPlanChangeQuote)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPost("/subscription/pok-change", ChangePokPlan)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // S4-auto: the owner stops the saved-card charge scheduled for the period end (StopPokAutomaticChargeValidator).
        billingGroup.MapPost("/subscription/pok-change/automatic-charge/stop", StopPokAutomaticCharge)
            .RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        billingGroup.MapPut("/subscription/plan", ChangePlan).RequireAuthorization("OwnerOnly");
        billingGroup.MapDelete("/subscription/plan/pending", CancelPlanChange).RequireAuthorization("OwnerOnly");
        billingGroup.MapGet("/subscription/cancel/quote", GetCancellationQuote).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/subscription/cancel", CancelMySubscription).RequireAuthorization("OwnerOnly");
        billingGroup.MapDelete("/subscription/cancel", KeepMySubscription).RequireAuthorization("OwnerOnly");
        billingGroup.MapPost("/portal", CreateBillingPortalSession).RequireAuthorization("OwnerOnly");

        RouteGroupBuilder webhookGroup = app.MapGroup("/api/v1/webhooks/stripe");

        webhookGroup.MapPost("/billing", HandleBillingWebhook).AllowAnonymous();
        webhookGroup.MapPost("/connect", HandleConnectWebhook).AllowAnonymous();

        // POK Subscriptions (W1): POK's servers, no JWT. Every event is HMAC-signed with its plan's secret and
        // checked before anything is stored (AllowAnonymous Exceptions table, architecture.md). No rate limit, like
        // the Stripe rows: a billing run sends bursts from one source, and a 429 would use up POK's only two retries.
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

    private static async Task<IResult> CreateCheckout(
        CreateCheckoutRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        CheckoutSessionResponse result = await mediator.Send(new CreateSubscriptionCheckoutCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> FinalizeCheckout(
        FinalizeCheckoutRequest request,
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse? result = await mediator.Send(
            new ActivateCheckoutSubscriptionCommand(request.SessionId, tenant.StudioId), ct);

        // Null = checkout not yet completed at Stripe; tell the client to keep waiting.
        return result is null ? Results.Accepted() : Results.Ok(result);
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

    private static async Task<IResult> ChangePlan(
        ChangePlanRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse result = await mediator.Send(new ChangePlanCommand(request), ct);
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

    private static async Task<IResult> CreateBillingPortalSession(
        CreateBillingPortalRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        CreateBillingPortalResult result = await mediator.Send(
            new CreateBillingPortalCommand(request.ReturnUrl), ct);
        return Results.Ok(new { url = result.Url });
    }

    private static async Task<IResult> HandleBillingWebhook(
        HttpRequest httpRequest,
        IConfiguration configuration,
        ISender mediator,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        ILogger logger = loggerFactory.CreateLogger("Stripe.BillingWebhook");
        string payload = await new StreamReader(httpRequest.Body).ReadToEndAsync(ct);
        string signature = httpRequest.Headers["Stripe-Signature"].ToString();
        string secret = configuration["Stripe:WebhookSecretBilling"]!;

        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(payload, signature, secret, throwOnApiVersionMismatch: false);
        }
        catch (StripeException ex)
        {
            logger.LogWarning(ex, "Invalid Stripe billing webhook signature");
            return Results.Unauthorized();
        }

        logger.LogInformation("Stripe billing webhook received {@EventType}", stripeEvent.Type);

        try
        {
            switch (stripeEvent.Type)
            {
                // Owner completed the hosted Checkout — activate their subscription.
                case "checkout.session.completed" when stripeEvent.Data.Object is Session session:
                    await mediator.Send(new ActivateCheckoutSubscriptionCommand(session.Id, null), ct);
                    break;

                case "invoice.paid" when stripeEvent.Data.Object is Invoice invoice:
                    {
                        string? stripeSubId = invoice.Parent?.SubscriptionDetails?.SubscriptionId;
                        if (stripeSubId is not null)
                        {
                            // Discount composition, the paid-for period and the refund target are resolved in
                            // one shared mapper (also used when recording a brand-new subscription's first invoice).
                            StripeInvoiceInfo info = StripeInvoiceMapper.ToInfo(invoice);

                            await mediator.Send(new HandleInvoicePaidCommand(
                                stripeSubId, info.PeriodEnd, info.InvoiceId, info.AmountPaid, info.DiscountAmount,
                                info.Currency, info.PaidAt, info.PeriodStart, info.PaymentIntentId, stripeEvent.Id), ct);
                        }
                        break;
                    }

                case "customer.subscription.updated" when stripeEvent.Data.Object is Stripe.Subscription sub:
                    {
                        Stripe.SubscriptionItem? item = sub.Items?.Data?.FirstOrDefault();
                        DateTime periodEnd = item?.CurrentPeriodEnd ?? DateTime.UtcNow.AddMonths(1);
                        decimal? recurringDiscountPercent = sub.Discounts?
                            .Select(d => d.Source?.Coupon)
                            .FirstOrDefault(c => c?.Duration == "forever" && c.PercentOff is not null)
                            ?.PercentOff;

                        await mediator.Send(
                            new HandleSubscriptionUpdatedCommand(
                                sub.Id, sub.Status, periodEnd, item?.Price?.Id,
                                item?.Price?.UnitAmount, item?.Price?.Currency, item?.Quantity,
                                recurringDiscountPercent, sub.CancelAtPeriodEnd, stripeEvent.Id), ct);
                        break;
                    }

                case "customer.subscription.deleted" when stripeEvent.Data.Object is Stripe.Subscription sub:
                    await mediator.Send(new HandleSubscriptionDeletedCommand(sub.Id, stripeEvent.Id), ct);
                    break;

                // Yearly-cancellation-refund status transitions (Batch 3a). Stripe has used
                // both event-type strings across API versions for a refund status change —
                // this account's actual configured webhook events could not be verified from
                // this session (no live Stripe Dashboard access), so both are handled
                // defensively; see docs/claude/overnight-prompt-yearly-cancellation-refunds-2026-09-24.md §9.1.
                case "refund.updated" or "charge.refund.updated" when stripeEvent.Data.Object is Refund refund:
                    await mediator.Send(new HandleRefundUpdatedCommand(refund.Id, refund.Status, refund.FailureReason), ct);
                    break;
            }
        }
        catch (Exception ex)
        {
            // Signature is already verified at this point — a processing failure here
            // is our bug, not Stripe's. Returning non-200 would just make Stripe retry
            // the same event for up to 3 days without fixing anything; log and move on.
            logger.LogError(ex, "Failed to process Stripe billing webhook {@EventType}", stripeEvent.Type);
        }

        return Results.Ok();
    }

    private static async Task<IResult> HandleConnectWebhook(
        HttpRequest httpRequest,
        IConfiguration configuration,
        ISender mediator,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        ILogger logger = loggerFactory.CreateLogger("Stripe.ConnectWebhook");
        string payload = await new StreamReader(httpRequest.Body).ReadToEndAsync(ct);
        string signature = httpRequest.Headers["Stripe-Signature"].ToString();
        string secret = configuration["Stripe:WebhookSecretConnect"]!;

        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(payload, signature, secret, throwOnApiVersionMismatch: false);
        }
        catch (StripeException ex)
        {
            logger.LogWarning(ex, "Invalid Stripe connect webhook signature");
            return Results.Unauthorized();
        }

        logger.LogInformation("Stripe connect webhook received {@EventType}", stripeEvent.Type);

        try
        {
            switch (stripeEvent.Type)
            {
                // Manual-capture flow: client authorized the card — deposit is now held
                case "payment_intent.amount_capturable_updated" when stripeEvent.Data.Object is PaymentIntent intent:
                    await mediator.Send(new MarkPaymentAuthorizedCommand(intent.Id), ct);
                    break;

                case "payment_intent.succeeded" when stripeEvent.Data.Object is PaymentIntent intent:
                    await mediator.Send(new ConfirmPaymentCommand(intent.Id), ct);
                    break;

                case "payment_intent.payment_failed" when stripeEvent.Data.Object is PaymentIntent intent:
                    await mediator.Send(new MarkPaymentFailedCommand(intent.Id), ct);
                    break;
            }
        }
        catch (Exception ex)
        {
            // See HandleBillingWebhook — same reasoning: log, don't make Stripe retry.
            logger.LogError(ex, "Failed to process Stripe connect webhook {@EventType}", stripeEvent.Type);
        }

        return Results.Ok();
    }
}
