using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.UnitTests.ConsentForms;

namespace Pena_e_Arte.UnitTests.Middleware;

/// <summary>
/// The 55-day note (2 Dec 2026): each card-limit refusal reaches the page as 422 with a code it can act on, and the date
/// it needs (when card payment opens; the latest start the booking or move accepts) as an ISO instant.
/// </summary>
public class ExceptionMiddlewareCardLimitTests
{
    private static readonly DateTime When = new(2027, 7, 27, 10, 10, 0, DateTimeKind.Utc);

    [Fact]
    public async Task RefundWindowClosed_Is422_WithItsCode_AndNoDate()
    {
        JsonElement body = await Run(new CardRefundWindowClosedException(CardRefundWindowClosedException.ClientMessage));

        body.GetProperty("status").GetInt32().Should().Be(422);
        body.GetProperty("code").GetString().Should().Be("CARD_REFUND_WINDOW_CLOSED");
        body.GetProperty("message").GetString().Should().Be(CardRefundWindowClosedException.ClientMessage);
        body.TryGetProperty("cardPaymentOpensAt", out _).Should().BeFalse();
        body.TryGetProperty("latestStart", out _).Should().BeFalse();
    }

    [Fact]
    public async Task CardPaymentNotYetOpen_Is422_WithWhenItOpens()
    {
        JsonElement body = await Run(new CardPaymentNotYetOpenException(When));

        body.GetProperty("code").GetString().Should().Be("CARD_PAYMENT_NOT_YET_OPEN");
        body.GetProperty("cardPaymentOpensAt").GetDateTime().ToUniversalTime().Should().Be(When);
        body.GetProperty("message").GetString().Should().Contain("cash");
    }

    [Fact]
    public async Task CardDepositDateLimit_Is422_WithTheLatestStart()
    {
        JsonElement body = await Run(new CardDepositDateLimitException("Choose an earlier date.", When));

        body.GetProperty("code").GetString().Should().Be("CARD_DEPOSIT_DATE_LIMIT");
        body.GetProperty("latestStart").GetDateTime().ToUniversalTime().Should().Be(When);
        body.GetProperty("message").GetString().Should().Be("Choose an earlier date.");
    }

    private static async Task<JsonElement> Run(Exception thrown)
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        await new ExceptionMiddleware(_ => throw thrown, new CapturingLogger<ExceptionMiddleware>()).InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        context.Response.Body.Position = 0;
        using JsonDocument doc = await JsonDocument.ParseAsync(context.Response.Body);
        return doc.RootElement.Clone();
    }
}
