using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.IntegrationTests.Middleware;

public class ExceptionMiddlewareTests
{
    private static async Task<(int StatusCode, string Body)> InvokeWithException(Exception ex)
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        ExceptionMiddleware middleware = new(
            _ => throw ex,
            NullLogger<ExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        string body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        return (context.Response.StatusCode, body);
    }

    private static async Task<int> InvokeWithNoException()
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        ExceptionMiddleware middleware = new(
            _ => Task.CompletedTask,
            NullLogger<ExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);
        return context.Response.StatusCode;
    }

    [Fact]
    public async Task InvokeAsync_ValidationException_Returns422()
    {
        var failures = new List<ValidationFailure> { new("Field", "Required") };
        (int code, _) = await InvokeWithException(new ValidationException(failures));
        code.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }

    [Fact]
    public async Task InvokeAsync_ValidationException_BodyContainsAllErrors()
    {
        var failures = new List<ValidationFailure>
        {
            new("Field1", "Error 1"),
            new("Field2", "Error 2")
        };
        (_, string body) = await InvokeWithException(new ValidationException(failures));
        body.Should().Contain("Error 1");
        body.Should().Contain("Error 2");
    }

    // RUN17 (D1): the subscribe page shows the business-details form on this code.
    [Fact]
    public async Task InvokeAsync_BillingDetailsRequired_Returns422WithItsCode()
    {
        (int code, string body) = await InvokeWithException(new BillingDetailsRequiredException());
        code.Should().Be(StatusCodes.Status422UnprocessableEntity);
        body.Should().Contain("\"code\":\"BILLING_DETAILS_REQUIRED\"");
    }

    // OAUTH-ERROR-HIDDEN (21 Dec): mapped before its base type, so the body carries the code; status and message as before.
    [Fact]
    public async Task InvokeAsync_OAuthAccountNotFoundException_Returns422_WithCodeAndTheSameMessage()
    {
        const string message = "No account found with this email. Please register first.";
        (int code, string body) = await InvokeWithException(new OAuthAccountNotFoundException(message));
        code.Should().Be(StatusCodes.Status422UnprocessableEntity);
        using JsonDocument doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("status").GetInt32().Should().Be(422);
        doc.RootElement.GetProperty("message").GetString().Should().Be(message);
        doc.RootElement.GetProperty("code").GetString().Should().Be("OAUTH_NO_ACCOUNT");
    }

    [Fact]
    public async Task InvokeAsync_PlainBusinessRuleViolation_HasNoCode()
    {
        (int code, string body) = await InvokeWithException(new BusinessRuleViolationException("Unsupported OAuth provider: x"));
        code.Should().Be(StatusCodes.Status422UnprocessableEntity);
        using JsonDocument doc = JsonDocument.Parse(body);
        doc.RootElement.TryGetProperty("code", out _).Should().BeFalse();
    }

    [Fact]
    public async Task InvokeAsync_NotFoundException_Returns404()
    {
        (int code, _) = await InvokeWithException(new NotFoundException("Studio", Guid.NewGuid()));
        code.Should().Be(StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task InvokeAsync_SlotAlreadyBookedException_Returns409()
    {
        (int code, _) = await InvokeWithException(new SlotAlreadyBookedException());
        code.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task InvokeAsync_DesignAlreadyApprovedException_Returns409()
    {
        (int code, _) = await InvokeWithException(new DesignAlreadyApprovedException());
        code.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task InvokeAsync_TenantSuspendedException_Returns403()
    {
        (int code, _) = await InvokeWithException(new TenantSuspendedException());
        code.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task InvokeAsync_TenantSuspendedException_BodyContainsSuspendedCode()
    {
        (_, string body) = await InvokeWithException(new TenantSuspendedException());
        using JsonDocument doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetString().Should().Be("STUDIO_SUSPENDED");
    }

    [Fact]
    public async Task InvokeAsync_ForbiddenException_BodyDoesNotContainCode()
    {
        (_, string body) = await InvokeWithException(new ForbiddenException("Access denied."));
        using JsonDocument doc = JsonDocument.Parse(body);
        doc.RootElement.TryGetProperty("code", out _).Should().BeFalse();
    }

    [Fact]
    public async Task InvokeAsync_SubscriptionRequiredException_Returns402()
    {
        (int code, _) = await InvokeWithException(new SubscriptionRequiredException());
        code.Should().Be(StatusCodes.Status402PaymentRequired);
    }

    [Fact]
    public async Task InvokeAsync_BusinessRuleViolationException_Returns422()
    {
        (int code, _) = await InvokeWithException(new BusinessRuleViolationException("Duplicate slug."));
        code.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }

    [Fact]
    public async Task InvokeAsync_UnauthorizedAccessException_Returns401()
    {
        (int code, _) = await InvokeWithException(new UnauthorizedAccessException());
        code.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task InvokeAsync_SessionEndedException_Returns401_WithThePlainShape()
    {
        // SESS1: the existing 401 shape (status + message, no code), so the app reacts exactly as to any 401.
        (int code, string body) = await InvokeWithException(new SessionEndedException());
        code.Should().Be(StatusCodes.Status401Unauthorized);
        using JsonDocument doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("message").GetString().Should().Be("Your session expired. Please sign in again.");
        doc.RootElement.TryGetProperty("code", out _).Should().BeFalse();
    }

    [Fact]
    public async Task InvokeAsync_UnknownException_Returns500()
    {
        (int code, _) = await InvokeWithException(new InvalidOperationException("Something went wrong."));
        code.Should().Be(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task InvokeAsync_UnknownException_DoesNotLeakExceptionDetails()
    {
        (_, string body) = await InvokeWithException(new InvalidOperationException("Internal DB error"));
        body.Should().NotContain("Internal DB error");
        body.Should().Contain("unexpected error");
    }

    [Fact]
    public async Task InvokeAsync_DomainExceptionBody_ContainsDomainMessage()
    {
        (_, string body) = await InvokeWithException(new NotFoundException("Appointment", Guid.NewGuid()));
        body.Should().Contain("Appointment");
    }

    [Fact]
    public async Task InvokeAsync_ResponseContentType_IsApplicationJson()
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        ExceptionMiddleware middleware = new(
            _ => throw new NotFoundException("X", 1),
            NullLogger<ExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.ContentType.Should().Be("application/json");
    }

    [Fact]
    public async Task InvokeAsync_NoException_PassesThroughWithOriginalStatus()
    {
        int code = await InvokeWithNoException();
        code.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task InvokeAsync_ResponseBodyIsValidJson()
    {
        (_, string body) = await InvokeWithException(new NotFoundException("Plan", Guid.NewGuid()));

        Action parse = () => JsonDocument.Parse(body);
        parse.Should().NotThrow();
    }
}
