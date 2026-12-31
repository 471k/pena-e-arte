using System.Security.Claims;
using MediatR;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Auth.Queries;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Application.Auth.TwoStep;
using Pena_e_Arte.Application.Studios.StudioJoinInvites;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/auth");

        // Which limit an endpoint gets, by what it does (the numbers: RateLimitingExtensions):
        //   auth           something typed or a token from an email is checked, or an account is made
        //   auth-provider  a token signed by Google or Apple is checked
        //   auth-session   a session is renewed; every open tab of a whole studio does so from one address
        //   auth-account   a signed-in person changes their own account; counted per person
        // AuthEndpointsRateLimitingTests names every endpoint with its limit, or as having none on purpose.
        group.MapPost("/login", Login).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/second-step", FinishSecondStep).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/register", Register).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/register/solo-artist", RegisterSoloArtist).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/register/studio-owner", RegisterStudioOwner).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/oauth/login", OAuthLogin).AllowAnonymous().RequireRateLimiting("auth-provider");
        group.MapPost("/oauth/register", OAuthRegister).AllowAnonymous().RequireRateLimiting("auth-provider");
        group.MapPost("/forgot-password", ForgotPassword).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/reset-password", ResetPassword).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/refresh", Refresh).AllowAnonymous().RequireRateLimiting("auth-session");
        group.MapPatch("/change-password", ChangePassword).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");

        // PB3: signed-in devices. Every role; each handler works on the caller's own sessions only.
        group.MapPost("/sign-out", SignOut).RequireAuthorization("ClientAndAbove");
        group.MapGet("/sessions", GetMySessions).RequireAuthorization("ClientAndAbove");
        group.MapDelete("/sessions/{id:guid}", RevokeMySession).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");
        group.MapPost("/sessions/revoke-others", RevokeOtherSessions).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");

        // AUTH-SECOND-STEP: one's own two-step sign-in. Every role may ask, because somebody who switched it on as an owner
        // keeps it as an artist; the handlers say who is offered it and what has to be shown first.
        group.MapGet("/two-step", GetTwoStepStatus).RequireAuthorization("ClientAndAbove");
        group.MapPost("/two-step/setup", BeginTwoStep).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");
        group.MapPost("/two-step/confirm", ConfirmTwoStep).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");
        group.MapPost("/two-step/turn-off", TurnOffTwoStep).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");
        group.MapPost("/two-step/recovery-codes", RenewRecoveryCodes).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");

        group.MapPost("/change-email", RequestChangeEmail).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");
        group.MapGet("/confirm-change-email", ConfirmChangeEmail).AllowAnonymous().RequireRateLimiting("auth");
        group.MapGet("/verify-email", VerifyEmail).AllowAnonymous().RequireRateLimiting("auth");
        group.MapPost("/resend-verification", ResendVerification).RequireAuthorization("ClientAndAbove").RequireRateLimiting("auth-account");
        group.MapPost("/switch-studio", SwitchStudio).RequireAuthorization("ClientOnly").RequireRateLimiting("auth-account");
        group.MapGet("/my-studios", GetMyStudios).RequireAuthorization("ClientOnly");
        group.MapDelete("/my-studios/{studioId:guid}", LeaveStudio).RequireAuthorization("ClientOnly");
        group.MapGet("/my-studios/{studioId:guid}/notification-preferences",
            GetStudioNotificationPreferences).RequireAuthorization("ClientOnly");
        group.MapPut("/my-studios/{studioId:guid}/notification-preferences",
            UpdateStudioNotificationPreferences).RequireAuthorization("ClientOnly");

        // Solo-artist studio-join invites — any authenticated role; the handlers themselves
        // enforce eligibility (invitee email match, solo-owner status), matching this codebase's
        // "404 not 403" ownership-check convention rather than a narrower RBAC policy.
        group.MapGet("/join-invites", GetMyJoinInvites).RequireAuthorization("ClientAndAbove");
        group.MapPost("/join-invites/{id:guid}/accept", AcceptJoinInvite).RequireAuthorization("ClientAndAbove");
        group.MapPost("/join-invites/{id:guid}/decline", DeclineJoinInvite).RequireAuthorization("ClientAndAbove");
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        SignInResponse response = await mediator.Send(new LoginCommand(request), ct);
        return SignInResult(response);
    }

    /// <summary>The tokens as they always were, or the question for a code: never both, and never an empty token.</summary>
    private static IResult SignInResult(SignInResponse response) => response.SecondStep is SecondStepResponse step
        ? Results.Ok(new SecondStepRequiredResponse(step))
        : Results.Ok(response.Tokens);

    private static async Task<IResult> FinishSecondStep(
        SecondStepRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        AuthResponse response = await mediator.Send(new FinishSecondStepCommand(request), ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> GetTwoStepStatus(ISender mediator, CancellationToken ct)
    {
        TwoStepStatusResponse response = await mediator.Send(new GetTwoStepStatusQuery(), ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> BeginTwoStep(
        BeginTwoStepRequest request,
        HttpContext context,
        ISender mediator,
        CancellationToken ct)
    {
        TwoStepSetupResponse response = await mediator.Send(new BeginTwoStepCommand(request), ct);
        return NotStored(context, response);
    }

    private static async Task<IResult> ConfirmTwoStep(
        ConfirmTwoStepRequest request,
        HttpContext context,
        ISender mediator,
        CancellationToken ct)
    {
        RecoveryCodesResponse response = await mediator.Send(new ConfirmTwoStepCommand(request), ct);
        return NotStored(context, response);
    }

    private static async Task<IResult> TurnOffTwoStep(
        ChangeTwoStepRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new TurnOffTwoStepCommand(request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RenewRecoveryCodes(
        ChangeTwoStepRequest request,
        HttpContext context,
        ISender mediator,
        CancellationToken ct)
    {
        RecoveryCodesResponse response = await mediator.Send(new RenewRecoveryCodesCommand(request), ct);
        return NotStored(context, response);
    }

    /// <summary>For an answer with a key or codes in it: no browser and no cache keeps it.</summary>
    private static IResult NotStored<T>(HttpContext context, T response)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(response);
    }

    private static async Task<IResult> Register(
        RegisterUserRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new RegisterUserCommand(request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RegisterSoloArtist(
        RegisterSoloArtistRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new RegisterSoloArtistCommand(request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RegisterStudioOwner(
        RegisterStudioOwnerRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        StudioResponse result = await mediator.Send(new RegisterStudioOwnerCommand(request), ct);
        return Results.Created($"/api/v1/studios/{result.Id}", result);
    }

    private static async Task<IResult> OAuthLogin(
        OAuthLoginRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        SignInResponse response = await mediator.Send(new OAuthLoginCommand(request), ct);
        return SignInResult(response);
    }

    private static async Task<IResult> OAuthRegister(
        RegisterOAuthUserRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new RegisterOAuthUserCommand(request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ForgotPassword(
        ForgotPasswordRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new ForgotPasswordCommand(request), ct);
        // Identical response regardless of whether the account exists — prevents
        // user enumeration. The reset token itself is only ever emailed, never returned.
        return Results.Ok(new { message = "If an account with that email exists, a password reset link has been sent." });
    }

    private static async Task<IResult> ResetPassword(
        ResetPasswordRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new ResetPasswordCommand(request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Refresh(
        RefreshTokenRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        AuthResponse response = await mediator.Send(new RefreshTokenCommand(request), ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> SignOut(ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new SignOutCommand(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetMySessions(ISender mediator, CancellationToken ct)
    {
        IReadOnlyList<UserSessionResponse> sessions = await mediator.Send(new GetMySessionsQuery(), ct);
        return Results.Ok(sessions);
    }

    private static async Task<IResult> RevokeMySession(Guid id, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new RevokeMySessionCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RevokeOtherSessions(ISender mediator, CancellationToken ct)
    {
        RevokeOtherSessionsResponse response = await mediator.Send(new RevokeOtherSessionsCommand(), ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> ChangePassword(
        ChangePasswordRequest body,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid userId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await mediator.Send(new ChangePasswordCommand(userId, body.CurrentPassword, body.NewPassword), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RequestChangeEmail(
        RequestChangeEmailRequest body,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid userId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await mediator.Send(new RequestChangeEmailCommand(userId, body.CurrentPassword, body.NewEmail), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ConfirmChangeEmail(
        Guid userId,
        string newEmail,
        string token,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new ConfirmChangeEmailCommand(userId, newEmail, token), ct);
        return Results.Redirect("/login?email-changed=true");
    }

    private static async Task<IResult> VerifyEmail(
        Guid userId,
        string token,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new ConfirmEmailCommand(userId, token), ct);
        return Results.Redirect("/login?verified=true");
    }

    private static async Task<IResult> ResendVerification(
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid userId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await mediator.Send(new ResendVerificationEmailCommand(userId), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SwitchStudio(
        SwitchStudioRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        SwitchStudioResponse response = await mediator.Send(new SwitchStudioCommand(request), ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> GetMyStudios(
        ISender mediator,
        CancellationToken ct)
    {
        List<MyStudioResponse> result = await mediator.Send(new GetMyStudiosQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> LeaveStudio(
        Guid studioId,
        ISender mediator,
        CancellationToken ct)
    {
        LeaveStudioResponse result = await mediator.Send(new LeaveStudioCommand(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetStudioNotificationPreferences(
        Guid studioId,
        ISender mediator,
        CancellationToken ct)
    {
        ClientNotificationPreferencesResponse result =
            await mediator.Send(new GetClientStudioNotificationPreferencesQuery(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateStudioNotificationPreferences(
        Guid studioId,
        UpdateClientNotificationPreferencesRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, request.Preferences, request.CampaignEmails), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetMyJoinInvites(
        ISender mediator,
        CancellationToken ct)
    {
        List<MyStudioJoinInviteResponse> result = await mediator.Send(new GetMyStudioJoinInvitesQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> AcceptJoinInvite(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        AuthResponse result = await mediator.Send(new AcceptStudioJoinInviteCommand(id), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> DeclineJoinInvite(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new DeclineStudioJoinInviteCommand(id), ct);
        return Results.NoContent();
    }
}
