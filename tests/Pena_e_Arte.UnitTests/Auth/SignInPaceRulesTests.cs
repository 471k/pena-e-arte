using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.UnitTests.Auth;

public class SignInPaceRulesTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 30)]
    [InlineData(6, 60)]
    [InlineData(7, 120)]
    [InlineData(8, 240)]
    [InlineData(9, 480)]
    [InlineData(10, 900)]
    [InlineData(11, 900)]
    [InlineData(5000, 900)]
    public void TheWait_StartsAtTheFifthTry_AndStopsGrowingAtFifteenMinutes(int tries, int seconds) =>
        SignInPaceRules.WaitAfter(tries, SignInPaceRules.PairStartsAt).Should().Be(TimeSpan.FromSeconds(seconds));

    [Theory]
    [InlineData(29, 0)]
    [InlineData(30, 30)]
    [InlineData(31, 60)]
    [InlineData(90, 900)]
    public void AcrossAllNetworks_ItStartsAtTheThirtieth(int tries, int seconds) =>
        SignInPaceRules.WaitAfter(tries, SignInPaceRules.AccountStartsAt).Should().Be(TimeSpan.FromSeconds(seconds));

    [Theory]
    [InlineData(0.2, "half a minute", 1)]
    [InlineData(29.5, "half a minute", 30)]
    [InlineData(31, "a minute", 31)]
    [InlineData(60, "a minute", 60)]
    [InlineData(61, "2 minutes", 61)]
    [InlineData(480, "8 minutes", 480)]
    [InlineData(880.5, "15 minutes", 881)]
    public void TheWait_InWords_IsNeverShorterThanItIs(double seconds, string words, int retryAfter)
    {
        SignInTooSoonException tooSoon = new(TimeSpan.FromSeconds(seconds));
        tooSoon.Message.Should().Be($"Too many wrong tries. Wait {words}, then try again, or reset your password.");
        tooSoon.RetryAfterSeconds.Should().Be(retryAfter);

        MailJustSentException justSent = new(TimeSpan.FromSeconds(seconds));
        justSent.Message.Should().Be($"We sent it a moment ago. Check your inbox and spam, then try again in {words}.");
        justSent.RetryAfterSeconds.Should().Be(retryAfter);
    }

    public static TheoryData<TryAgainLaterException, string> Refusals => new()
    {
        { new SignInTooSoonException(TimeSpan.FromMinutes(2)), "SIGN_IN_TOO_SOON" },
        { new MailJustSentException(TimeSpan.FromMinutes(2)), "MAIL_JUST_SENT" },
    };

    [Theory]
    [MemberData(nameof(Refusals), DisableDiscoveryEnumeration = true)]
    public async Task TheAnswer_Is429_WithItsCodeAndTheWaitInBodyAndHeader(TryAgainLaterException refusal, string code)
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        await new ExceptionMiddleware(_ => throw refusal, NullLogger<ExceptionMiddleware>.Instance).InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        context.Response.Headers.RetryAfter.ToString().Should().Be("120");
        context.Response.Body.Position = 0;
        using JsonDocument body = await JsonDocument.ParseAsync(context.Response.Body);
        body.RootElement.GetProperty("code").GetString().Should().Be(code);
        body.RootElement.GetProperty("retryAfterSeconds").GetInt32().Should().Be(120);
        body.RootElement.GetProperty("message").GetString().Should().Be(refusal.Message);
    }
}
