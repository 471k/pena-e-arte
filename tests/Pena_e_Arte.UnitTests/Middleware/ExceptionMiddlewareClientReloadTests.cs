using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.UnitTests.ConsentForms;

namespace Pena_e_Arte.UnitTests.Middleware;

/// <summary>
/// REL1 (8 Dec 2026): an answer that tells the person to reload carries a code, so the app can show its
/// "TattooOS has been updated" bar without matching on the sentence. The status and the sentence stay as they were.
/// </summary>
public class ExceptionMiddlewareClientReloadTests
{
    [Fact]
    public async Task ClientReloadRequired_Is422_WithItsCode_AndTheSameSentence()
    {
        JsonElement body = await BodyOf(new ClientReloadRequiredException(UploadLimits.SizeRequiredMessage), expectedStatus: 422);

        body.GetProperty("code").GetString().Should().Be("CLIENT_RELOAD_REQUIRED");
        body.GetProperty("message").GetString().Should().Be("Please reload this page, then choose the file again.");
        body.GetProperty("status").GetInt32().Should().Be(422);
    }

    [Fact]
    public async Task AnOrdinaryBusinessRuleViolation_Is422_WithNoCode()
    {
        // The control: only the reload answer gets the code. Any other refused rule must not make the app
        // tell the person a new version is out.
        JsonElement body = await BodyOf(new BusinessRuleViolationException("This file is too large."), expectedStatus: 422);

        body.TryGetProperty("code", out _).Should().BeFalse();
        body.GetProperty("message").GetString().Should().Be("This file is too large.");
    }

    private static async Task<JsonElement> BodyOf(Exception thrown, int expectedStatus)
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        await new ExceptionMiddleware(_ => throw thrown, new CapturingLogger<ExceptionMiddleware>()).InvokeAsync(context);

        context.Response.StatusCode.Should().Be(expectedStatus);
        context.Response.Body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(context.Response.Body);
        return document.RootElement.Clone();
    }
}
